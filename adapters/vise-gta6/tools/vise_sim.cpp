// Portable offline VISE ABI 1.10 simulator for CI verification of vendetta_vise (.asi / .so).
#include <vise.h>
#include <vise_builtins.hpp>
#include <vise_natives.hpp>

#include <algorithm>
#include <atomic>
#include <bit>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <memory>
#include <mutex>
#include <random>
#include <set>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#if defined(_WIN32)
#  ifndef NOMINMAX
#    define NOMINMAX
#  endif
#  include <windows.h>
#else
#  include <dlfcn.h>
#endif

namespace {

namespace N = vise::natives;

struct Fiber {
    std::uint32_t id = 0;
    vise_script_fn fn = nullptr;
    void* user = nullptr;
    std::atomic<bool> cancelled{false};
    double wakeMs = 0.0;
    std::thread thread;
};

struct KeyEvent {
    int frame = 0;
    std::uint32_t vk = 0;
    bool sent = false;
};

std::mutex g_logMutex;
std::vector<std::string> g_logs;
std::set<std::string> g_missingNatives;
bool g_simOnline = false;

std::mutex g_simMutex;
std::condition_variable g_simCv;
double g_simMs = 0.0;
bool g_shutdown = false;
std::vector<std::shared_ptr<Fiber>> g_fibers;
std::uint32_t g_nextFiberId = 1;

std::mutex g_keyMutex;
vise_key_fn g_keyFn = nullptr;
void* g_keyUser = nullptr;
std::uint32_t g_keyHandleId = 0;

thread_local Fiber* t_currentFiber = nullptr;

void VISE_CALL HostLog(void*, vise_log_level_t, vise_str_view_t msg) {
    std::lock_guard lock(g_logMutex);
    std::string line = msg.data ? std::string(msg.data, msg.len) : std::string();
    g_logs.push_back(line);
    std::cout << "[vise_sim] " << line << "\n";
}

vise_status_t VISE_CALL HostQueryCap(void*, vise_str_view_t name, int32_t* out) {
    if (!out) return VISE_ERR_INVALID_ARG;
    const std::string_view sv = name.data ? std::string_view(name.data, name.len) : std::string_view{};
    *out = (sv == "natives" || sv == "fibers" || sv == "keyboard") ? 1 : 0;
    return VISE_OK;
}

vise_status_t VISE_CALL HostTargetImage(void*, vise_target_image_info_v1* out) {
    if (!out || out->size < sizeof(vise_target_image_info_v1)) return VISE_ERR_INVALID_ARG;
    static constexpr char kBuild[] = "simulated";
    out->coff_timestamp = 0;
    out->base_address = 0;
    out->image_size = 0;
    out->build = {kBuild, sizeof(kBuild) - 1};
    return VISE_OK;
}

vise_status_t VISE_CALL HostResolveNative(void*, vise_str_view_t name, std::uint64_t* outHash) {
    if (!outHash) return VISE_ERR_INVALID_ARG;
    const std::string sv = name.data ? std::string(name.data, name.len) : std::string();
    if (g_missingNatives.count(sv)) {
        *outHash = 0u;
        return VISE_ERR_NOT_FOUND;
    }
    *outHash = 1u;
    return VISE_OK;
}

vise_status_t VISE_CALL HostInvokeNative(void*, std::uint64_t hash, vise_native_ctx_v1* ctx) {
    if (!ctx) return VISE_ERR_INVALID_ARG;
    ctx->return_count = 0;
    auto retBool = [&](bool b) { ctx->returns[0] = b ? 1u : 0u; ctx->return_count = 1; };
    auto retI32 = [&](std::int32_t v) { ctx->returns[0] = static_cast<std::uint32_t>(v); ctx->return_count = 1; };
    auto retU64 = [&](std::uint64_t v) { ctx->returns[0] = v; ctx->return_count = 1; };
    auto retHandle = [&](std::uint64_t lo, std::uint64_t hi) {
        ctx->returns[0] = lo;
        ctx->returns[1] = hi;
        ctx->return_count = 2;
    };
    auto retVec3 = [&](float x, float y, float z) {
        ctx->returns[0] = static_cast<std::uint64_t>(std::bit_cast<std::uint32_t>(x)) |
                          (static_cast<std::uint64_t>(std::bit_cast<std::uint32_t>(y)) << 32u);
        ctx->returns[1] = static_cast<std::uint64_t>(std::bit_cast<std::uint32_t>(z));
        ctx->return_count = 2;
    };

    if (hash == N::PLAYER::PLAYER_PED_ID) retHandle(1u, 1u);
    else if (hash == N::PLAYER::PLAYER_ID) retI32(1);
    else if (hash == N::PLAYER::IS_PLAYER_PLAYING) retBool(true);
    else if (hash == N::NETWORK::NETWORK_GET_ENTITY_IS_NETWORKED) retBool(g_simOnline);
    else if (hash == N::NETWORK::NETWORK_IS_IN_TUTORIAL_SESSION) retBool(false);
    else if (hash == N::NETWORK::NETWORK_IS_PLAYER_ACTIVE) {
        const std::int32_t idx = ctx->arg_count > 0 ? static_cast<std::int32_t>(ctx->args[0]) : -1;
        retBool(idx == 0 || (g_simOnline && idx == 1));
    }
    else if (hash == N::CAMERA::IS_GAMEPLAY_CAM_RENDERING) retBool(true);
    else if (hash == N::ENTITY::DOES_ENTITY_EXIST) retBool(true);
    else if (hash == N::ENTITY::GET_ENTITY_COORDS) retVec3(100.0f, 200.0f, 30.0f);
    else if (hash == N::ENTITY::GET_ENTITY_HEADING) ctx->returns[0] = std::bit_cast<std::uint32_t>(0.0f), ctx->return_count = 1;
    else if (hash == N::ENTITY::GET_ENTITY_HEALTH || hash == N::ENTITY::GET_ENTITY_MAX_HEALTH) retI32(200);
    else if (hash == N::ENTITY::GET_ENTITY_MODEL) retU64(0x1122334455667788ULL);
    else if (hash == N::CLOCK::GET_CLOCK_YEAR) retI32(2026);
    else if (hash == N::CLOCK::GET_CLOCK_MONTH) retI32(12);
    else if (hash == N::CLOCK::GET_CLOCK_DAY_OF_MONTH) retI32(22);
    else if (hash == N::CLOCK::GET_CLOCK_HOURS) retI32(12);
    else if (hash == N::CLOCK::GET_CLOCK_MINUTES) retI32(0);
    else if (hash == N::SCRIPT::SCRIPT_THREAD_ITERATOR_GET_NEXT_THREAD_ID) retI32(0);
    else if (hash == vise::subtitle::show_native_hash) retI32(1);
    else if (hash == vise::wardrobe::item_count_hash) retI32(0);
    else if (hash == 0x56495345484E5431ULL) retI32(1);  // VISE::_SHOW_HINT
    else if (hash == 0x5649534553544F02ULL) retBool(false);  // VISE::_IS_MISSION_ACTIVE
    return VISE_OK;
}

vise_status_t VISE_CALL HostRegisterScript(void*, vise_script_fn fn, void* user, vise_handle_t* out) {
    if (!fn || !out) return VISE_ERR_INVALID_ARG;
    auto f = std::make_shared<Fiber>();
    {
        std::lock_guard lock(g_simMutex);
        f->id = g_nextFiberId++;
        f->fn = fn;
        f->user = user;
        f->wakeMs = g_simMs;
        g_fibers.push_back(f);
    }
    f->thread = std::thread([f]() {
        t_currentFiber = f.get();
        f->fn(f->user);
        t_currentFiber = nullptr;
    });
    out->id = f->id;
    out->generation = 1u;
    return VISE_OK;
}

vise_status_t VISE_CALL HostUnregisterScript(void*, vise_handle_t h) {
    std::shared_ptr<Fiber> target;
    {
        std::lock_guard lock(g_simMutex);
        for (auto& f : g_fibers) {
            if (f->id == h.id) {
                f->cancelled = true;
                target = f;
                break;
            }
        }
    }
    g_simCv.notify_all();
    return target ? VISE_OK : VISE_ERR_NOT_FOUND;
}

vise_status_t VISE_CALL HostScriptWait(void*, double ms) {
    Fiber* self = t_currentFiber;
    if (!self) return VISE_ERR_UNAVAILABLE;
    std::unique_lock lock(g_simMutex);
    const double target = g_simMs + std::max(0.0, ms);
    g_simCv.wait(lock, [&] { return g_shutdown || self->cancelled.load() || g_simMs >= target; });
    return (g_shutdown || self->cancelled.load()) ? VISE_ERR_UNAVAILABLE : VISE_OK;
}

vise_status_t VISE_CALL HostRegisterKey(void*, vise_key_fn fn, void* user, vise_handle_t* out) {
    if (!fn || !out) return VISE_ERR_INVALID_ARG;
    std::lock_guard lock(g_keyMutex);
    g_keyFn = fn;
    g_keyUser = user;
    g_keyHandleId = 1u;
    out->id = 1u;
    out->generation = 1u;
    return VISE_OK;
}

vise_status_t VISE_CALL HostUnregisterKey(void*, vise_handle_t h) {
    std::lock_guard lock(g_keyMutex);
    if (h.id == g_keyHandleId) {
        g_keyFn = nullptr;
        g_keyUser = nullptr;
        g_keyHandleId = 0u;
    }
    return VISE_OK;
}

void* LoadPlugin(const char* path) {
#if defined(_WIN32)
    return LoadLibraryA(path);
#else
    return dlopen(path, RTLD_NOW | RTLD_LOCAL);
#endif
}

void* GetSym(void* lib, const char* name) {
#if defined(_WIN32)
    return reinterpret_cast<void*>(GetProcAddress(static_cast<HMODULE>(lib), name));
#else
    return dlsym(lib, name);
#endif
}

}  // namespace

int main(int argc, char** argv) {
    if (argc < 2) {
        std::cerr << "usage: vise_sim <plugin> [--frames N] [--frame-ms M] [--key FRAME:VK] [--expect TEXT]\n";
        return 2;
    }
    const char* pluginPath = argv[1];
    int frames = 600;
    int frameMs = 50;
    std::vector<KeyEvent> keys;
    std::vector<std::string> expects;
    std::vector<std::string> forbids;
    bool simulateCrash = false;
    for (int i = 2; i < argc; ++i) {
        const std::string arg = argv[i];
        if (arg == "--frames" && i + 1 < argc) frames = std::atoi(argv[++i]);
        else if (arg == "--frame-ms" && i + 1 < argc) frameMs = std::atoi(argv[++i]);
        else if (arg == "--expect" && i + 1 < argc) expects.push_back(argv[++i]);
        else if (arg == "--forbid" && i + 1 < argc) forbids.push_back(argv[++i]);
        else if (arg == "--missing-native" && i + 1 < argc) g_missingNatives.insert(argv[++i]);
        else if (arg == "--online") g_simOnline = true;
        else if (arg == "--simulate-crash") simulateCrash = true;
        else if (arg == "--key" && i + 1 < argc) {
            const std::string spec = argv[++i];
            const auto colon = spec.find(':');
            if (colon != std::string::npos) {
                KeyEvent ke{};
                ke.frame = std::atoi(spec.substr(0, colon).c_str());
                ke.vk = static_cast<std::uint32_t>(std::strtoul(spec.substr(colon + 1).c_str(), nullptr, 0));
                keys.push_back(ke);
            }
        }
    }

    void* lib = LoadPlugin(pluginPath);
    if (!lib) {
        std::cerr << "vise_sim: failed to load " << pluginPath << "\n";
        return 2;
    }
    auto initFn = reinterpret_cast<vise_plugin_entry_fn>(GetSym(lib, "vise_plugin_init"));
    auto shutFn = reinterpret_cast<vise_plugin_shutdown_fn>(GetSym(lib, "vise_plugin_shutdown"));
    if (!initFn) {
        std::cerr << "vise_sim: vise_plugin_init missing\n";
        return 2;
    }

    vise_host_api_v1 api{};
    api.size = sizeof(api);
    api.abi_major = VISE_ABI_MAJOR;
    api.abi_minor = VISE_ABI_MINOR;
    api.log = HostLog;
    api.query_capability = HostQueryCap;
    api.invoke_native = HostInvokeNative;
    api.resolve_native_name = HostResolveNative;
    api.target_image = HostTargetImage;
    api.register_script = HostRegisterScript;
    api.unregister_script = HostUnregisterScript;
    api.script_wait = HostScriptWait;
    api.register_key = HostRegisterKey;
    api.unregister_key = HostUnregisterKey;

    vise_plugin_info_v1 info{};
    const vise_status_t st = initFn(&api, &info);
    if (st != VISE_OK) {
        std::cerr << "vise_sim: vise_plugin_init failed: " << vise_status_name(st) << "\n";
        return 1;
    }

    // Pace frames in real time so the NativeAOT core thread has time to initialize and tick.
    const int sleepMs = std::clamp(frameMs / 2, 5, 25);
    for (int f = 0; f < frames; ++f) {
        {
            std::lock_guard lock(g_simMutex);
            g_simMs += frameMs;
        }
        g_simCv.notify_all();
        for (auto& k : keys) {
            if (!k.sent && f >= k.frame) {
                bool ready = false;
                {
                    std::lock_guard lock(g_logMutex);
                    for (const std::string& line : g_logs) {
                        if (line.find("ready: slot") != std::string::npos) {
                            ready = true;
                            break;
                        }
                    }
                }
                if (ready || f >= frames - 20) {
                    k.sent = true;
                    std::lock_guard lock(g_keyMutex);
                    if (g_keyFn) g_keyFn(g_keyUser, k.vk, 1, 0);
                }
            }
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(sleepMs));
        if (simulateCrash && f >= 20) {
            bool sawNatives = false;
            {
                std::lock_guard lock(g_logMutex);
                for (const std::string& line : g_logs) {
                    if (line.find("natives: all present") != std::string::npos) {
                        sawNatives = true;
                        break;
                    }
                }
            }
            if (sawNatives) {
                std::cout << std::flush;
#if defined(_WIN32)
                TerminateProcess(GetCurrentProcess(), 0u);
#else
                std::_Exit(0);
#endif
            }
        }
    }

    if (simulateCrash) {
        std::cerr << "vise_sim: simulate-crash never saw natives check\n";
        return 1;
    }

    {
        std::lock_guard lock(g_simMutex);
        g_shutdown = true;
    }
    g_simCv.notify_all();
    if (shutFn) shutFn(&api);

    std::vector<std::shared_ptr<Fiber>> fibers;
    {
        std::lock_guard lock(g_simMutex);
        fibers = g_fibers;
    }
    for (auto& f : fibers) {
        if (f->thread.joinable()) f->thread.join();
    }

    int failures = 0;
    std::lock_guard lock(g_logMutex);
    for (const std::string& exp : expects) {
        bool found = false;
        for (const std::string& line : g_logs) {
            if (line.find(exp) != std::string::npos) {
                found = true;
                break;
            }
        }
        if (!found) {
            std::cerr << "vise_sim: MISSING expected log text: \"" << exp << "\"\n";
            ++failures;
        }
    }
    for (const std::string& bad : forbids) {
        for (const std::string& line : g_logs) {
            if (line.find(bad) != std::string::npos) {
                std::cerr << "vise_sim: FORBIDDEN log text present: \"" << bad << "\"\n";
                ++failures;
                break;
            }
        }
    }
    return failures == 0 ? 0 : 1;
}
