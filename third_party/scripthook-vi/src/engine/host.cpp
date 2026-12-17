#include "host.h"
#include "game_code.h"
#include "ped_create.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <utility>

#if defined(_WIN32)
#  ifndef WIN32_LEAN_AND_MEAN
#    define WIN32_LEAN_AND_MEAN
#  endif
#  include <windows.h>
#elif !defined(SHVI_PLATFORM_PS5)
#  ifndef _GNU_SOURCE
#    define _GNU_SOURCE
#  endif
#  include <dlfcn.h>
#endif

namespace shvi::engine {

namespace {
Host* g_host = nullptr;
}

void* PlatformModuleOf(void* address) {
    if (!address) return nullptr;
#if defined(_WIN32)
    HMODULE m = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       static_cast<LPCWSTR>(address), &m);
    return m;
#elif defined(SHVI_PLATFORM_PS5)
    return nullptr;  // the PS5 runtime passes its own ownerOf (it records each plugin's load range)
#else
    Dl_info info;
    if (dladdr(address, &info) && info.dli_fbase) return info.dli_fbase;
    return nullptr;
#endif
}

// The C ABI thunks. Each forwards to the one Host.
struct HostAbi {
    static Host& H() { return *g_host; }

    static void Log(const char* m) { H().Log("[plugin] %s", m ? m : "(null)"); }
    static const char* GameName() { return g_host ? H().cfg_.gameName.c_str() : ""; }
    static std::uint32_t GameBuild() { return g_host ? H().cfg_.gameBuild : 0; }
    static int IsBlocked() { return g_host && H().Blocked() ? 1 : 0; }

    static int ScriptRegister(void* module, shvi_script_fn fn, void* user) {
        if (!g_host || !fn) return SHVI_E_INVALID_ARG;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        H().scheduler_.Add(H().OwnerOf(module), fn, user);
        return SHVI_OK;
    }
    static void ModuleUnregister(void* module) {
        if (g_host) H().RemoveOwner(H().OwnerOf(module));
    }
    static void ScriptWait(std::uint32_t ms) { Scheduler::Wait(ms); }

    static bool InCallback() {
        if (Scheduler::InScript() || H().inTick_) return true;
        if (!H().warnedOffThread_) {
            H().warnedOffThread_ = true;
            H().Log("native_call outside a script callback refused");
        }
        return false;
    }
    static void NativeInit(std::uint64_t hash) {
        if (g_host) H().natives_->Begin(hash);
    }
    static void NativePush64(std::uint64_t v) {
        if (g_host) H().natives_->Push(v);
    }
    static std::uint64_t* NativeCall() {
        if (!g_host) return nullptr;
        Host& h = H();
        std::memset(h.zero_, 0, sizeof(h.zero_));
        if (h.Blocked() || !InCallback()) return h.zero_;
        return h.natives_->Call();
    }
    static int NativeExists(std::uint64_t hash) { return g_host && H().natives_->Exists(hash) ? 1 : 0; }
    static std::uint64_t NativeHashFromId(std::uint64_t id) { return g_host ? H().natives_->HashFromId(id) : 0; }

    static std::uint64_t* GlobalPtr(std::int32_t) { return nullptr; }

    static int KeyboardRegister(shvi_keyboard_fn fn, void* user) {
        if (!g_host || !fn) return SHVI_E_INVALID_ARG;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        std::lock_guard lock(H().cbMutex_);
        H().keys_.push_back({H().OwnerOf(reinterpret_cast<void*>(fn)), reinterpret_cast<void*>(fn), user});
        return SHVI_OK;
    }
    static int TickRegister(void* module, shvi_tick_fn fn, void* user) {
        if (!g_host || !fn) return SHVI_E_INVALID_ARG;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        std::lock_guard lock(H().cbMutex_);
        H().ticks_.push_back({H().OwnerOf(module), reinterpret_cast<void*>(fn), user});
        return SHVI_OK;
    }

    // Not provided by the portable engine (they need a game profile): the plugin sees UNSUPPORTED/NULL
    // and gates the feature, as on a Windows build whose profile lacks the target.
    static int WorldGetAll(std::uint32_t, shvi_entity_ref*, int) { return SHVI_E_UNSUPPORTED; }
    static void* EntityPtr(const shvi_entity_ref*) { return nullptr; }
    static void* StaticPtr(std::uint32_t, std::uint32_t, std::uint32_t) { return nullptr; }
    static int PresentRegister(shvi_present_fn, void*) { return SHVI_E_UNSUPPORTED; }
    static int PresentUnregister(shvi_present_fn, void*) { return SHVI_E_INVALID_ARG; }
    static int ScriptFunctionCall(std::uint32_t program, std::uint32_t offset, const std::uint64_t* args,
                                  std::uint32_t argc, std::uint64_t* ret, std::uint32_t retc) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        return H().scripts_->CallFunction(program, offset, args, argc, ret, retc);
    }
    static int ScriptObjectPin(std::uint64_t object, std::uint64_t* pin) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        if (!object || !pin) return SHVI_E_INVALID_ARG;
        return H().scripts_->PinObject(object, pin);
    }
    static int ScriptObjectUnpin(std::uint64_t pin) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (!pin) return SHVI_E_INVALID_ARG;
        return H().scripts_->UnpinObject(pin);
    }
    static int HudSubtitleShow(const char*, std::int32_t) { return SHVI_E_UNSUPPORTED; }
    static int HudSubtitleClear() { return SHVI_E_UNSUPPORTED; }
    static int HudHelpShow(const char*, std::int32_t, std::uint64_t*) { return SHVI_E_UNSUPPORTED; }
    static int HudHelpClear(std::uint64_t) { return SHVI_E_UNSUPPORTED; }
    static int ScriptContextEnter(std::uint32_t) { return SHVI_E_UNSUPPORTED; }
    static int ScriptContextLeave() { return SHVI_E_UNSUPPORTED; }
    static int ScriptNativeTask(std::uint64_t, std::uint64_t, const std::uint64_t*, std::uint32_t, std::uint64_t*) {
        return SHVI_E_UNSUPPORTED;
    }
    static int ScriptTaskIsCompleted(std::uint64_t, std::int32_t*) { return SHVI_E_UNSUPPORTED; }
    static int ScriptOwnerTick() { return SHVI_OK; }  // no game scripts here: nothing to wait for
    // ABI 1.11: no screen or input here.
    static int InputBlock(std::uint32_t) { return SHVI_E_UNSUPPORTED; }
    static int Notify(const char*, std::int32_t) { return SHVI_E_UNSUPPORTED; }
    static int TextureLoad(void*, const char*, std::uint32_t*) { return SHVI_E_UNSUPPORTED; }
    static int DrawImage(std::uint32_t, float, float, float, float, std::uint32_t) { return SHVI_E_UNSUPPORTED; }
    // ABI 1.13: the platform's game image, when it gave one (HostConfig::gameImage).
    static void* GameImage(std::size_t* size) {
        if (size) *size = 0;
        if (!g_host || H().Blocked() || !H().cfg_.gameImage) return nullptr;
        std::size_t n = 0;
        void* base = H().cfg_.gameImage(&n);
        if (!base) return nullptr;
        if (size) *size = n;
        return base;
    }
    // ABI 1.18: the registry (ui_texture.h) checks and queues; the platform's backend runs from Frame.
    static int UiTextureAdd(void* module, const char* name, const void* data, std::uint32_t size,
                            std::uint64_t* key) {
        if (key) *key = 0;
        if (!g_host) return SHVI_E_NOT_READY;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        return H().uiTextures_.Add(H().OwnerOf(module), name, data, size, key);
    }
    static int UiTextureStatus(const char* name) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        return H().uiTextures_.Status(name);
    }
    static int UiTextureRemove(const char* name) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        return H().uiTextures_.Remove(name);
    }
    // ABI 1.15: the platform's answer for the title's TLS block, when it gave a way to find it (HostConfig::gameTls).
    static void* GameTls() {
        if (!g_host || H().Blocked() || !H().cfg_.gameTls) return nullptr;
        return H().cfg_.gameTls();
    }
    // ABI 1.14: a pattern in the platform's game image. The portable engine knows no sections, so it scans
    // the whole image; a platform that maps more than code there gives a narrower image.
    static void* GameFind(const char* pattern, std::uint32_t* matches) {
        if (matches) *matches = 0;
        std::size_t size = 0;
        const auto* base = static_cast<const std::uint8_t*>(GameImage(&size));
        gamecode::Pattern p;
        if (!base || !gamecode::Parse(pattern, &p)) return nullptr;
        std::uint32_t count = 0;
        const std::uint8_t* first = nullptr;
        gamecode::Scan(p, base, size, gamecode::kMatchLimit, &count, &first);
        if (matches) *matches = count;
        return count == 1 ? const_cast<std::uint8_t*>(first) : nullptr;
    }
    // ABI 1.14: a call on the script thread. The script heap is the script backend's.
    static int GameCall(void* function, std::uint32_t flags, const std::uint64_t* args, std::uint32_t argc,
                        std::uint64_t* ret) {
        if (!g_host) return SHVI_E_NOT_READY;
        if (!function || (argc && !args) || argc > SHVI_CALL_MAX_ARGS || (flags & ~SHVI_CALL_SCRIPT_HEAP))
            return SHVI_E_INVALID_ARG;
        if (H().Blocked()) return SHVI_E_BLOCKED;
        if (!(Scheduler::InScript() || H().inTick_)) return SHVI_E_NOT_READY;
        struct Job {
            void* fn;
            const std::uint64_t* args;
            std::uint32_t argc;
            std::uint64_t result;
        } job{function, args, argc, 0};
        auto run = [](void* p) {
            auto* j = static_cast<Job*>(p);
            j->result = gamecode::Call(j->fn, j->args, j->argc);
        };
        if (flags & SHVI_CALL_SCRIPT_HEAP) {
            const int rc = H().scripts_->RunInScriptHeap(run, &job);
            if (rc != SHVI_OK) return rc;
        } else {
            run(&job);
        }
        if (ret) *ret = job.result;
        return SHVI_OK;
    }
    // ABI 1.14: the platform's hook backend (HostConfig::hooks) rewrites the code; without one (the
    // simulator) both return UNSUPPORTED. The host keeps the owners, as the Windows core does for MinHook.
    static int GameHook(void* module, void* target, void* detour, void** original) {
        if (!g_host) return SHVI_E_NOT_READY;
        Host& h = H();
        if (!h.cfg_.hooks) return SHVI_E_UNSUPPORTED;
        if (!target || !detour || !original) return SHVI_E_INVALID_ARG;
        *original = nullptr;
        if (h.Blocked()) return SHVI_E_BLOCKED;
        void* owner = h.OwnerOf(module);
        std::lock_guard lock(h.hookMutex_);
        for (const Host::Hooked& e : h.hooks_)
            if (e.target == target) {
                h.Log("game_hook %p: already hooked", target);
                return SHVI_E_FAILED;
            }
        for (const Host::PointSlot& p : h.points_)
            if (p.handler == target && p.live) {
                h.Log("game_hook %p: a script point hooks it", target);
                return SHVI_E_FAILED;
            }
        // The caller's own pointer: the backend sets it before the patch goes live, so the detour's first
        // call already finds the original.
        const int rc = h.cfg_.hooks->Hook(target, detour, original);
        if (rc != SHVI_OK) {
            *original = nullptr;
            h.Log("game_hook %p: %d", target, rc);
            return rc;
        }
        h.hooks_.push_back({target, owner});
        return SHVI_OK;
    }
    static int GameUnhook(void* target) {
        if (!g_host) return SHVI_E_NOT_READY;
        Host& h = H();
        if (!h.cfg_.hooks) return SHVI_E_UNSUPPORTED;
        if (!target) return SHVI_E_INVALID_ARG;
        std::lock_guard lock(h.hookMutex_);
        auto it = std::find_if(h.hooks_.begin(), h.hooks_.end(),
                               [target](const Host::Hooked& e) { return e.target == target; });
        if (it == h.hooks_.end()) return SHVI_E_INVALID_ARG;
        const int rc = h.cfg_.hooks->Unhook(target);
        if (rc != SHVI_OK) {
            h.Log("game_unhook %p: %d; the hook stays", target, rc);
            return rc;
        }
        h.hooks_.erase(it);
        return SHVI_OK;
    }
    // ABI 1.17 script points: the native backend names the handler, the hook backend patches it to one detour per
    // slot, which calls the game's handler and then the slot's callbacks.
    using PointHandler = void (*)(void*);
    template <int I>
    static void PointDetour(void* context) {
        Host::PointSlot& s = H().points_[I];
        reinterpret_cast<PointHandler>(s.original)(context);
        if (s.count.load(std::memory_order_acquire)) H().RunPoints(s);
    }
    template <int... I>
    static constexpr std::array<PointHandler, sizeof...(I)> PointDetours(std::integer_sequence<int, I...>) {
        return {&PointDetour<I>...};
    }
    static PointHandler Detour(int slot) {
        static constexpr auto detours = PointDetours(std::make_integer_sequence<int, Host::kMaxPointNatives>{});
        return detours[static_cast<std::size_t>(slot)];
    }
    static int ScriptPointRegister(void* module, std::uint64_t native, shvi_script_point_fn fn, void* user) {
        if (!g_host) return SHVI_E_NOT_READY;
        Host& h = H();
        if (!fn) return SHVI_E_INVALID_ARG;
        if (h.Blocked()) return SHVI_E_BLOCKED;
        if (!h.cfg_.hooks) return SHVI_E_UNSUPPORTED;
        void* handler = h.natives_->Handler(native);
        if (!handler) {
            h.Log("script_point_register 0x%016llX: no script native handler", static_cast<unsigned long long>(native));
            return SHVI_E_UNSUPPORTED;
        }
        const Host::PointEntry entry{h.OwnerOf(module), fn, user};
        std::lock_guard lock(h.hookMutex_);
        int index = -1, unused = -1;
        for (int i = 0; i < Host::kMaxPointNatives; ++i) {
            if (h.points_[i].handler == handler) index = i;
            else if (!h.points_[i].handler && unused < 0) unused = i;
        }
        if (index < 0 || !h.points_[index].live)
            for (const Host::Hooked& e : h.hooks_)
                if (e.target == handler) {
                    h.Log("script_point_register: handler %p has a game_hook", handler);
                    return SHVI_E_FAILED;
                }
        if (index < 0) {
            if (unused < 0) {
                h.Log("script_point_register: script points on %d natives already", Host::kMaxPointNatives);
                return SHVI_E_FAILED;
            }
            index = unused;
            h.points_[index].handler = handler;
        }
        Host::PointSlot& s = h.points_[index];
        {
            std::lock_guard points(h.pointMutex_);
            for (const Host::PointEntry& e : s.entries)
                if (e.fn == fn && e.user == user) return SHVI_E_INVALID_ARG;
            s.entries.push_back(entry);
            s.count.store(s.entries.size(), std::memory_order_release);
        }
        if (!s.live) {
            const int rc = h.cfg_.hooks->Hook(handler, reinterpret_cast<void*>(Detour(index)), &s.original);
            if (rc != SHVI_OK) {
                h.Log("script_point_register: hooking handler %p: %d", handler, rc);
                std::lock_guard points(h.pointMutex_);
                s.entries.pop_back();
                s.count.store(s.entries.size(), std::memory_order_release);
                if (s.entries.empty() && index == unused) s.handler = nullptr;  // never hooked: free again
                return rc;
            }
            s.live = true;
        }
        return SHVI_OK;
    }
    static int ScriptPointUnregister(std::uint64_t native, shvi_script_point_fn fn, void* user) {
        if (!g_host) return SHVI_E_NOT_READY;
        Host& h = H();
        if (!h.cfg_.hooks) return SHVI_E_UNSUPPORTED;
        void* handler = fn ? h.natives_->Handler(native) : nullptr;
        if (!handler) return SHVI_E_INVALID_ARG;
        std::lock_guard lock(h.hookMutex_);
        bool removed = false;
        for (Host::PointSlot& s : h.points_) {
            if (s.handler != handler) continue;
            std::lock_guard points(h.pointMutex_);
            for (auto it = s.entries.begin(); it != s.entries.end(); ++it)
                if (it->fn == fn && it->user == user) {
                    s.entries.erase(it);
                    s.count.store(s.entries.size(), std::memory_order_release);
                    removed = true;
                    break;
                }
        }
        if (!removed) return SHVI_E_INVALID_ARG;
        h.UnhookIdlePoints();
        return SHVI_OK;
    }

    // ABI 1.12: create a ped through the script backend.
    static int PedCreate(std::uint64_t model, float x, float y, float z, float heading, std::uint32_t timeoutMs,
                         shvi_entity_ref* out) {
        if (!g_host) return SHVI_E_NOT_READY;
        Host& h = H();
        if (h.Blocked()) return SHVI_E_BLOCKED;
        if (!h.scripts_->SupportsPedCreate()) {  // no game to create a ped in (sim, null backend)
            if (!out || !model) return SHVI_E_INVALID_ARG;
            return SHVI_E_UNSUPPORTED;
        }

        pedcreate::Ops ops;
        ops.blocked = [] { return H().Blocked(); };
        ops.inFiber = [] { return Scheduler::InScript(); };
        ops.supported = [&h] { return h.scripts_->SupportsPedCreate(); };
        ops.ownerTick = [&h] { return h.scripts_->OwnerTick(); };
        ops.start = [&h](std::uint64_t m, float px, float py, float pz, float hd, std::uint64_t* task) {
            return h.scripts_->PedCreateStart(m, px, py, pz, hd, task);
        };
        ops.pin = [&h](std::uint64_t task, std::uint64_t* pin) { return h.scripts_->PinObject(task, pin); };
        ops.unpin = [&h](std::uint64_t pin) { return h.scripts_->UnpinObject(pin); };
        ops.isCompleted = [&h](std::uint64_t task, std::int32_t* done) {
            return h.scripts_->TaskIsCompleted(task, done);
        };
        ops.readTask = [&h](std::uint64_t task, std::int32_t* status, std::uint64_t ref[2]) {
            return h.scripts_->ReadCreationTask(task, status, ref);
        };
        ops.setVisible = [&h](const std::uint64_t ref[2]) {
            if (!h.natives_ || !h.natives_->Exists(shvi_engine_hash("SET_ENTITY_VISIBLE"))) return;
            h.natives_->Begin(shvi_engine_hash("SET_ENTITY_VISIBLE"));
            h.natives_->Push(ref[0]);
            h.natives_->Push(ref[1]);
            h.natives_->Push(1);
            h.natives_->Call();
        };
        ops.wait = [](std::uint32_t ms) { Scheduler::Wait(ms); };
        ops.nowMs = [&h]() -> std::uint64_t {
            if (h.cfg_.clock) return h.cfg_.clock();
#if defined(_WIN32)
            return GetTickCount64();
#else
            return 0;
#endif
        };
        ops.log = [&h](const std::string& m) { h.Log("%s", m.c_str()); };
        return pedcreate::Run(ops, model, x, y, z, heading, timeoutMs, out);
    }
};

Host::Host(HostConfig cfg)
    : cfg_(std::move(cfg)),
      natives_(cfg_.natives ? cfg_.natives : &nullNatives_),
      scripts_(cfg_.scripts ? cfg_.scripts : &nullScripts_),
      scheduler_(cfg_.clock) {
    g_host = this;
    api_.size = sizeof(shvi_api);
    api_.abi_major = SHVI_ABI_MAJOR;
    api_.abi_minor = SHVI_ABI_MINOR;
    api_.log = &HostAbi::Log;
    api_.game_name = &HostAbi::GameName;
    api_.game_build = &HostAbi::GameBuild;
    api_.is_blocked = &HostAbi::IsBlocked;
    api_.script_register = &HostAbi::ScriptRegister;
    api_.module_unregister = &HostAbi::ModuleUnregister;
    api_.script_wait = &HostAbi::ScriptWait;
    api_.native_init = &HostAbi::NativeInit;
    api_.native_push64 = &HostAbi::NativePush64;
    api_.native_call = &HostAbi::NativeCall;
    api_.global_ptr = &HostAbi::GlobalPtr;
    api_.keyboard_register = &HostAbi::KeyboardRegister;
    api_.tick_register = &HostAbi::TickRegister;
    api_.world_get_all = &HostAbi::WorldGetAll;
    api_.entity_ptr = &HostAbi::EntityPtr;
    api_.static_ptr = &HostAbi::StaticPtr;
    api_.present_register = &HostAbi::PresentRegister;
    api_.present_unregister = &HostAbi::PresentUnregister;
    api_.native_exists = &HostAbi::NativeExists;
    api_.script_function_call = &HostAbi::ScriptFunctionCall;
    api_.script_object_pin = &HostAbi::ScriptObjectPin;
    api_.script_object_unpin = &HostAbi::ScriptObjectUnpin;
    api_.hud_subtitle_show = &HostAbi::HudSubtitleShow;
    api_.hud_subtitle_clear = &HostAbi::HudSubtitleClear;
    api_.hud_help_show = &HostAbi::HudHelpShow;
    api_.hud_help_clear = &HostAbi::HudHelpClear;
    api_.script_context_enter = &HostAbi::ScriptContextEnter;
    api_.script_context_leave = &HostAbi::ScriptContextLeave;
    api_.script_native_task = &HostAbi::ScriptNativeTask;
    api_.script_task_is_completed = &HostAbi::ScriptTaskIsCompleted;
    api_.script_owner_tick = &HostAbi::ScriptOwnerTick;
    api_.input_block = &HostAbi::InputBlock;
    api_.notify = &HostAbi::Notify;
    api_.texture_load = &HostAbi::TextureLoad;
    api_.draw_image = &HostAbi::DrawImage;
    api_.ped_create = &HostAbi::PedCreate;
    api_.game_image = &HostAbi::GameImage;
    api_.game_find = &HostAbi::GameFind;
    api_.game_call = &HostAbi::GameCall;
    api_.game_hook = &HostAbi::GameHook;
    api_.game_unhook = &HostAbi::GameUnhook;
    api_.game_tls = &HostAbi::GameTls;
    api_.native_hash_from_id = &HostAbi::NativeHashFromId;
    api_.script_point_register = &HostAbi::ScriptPointRegister;
    api_.script_point_unregister = &HostAbi::ScriptPointUnregister;
    api_.ui_texture_add = &HostAbi::UiTextureAdd;
    api_.ui_texture_status = &HostAbi::UiTextureStatus;
    api_.ui_texture_remove = &HostAbi::UiTextureRemove;
    if (cfg_.uiTextures) {
        uiTextures_.SetLog([this](const std::string& m) { Log("%s", m.c_str()); });
        uiTextures_.SetBackend(cfg_.uiTextures);
    }
}

Host::~Host() {
    RemoveHooks(nullptr);  // the game must not keep jumping into plugins once the host is gone
    RemovePoints(nullptr);
    if (g_host == this) g_host = nullptr;
}

Host* Host::Current() { return g_host; }

void Host::Log(const char* fmt, ...) {
    char line[1024];
    va_list ap;
    va_start(ap, fmt);
    std::vsnprintf(line, sizeof(line), fmt, ap);
    va_end(ap);
    if (cfg_.log) cfg_.log(line);
    else std::fprintf(stderr, "%s\n", line);
}

void* Host::OwnerOf(void* address) const {
    if (loadingOwner_) return loadingOwner_;
    void* m = cfg_.ownerOf ? cfg_.ownerOf(address) : PlatformModuleOf(address);
    return m ? m : address;
}

void Host::Frame() {
    if (Blocked()) return;
    if (pluginCode_.test_and_set(std::memory_order_acquire)) return;  // a script point runs on another thread
    struct Release {
        std::atomic_flag& f;
        ~Release() { f.clear(std::memory_order_release); }
    } release{pluginCode_};
    std::vector<Callback> ticks;
    {
        std::lock_guard lock(cbMutex_);
        ticks = ticks_;
    }
    inTick_ = true;
    for (auto& t : ticks) reinterpret_cast<shvi_tick_fn>(t.fn)(t.user);
    inTick_ = false;
    scheduler_.Tick();
    // After every plugin ran: pictures added this frame go to the game, removed ones are let go.
    if (!Blocked())
        uiTextures_.Pump(cfg_.clock ? cfg_.clock()
                                    : static_cast<std::uint64_t>(std::chrono::duration_cast<std::chrono::milliseconds>(
                                          std::chrono::steady_clock::now().time_since_epoch())
                                                                     .count()));
}

void Host::Key(std::uint32_t vk, bool down) {
    if (Blocked()) return;
    std::vector<Callback> keys;
    {
        std::lock_guard lock(cbMutex_);
        keys = keys_;
    }
    for (auto& k : keys) reinterpret_cast<shvi_keyboard_fn>(k.fn)(vk, down ? 1 : 0, k.user);
}

void Host::Block(const char* why) {
    if (blocked_.exchange(true)) return;
    Log("online guard latched: %s; every script is stopped for this session", why ? why : "?");
    scheduler_.KillAll();
    std::lock_guard lock(cbMutex_);
    ticks_.clear();
    keys_.clear();
}

void Host::RemoveHooks(void* owner) {
    if (!cfg_.hooks) return;
    std::lock_guard lock(hookMutex_);
    // Newest first, so hooks a plugin stacked come off in reverse order.
    for (auto it = hooks_.end(); it != hooks_.begin();) {
        --it;
        if (owner && it->owner != owner) continue;
        const int rc = cfg_.hooks->Unhook(it->target);
        // The entry goes even when that fails: its owner is going away and cannot ask again.
        if (rc != SHVI_OK) Log("game_unhook %p (owner going): %d", it->target, rc);
        it = hooks_.erase(it);
    }
}

void Host::RemoveOwner(void* owner) {
    RemoveHooks(owner);  // before the plugin's detours go away
    RemovePoints(owner);
    uiTextures_.RemoveOwner(owner);
    scheduler_.RemoveOwner(owner);
    std::lock_guard lock(cbMutex_);
    auto gone = [owner](const Callback& c) { return c.owner == owner; };
    ticks_.erase(std::remove_if(ticks_.begin(), ticks_.end(), gone), ticks_.end());
    keys_.erase(std::remove_if(keys_.begin(), keys_.end(), gone), keys_.end());
}

// A game script called a native with script points. Plugin code runs one piece at a time: when the tick or another
// point holds the turn (including a plugin's own call that reached this handler), this call gets no callbacks.
void Host::RunPoints(PointSlot& s) {
    if (Blocked() || pluginCode_.test_and_set(std::memory_order_acquire)) return;
    struct Release {
        std::atomic_flag& f;
        ~Release() { f.clear(std::memory_order_release); }
    } release{pluginCode_};
    std::vector<PointEntry> run;
    {
        std::lock_guard lock(pointMutex_);
        run = s.entries;
    }
    inTick_ = true;  // natives and game_call allowed, script_wait a no-op (not a fiber)
    for (const PointEntry& e : run) {
        {
            std::lock_guard lock(pointMutex_);  // an earlier callback may have removed this one
            bool still = false;
            for (const PointEntry& x : s.entries) still |= x.fn == e.fn && x.user == e.user && x.owner == e.owner;
            if (!still) continue;
        }
        bool threw = false;
        try {
            e.fn(e.user);
        } catch (...) {
            threw = true;
        }
        if (threw) {
            Log("script point %p threw: unregistered", reinterpret_cast<void*>(e.fn));
            std::lock_guard lock(pointMutex_);
            auto it = std::find_if(s.entries.begin(), s.entries.end(), [&e](const PointEntry& x) {
                return x.fn == e.fn && x.user == e.user && x.owner == e.owner;
            });
            if (it != s.entries.end()) s.entries.erase(it);
            s.count.store(s.entries.size(), std::memory_order_release);
        }
        if (Blocked()) break;
    }
    inTick_ = false;
}

void Host::UnhookIdlePoints() {
    if (!cfg_.hooks) return;
    for (PointSlot& s : points_)
        if (s.live && s.count.load(std::memory_order_acquire) == 0) {
            const int rc = cfg_.hooks->Unhook(s.handler);
            if (rc != SHVI_OK) Log("script point: unhooking handler %p: %d; it stays hooked", s.handler, rc);
            else s.live = false;  // the slot keeps its handler: a game thread may still be in its detour
        }
}

void Host::RemovePoints(void* owner) {
    std::lock_guard lock(hookMutex_);
    {
        std::lock_guard points(pointMutex_);
        for (PointSlot& s : points_) {
            if (owner)
                s.entries.erase(std::remove_if(s.entries.begin(), s.entries.end(),
                                               [owner](const PointEntry& e) { return e.owner == owner; }),
                                s.entries.end());
            else
                s.entries.clear();
            s.count.store(s.entries.size(), std::memory_order_release);
        }
    }
    UnhookIdlePoints();
}

}  // namespace shvi::engine
