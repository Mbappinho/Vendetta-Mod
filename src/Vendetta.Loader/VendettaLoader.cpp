#include "vise.h"

#include <windows.h>

#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cwchar>
#include <string>

namespace {

using hostfxr_handle = void *;

struct hostfxr_initialize_parameters {
    size_t size;
    const wchar_t *host_path;
    const wchar_t *dotnet_root;
};

using hostfxr_initialize_for_runtime_config_fn = int (VISE_CALL *)(
    const wchar_t *runtime_config_path,
    const hostfxr_initialize_parameters *parameters,
    hostfxr_handle *host_context_handle);

using hostfxr_get_runtime_delegate_fn = int (VISE_CALL *)(
    hostfxr_handle host_context_handle,
    int type,
    void **delegate);

using hostfxr_close_fn = int (VISE_CALL *)(hostfxr_handle host_context_handle);

using load_assembly_and_get_function_pointer_fn = int (VISE_CALL *)(
    const wchar_t *assembly_path,
    const wchar_t *type_name,
    const wchar_t *method_name,
    const wchar_t *delegate_type_name,
    void *reserved,
    void **delegate);

using managed_start_fn = int (VISE_CALL *)(const void *host, const wchar_t *plugin_directory);
using managed_tick_fn = void (VISE_CALL *)(double dt_seconds);
using managed_shutdown_fn = void (VISE_CALL *)();

constexpr int HostFxrDelegateLoadAssemblyAndGetFunctionPointer = 5;
const wchar_t *const UnmanagedCallersOnlyMethod = reinterpret_cast<const wchar_t *>(static_cast<intptr_t>(-1));

const vise_host_api_v1 *g_host = nullptr;
vise_handle_t g_tick_handle{0, 0};
bool g_tick_registered = false;

hostfxr_handle g_hostfxr_handle = nullptr;
hostfxr_close_fn g_hostfxr_close = nullptr;
managed_start_fn g_start = nullptr;
managed_tick_fn g_tick = nullptr;
managed_shutdown_fn g_shutdown = nullptr;

void log_line(vise_log_level_t level, const std::string &message)
{
    if (g_host != nullptr && g_host->log != nullptr)
    {
        vise_str_view_t view{message.c_str(), message.size()};
        g_host->log(g_host->ctx, level, view);
    }
}

void log_linef(vise_log_level_t level, const char *format, ...)
{
    char buffer[1024];
    va_list args;
    va_start(args, format);
    std::vsnprintf(buffer, sizeof(buffer), format, args);
    va_end(args);
    log_line(level, std::string(buffer));
}

std::wstring module_directory()
{
    HMODULE self = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCWSTR>(&module_directory), &self))
    {
        self = nullptr;
    }
    wchar_t path[MAX_PATH * 4];
    DWORD length = GetModuleFileNameW(self, path, static_cast<DWORD>(sizeof(path) / sizeof(path[0])));
    if (length == 0 || length >= (sizeof(path) / sizeof(path[0])))
    {
        return L".";
    }

    std::wstring value(path, length);
    size_t slash = value.find_last_of(L"\\/");
    if (slash == std::wstring::npos)
    {
        return L".";
    }

    return value.substr(0, slash);
}

void VISE_CALL on_tick(void * /*user*/, double dt_seconds)
{
    if (g_tick != nullptr)
    {
        g_tick(dt_seconds);
    }
}

bool resolve_managed_entrypoints(const std::wstring &managed_dir)
{
    std::wstring hostfxr_path = managed_dir + L"\\hostfxr.dll";
    HMODULE hostfxr = LoadLibraryW(hostfxr_path.c_str());
    if (hostfxr == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: LoadLibraryW(%ls) failed (%lu)", hostfxr_path.c_str(), GetLastError());
        return false;
    }

    auto initialize = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(
        GetProcAddress(hostfxr, "hostfxr_initialize_for_runtime_config"));
    auto get_delegate = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(
        GetProcAddress(hostfxr, "hostfxr_get_runtime_delegate"));
    g_hostfxr_close = reinterpret_cast<hostfxr_close_fn>(GetProcAddress(hostfxr, "hostfxr_close"));
    if (initialize == nullptr || get_delegate == nullptr || g_hostfxr_close == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: hostfxr exports are missing from %ls", hostfxr_path.c_str());
        return false;
    }

    std::wstring runtime_config = managed_dir + L"\\Vendetta.Adapter.Vise.runtimeconfig.json";
    hostfxr_initialize_parameters params{};
    params.size = sizeof(params);
    params.host_path = hostfxr_path.c_str();
    params.dotnet_root = managed_dir.c_str();
    hostfxr_handle context = nullptr;
    int rc = initialize(runtime_config.c_str(), &params, &context);
    if (rc < 0 || context == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: hostfxr_initialize_for_runtime_config failed rc=0x%08X", static_cast<unsigned>(rc));
        return false;
    }

    g_hostfxr_handle = context;
    void *load_assembly = nullptr;
    rc = get_delegate(context, HostFxrDelegateLoadAssemblyAndGetFunctionPointer, &load_assembly);
    if (rc < 0 || load_assembly == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: hostfxr_get_runtime_delegate failed rc=0x%08X", static_cast<unsigned>(rc));
        return false;
    }

    auto load = reinterpret_cast<load_assembly_and_get_function_pointer_fn>(load_assembly);
    std::wstring assembly = managed_dir + L"\\Vendetta.Adapter.Vise.dll";
    const wchar_t *type_name = L"Vendetta.Adapter.Vise.Bootstrap, Vendetta.Adapter.Vise";

    void *start = nullptr;
    rc = load(assembly.c_str(), type_name, L"Start", UnmanagedCallersOnlyMethod, nullptr, &start);
    if (rc != 0 || start == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: failed to resolve managed Start rc=0x%08X", static_cast<unsigned>(rc));
        return false;
    }

    void *tick = nullptr;
    rc = load(assembly.c_str(), type_name, L"Tick", UnmanagedCallersOnlyMethod, nullptr, &tick);
    if (rc != 0 || tick == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: failed to resolve managed Tick rc=0x%08X", static_cast<unsigned>(rc));
        return false;
    }

    void *shutdown = nullptr;
    rc = load(assembly.c_str(), type_name, L"Shutdown", UnmanagedCallersOnlyMethod, nullptr, &shutdown);
    if (rc != 0 || shutdown == nullptr)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: failed to resolve managed Shutdown rc=0x%08X", static_cast<unsigned>(rc));
        return false;
    }

    g_start = reinterpret_cast<managed_start_fn>(start);
    g_tick = reinterpret_cast<managed_tick_fn>(tick);
    g_shutdown = reinterpret_cast<managed_shutdown_fn>(shutdown);
    return true;
}

} // namespace

VISE_PLUGIN_ENTRY(const vise_host_api_v1 *host, vise_plugin_info_v1 *info)
{
    g_host = host;
    if (info != nullptr)
    {
        info->size = sizeof(vise_plugin_info_v1);
        info->abi_major = VISE_ABI_MAJOR;
        info->abi_minor = VISE_ABI_MINOR;
        info->name = vise_str_view_t{"Vendetta", 8};
        info->version = vise_str_view_t{"0.2.0", 5};
        info->author = vise_str_view_t{"Vendetta", 8};
    }

    if (host == nullptr || host->abi_major != VISE_ABI_MAJOR || host->size < sizeof(vise_host_api_v1))
    {
        return VISE_ERR_ABI_MISMATCH;
    }

    if (host->register_tick == nullptr || host->log == nullptr)
    {
        return VISE_ERR_UNAVAILABLE;
    }

    std::wstring managed_dir = module_directory() + L"\\Vendetta";
    log_linef(VISE_LOG_INFO, "Vendetta: loading managed runtime from %ls", managed_dir.c_str());
    if (!resolve_managed_entrypoints(managed_dir))
    {
        return VISE_ERR_UNAVAILABLE;
    }

    int start_result = g_start(host, managed_dir.c_str());
    if (start_result != 0)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: managed Start failed code=%d", start_result);
        return VISE_ERR_INTERNAL;
    }

    vise_status_t status = host->register_tick(host->ctx, &on_tick, nullptr, &g_tick_handle);
    if (status != VISE_OK)
    {
        log_linef(VISE_LOG_ERROR, "Vendetta: register_tick failed status=%d", static_cast<int>(status));
        return status;
    }

    g_tick_registered = true;
    log_line(VISE_LOG_INFO, "Vendetta: plugin ready");
    return VISE_OK;
}

VISE_PLUGIN_SHUTDOWN(const vise_host_api_v1 *host)
{
    if (host != nullptr && g_tick_registered && host->unregister_tick != nullptr)
    {
        host->unregister_tick(host->ctx, g_tick_handle);
        g_tick_registered = false;
    }

    if (g_shutdown != nullptr)
    {
        g_shutdown();
        g_shutdown = nullptr;
    }

    if (g_hostfxr_close != nullptr && g_hostfxr_handle != nullptr)
    {
        g_hostfxr_close(g_hostfxr_handle);
        g_hostfxr_handle = nullptr;
    }

    g_tick = nullptr;
    g_start = nullptr;
}
