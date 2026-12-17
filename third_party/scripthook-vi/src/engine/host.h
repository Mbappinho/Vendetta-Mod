// PORTABLE. The plugin-facing engine: builds the shvi_api table (sdk/include/shvi/shvi.h) on top
// of a platform's native backend, clock and log, and drives scripts, tick and key callbacks.
//
// Used by the offline simulator (tools/sim) and the PS5 runtime (platforms/ps5/runtime). The
// Windows game core (src/core) predates it and keeps its own, in-game verified, implementation
// of the same ABI; both obey the same contract, which tests/engine checks against this one.
//
// One Host per process (the C ABI has no context pointer); Host::Current() is that instance.
#pragma once
#include "scheduler.h"
#include "ui_texture.h"

#include <shvi/shvi.h>

#include <atomic>
#include <cstdint>
#include <functional>
#include <mutex>
#include <string>
#include <vector>

namespace shvi::engine {

// How natives reach the game on this platform. All calls come from a script or tick callback.
class NativeBackend {
public:
    virtual ~NativeBackend() = default;
    virtual void Begin(std::uint64_t hash) = 0;
    virtual void Push(std::uint64_t value) = 0;
    virtual std::uint64_t* Call() = 0;  // return slots, valid until the next Begin
    virtual bool Exists(std::uint64_t hash) = 0;
    // ABI 1.16 native_hash_from_id: the engine hash (as Begin takes it) of the native whose handler carries
    // `id`, or 0 when the platform's native table has none. Any thread. Default: no table.
    virtual std::uint64_t HashFromId(std::uint64_t /*id*/) { return 0; }
    // ABI 1.17 script points: the handler the game's scripts call for `hash`, a void(void* context) function the
    // host hooks through the HookBackend; nullptr when the platform has none (the default: no script points).
    virtual void* Handler(std::uint64_t /*hash*/) { return nullptr; }
};

// A backend with nothing bound: every call returns zeros. The default until a platform has a
// native table for the running build (PS5 today).
class NullNatives final : public NativeBackend {
public:
    void Begin(std::uint64_t) override { ret_[0] = ret_[1] = ret_[2] = ret_[3] = 0; }
    void Push(std::uint64_t) override {}
    std::uint64_t* Call() override { return ret_; }
    bool Exists(std::uint64_t) override { return false; }

private:
    std::uint64_t ret_[4] = {};
};

// How the async "script function" ABI (1.6/1.7) reaches the game: calling the game's own script-VM
// wrappers (spawn a ped/object/vehicle, which return a Task), and pinning a returned object so the
// script runtime does not reclaim it. All calls come from a script or tick callback, on a game script
// thread. The default backend supports none of it (UNSUPPORTED), as on a Windows build whose profile
// lacks the targets.
class ScriptBackend {
public:
    virtual ~ScriptBackend() = default;
    // Run program `programHash`'s function at `codeOffset` with `argc` cells, writing `retc` result cells.
    virtual int CallFunction(std::uint32_t /*programHash*/, std::uint32_t /*codeOffset*/,
                             const std::uint64_t* /*args*/, std::uint32_t /*argc*/, std::uint64_t* /*ret*/,
                             std::uint32_t /*retc*/) {
        return SHVI_E_UNSUPPORTED;
    }
    // Hold a strong, script-owned reference to a script object; *pin is an opaque id for Unpin.
    virtual int PinObject(std::uint64_t /*object*/, std::uint64_t* /*pin*/) { return SHVI_E_UNSUPPORTED; }
    virtual int UnpinObject(std::uint64_t /*pin*/) { return SHVI_E_UNSUPPORTED; }

    // ABI 1.12 ped_create virtuals: match GameProfile interface (game_profile.h).
    virtual bool SupportsPedCreate() const { return false; }
    virtual int PedCreateStart(std::uint64_t /*model*/, float /*x*/, float /*y*/, float /*z*/,
                               float /*heading*/, std::uint64_t* /*task*/) {
        return SHVI_E_UNSUPPORTED;
    }
    virtual int ReadCreationTask(std::uint64_t /*task*/, std::int32_t* /*status*/, std::uint64_t /*ref*/[2]) {
        return SHVI_E_UNSUPPORTED;
    }
    virtual int TaskIsCompleted(std::uint64_t /*task*/, std::int32_t* /*done*/) {
        return SHVI_E_UNSUPPORTED;
    }
    virtual int OwnerTick() { return SHVI_OK; }
    // ABI 1.14 game_call with SHVI_CALL_SCRIPT_HEAP: run fn(user) inside the game's script heap.
    virtual int RunInScriptHeap(void (* /*fn*/)(void*), void* /*user*/) { return SHVI_E_UNSUPPORTED; }
};

class NullScripts final : public ScriptBackend {};

// How ABI 1.14 game_hook rewrites the game's code on this platform. The host checks the arguments and the
// online guard, keeps one hook per target, records which plugin owns each hook, and removes a plugin's
// hooks when it unloads (module_unregister, a failed load, plugin unload) and every hook left when the Host
// goes. The backend only patches code. The host serializes the calls; they can come from any thread.
// Without a backend (HostConfig::hooks unset), game_hook and game_unhook return SHVI_E_UNSUPPORTED.
class HookBackend {
public:
    virtual ~HookBackend() = default;
    // Make the function at `target` run `detour`. `original` is the plugin's own pointer: store the function
    // that runs the game's own code there BEFORE the patch goes live, since the detour can run at once and
    // calls through it. SHVI_E_FAILED for code it cannot hook, SHVI_E_UNSUPPORTED while it cannot hook at
    // all (for example a helper process that is gone), or another status; the host passes it on and
    // clears *original.
    virtual int Hook(void* target, void* detour, void** original) = 0;
    // Put the game's code back. A call already inside the detour finishes in it, so the backend keeps the
    // memory that `original` points to.
    virtual int Unhook(void* target) = 0;
};

struct HostConfig {
    std::string gameName = "GTA VI";
    std::uint32_t gameBuild = 0;
    std::string platform = SHVI_PLATFORM_NAME;
    std::function<void(const char*)> log;       // one line, no newline
    Scheduler::Clock clock;                     // ms; default steady_clock
    NativeBackend* natives = nullptr;           // default NullNatives
    ScriptBackend* scripts = nullptr;           // default NullScripts
    HookBackend* hooks = nullptr;               // ABI 1.14 game_hook; default none. Must outlive the Host
    std::function<void*(void*)> ownerOf;        // address -> module; default: platform lookup
    std::function<void*(std::size_t*)> gameImage;  // ABI 1.13 game_image: base and size; default none
    std::function<void*()> gameTls;             // ABI 1.15 game_tls: the title's TLS block, this thread; default none
    uitex::Backend* uiTextures = nullptr;       // ABI 1.18 ui_texture_*; default none (UNSUPPORTED). Called from
                                                // Frame only. Must outlive the Host
};

class Host {
public:
    explicit Host(HostConfig cfg);
    ~Host();
    Host(const Host&) = delete;
    Host& operator=(const Host&) = delete;

    static Host* Current();
    const shvi_api* Api() const { return &api_; }

    // Once per frame on the script thread: tick callbacks, then script fibers. Skipped while a script point runs
    // on another thread (plugin code runs one piece at a time).
    void Frame();
    // Input from the platform (window messages, pad mapping); any thread.
    void Key(std::uint32_t vk, bool down);
    // Online guard: stop every script for the rest of the session.
    void Block(const char* why);
    bool Blocked() const { return blocked_.load(); }
    // Removes the owner's game hooks first, then its scripts and callbacks, and lets go of its ui textures.
    void RemoveOwner(void* owner);

    // While a plugin's load function runs, everything it registers belongs to it, whatever handle
    // it passes (the loader sets this; platforms without dladdr rely on it).
    void SetLoadingOwner(void* owner) { loadingOwner_ = owner; }

    Scheduler& Scripts() { return scheduler_; }
    const uitex::Registry& uiTexturesForTest() const { return uiTextures_; }
    void Log(const char* fmt, ...);
    void* OwnerOf(void* address) const;

private:
    friend struct HostAbi;
    struct Callback { void* owner; void* fn; void* user; };
    struct Hooked { void* target; void* owner; };
    void RemoveHooks(void* owner);  // every hook of `owner`, or every hook when nullptr

    // ABI 1.17 script points: one hooked handler per slot, never freed (a game thread may be in its detour).
    // Slot fields change under hookMutex_; the callback lists also under pointMutex_.
    struct PointEntry { void* owner; shvi_script_point_fn fn; void* user; };
    struct PointSlot {
        void* handler = nullptr;  // null: free
        void* original = nullptr; // the backend's original, written before the patch goes live
        bool live = false;        // hooked now
        std::atomic<std::size_t> count{0};
        std::vector<PointEntry> entries;
    };
    static constexpr int kMaxPointNatives = 16;
    void RunPoints(PointSlot& slot);
    void RemovePoints(void* owner);  // every script point of `owner`, or all when nullptr
    void UnhookIdlePoints();         // under hookMutex_

    HostConfig cfg_;
    NullNatives nullNatives_;
    NativeBackend* natives_;
    NullScripts nullScripts_;
    ScriptBackend* scripts_;
    Scheduler scheduler_;
    shvi_api api_{};
    std::atomic<bool> blocked_{false};
    std::mutex cbMutex_;
    std::vector<Callback> ticks_, keys_;
    std::mutex hookMutex_;  // held across backend calls: one hook change at a time
    std::vector<Hooked> hooks_;
    PointSlot points_[kMaxPointNatives];
    std::mutex pointMutex_;
    std::atomic_flag pluginCode_ = ATOMIC_FLAG_INIT;  // held by Frame and by each script point run
    bool inTick_ = false;  // a tick callback or script point runs: natives and game_call allowed
    uitex::Registry uiTextures_;  // ABI 1.18; pumped at the end of Frame
    void* loadingOwner_ = nullptr;
    bool warnedOffThread_ = false;
    std::uint64_t zero_[4] = {};
};

// The platform's own address -> module lookup (GetModuleHandleEx / dladdr). nullptr if unknown.
void* PlatformModuleOf(void* address);

}  // namespace shvi::engine
