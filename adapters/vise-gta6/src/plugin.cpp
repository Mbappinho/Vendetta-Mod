// Vendetta for GTA 6: native VISE plugin (vendetta_vise.asi, build 1.0.2.1).
//
// Thin C++20 host plugin that loads the exact same NativeAOT core (vendetta/Vendetta.Native.dll, ABI 4)
// as the ScriptHook VI plugin. Zero Vendetta rules live here and zero adapter logic is duplicated:
//   - "watch" script fiber: every 250 ms, reads player state, context, clock, mission flag, scripts,
//     wardrobe kits and tracked peds; shows rivals' lines (VISE::_SHOW_SUBTITLE) and HUD notices
//     (vise_gameui_api_v1 tip, falling back to VISE::_SHOW_HINT);
//   - "command" script fiber: every frame, runs the core's ABI 4 commands (find spawn, safety check,
//     async spawn via VISE::_CREATE_PED, attack, flee, release, delete, kept peds for face preservation,
//     and the test.on in-game test commands);
//   - "core" thread: loads vendetta/Vendetta.Native.dll and calls vd_run(&host). .NET never runs on a
//     VISE script fiber.
#include "crash_ring.hpp"
#include "vendetta_abi.h"

#include <vise.h>
#include <vise.hpp>
#include <vise_builtins.hpp>
#include <vise_natives.hpp>
#include <vise/game_ui.hpp>

#include <algorithm>
#include <atomic>
#include <bit>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdarg>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <deque>
#include <map>
#include <memory>
#include <mutex>
#include <random>
#include <set>
#include <string>
#include <string_view>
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
using Clock = std::chrono::steady_clock;

// VISE built-in native hashes (MIT, letilav0/VISE v0.9.7).
constexpr std::uint64_t kViseCreatePed = 0x5649534550454431ULL;      // "VISEPED1"
constexpr std::uint64_t kViseShowHint = 0x56495345484E5431ULL;       // "VISEHNT1"
constexpr std::uint64_t kViseIsMissionActive = 0x5649534553544F02ULL;// "VISESTO2"

// Status key: F7 until the core passes gta6.json's statusKey (F10 is reserved by some overlays).
std::atomic<std::uint32_t> g_statusKey{0x76};
// TASK_COMBAT_PED values validated in game (the ped attacks the player).
constexpr std::uint32_t kCombatArg2 = 0x00100000u;
constexpr std::int32_t kThreatAggressive = static_cast<std::int32_t>(0xC91D8B07u);
constexpr float kFollowRadius = 100.0f;
constexpr float kForgetRadius = 250.0f;
constexpr long long kForgetAfterMs = 180000;
constexpr long long kDeleteGiveUpMs = 60000;
constexpr float kPi = 3.14159265358979f;
constexpr std::uint32_t kDefaultScriptedCameraHash = 0x019286A9u;

#if defined(_WIN32)
constexpr const char* kNativeLibrary = "Vendetta.Native.dll";
#else
constexpr const char* kNativeLibrary = "Vendetta.Native.so";
#endif

// Module anchor for GetModuleHandleExW / dladdr.
char g_moduleAnchor = 0;

struct alignas(16) AlignedVec3 {
    float x = 0.0f;
    float y = 0.0f;
    float z = 0.0f;
    float pad = 0.0f;
};

struct alignas(16) AlignedHandle {
    std::uint64_t lo = 0;
    std::uint64_t hi = 0;
};

// Host state.
vise::Host g_host{};
vise_handle_t g_watchScript{};
vise_handle_t g_commandScript{};
vise_handle_t g_keyHandle{};
std::atomic<bool> g_stop{false};
std::atomic<bool> g_simulated{false};
vendetta::CrashRing g_crashRing;
std::atomic<long long> g_nowMs{0};

std::mutex g_startMutex;
std::condition_variable g_startCv;
bool g_startDecided = false;
bool g_startAllowed = false;

std::mutex g_jobMutex;
std::condition_variable g_jobDone;

void HostNotify(const char* text, std::int32_t ms);

// ---------------------------------------------------------------------------------------------------------------
// Logging. Core-thread logs are queued and flushed on the script fibers so host->log stays single-threaded.

std::mutex g_logMutex;
std::deque<std::string> g_pendingLogs;

void Log(const std::string& text) {
    if (!g_host) return;
    std::string line = "vendetta: " + text;
    g_host.log(VISE_LOG_INFO, line);
}

void LogF(const char* fmt, ...) {
    char buf[700];
    va_list args;
    va_start(args, fmt);
    std::vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    Log(buf);
}

void QueueLog(const std::string& text) {
    std::lock_guard lock(g_logMutex);
    g_pendingLogs.push_back("vendetta: " + text);
}

void QueueLogF(const char* fmt, ...) {
    char buf[700];
    va_list args;
    va_start(args, fmt);
    std::vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    QueueLog(buf);
}

void FlushLogs() {
    if (!g_host) return;
    std::deque<std::string> pending;
    {
        std::lock_guard lock(g_logMutex);
        pending.swap(g_pendingLogs);
    }
    for (const std::string& line : pending) g_host.log(VISE_LOG_INFO, line);
}

// ---------------------------------------------------------------------------------------------------------------
// Helpers

bool Valid(const vise::NativeHandle& r) { return r.lo != 0 || r.hi != 0; }
bool Same(const vise::NativeHandle& a, const vise::NativeHandle& b) { return a.lo == b.lo && a.hi == b.hi; }

float Distance(const vise::Vec3& a, const vise::Vec3& b) {
    const float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
    return std::sqrt(dx * dx + dy * dy + dz * dz);
}

long long ElapsedMs(Clock::time_point since) {
    return std::chrono::duration_cast<std::chrono::milliseconds>(Clock::now() - since).count();
}

std::uint32_t JoaatLower(const char* text) {
    if (!text) return 0;
    std::uint32_t hash = 0;
    for (const unsigned char* p = reinterpret_cast<const unsigned char*>(text); *p; ++p) {
        char ch = static_cast<char>(*p);
        if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch - 'A' + 'a');
        else if (ch == '\\') ch = '/';
        hash += static_cast<std::uint8_t>(ch);
        hash += (hash << 10);
        hash ^= (hash >> 6);
    }
    hash += (hash << 3);
    hash ^= (hash >> 11);
    hash += (hash << 15);
    return hash;
}

bool SafeReadBytes(std::uintptr_t addr, void* out, std::size_t size) {
    if (addr < 0x10000u || !out || size == 0) return false;
#if defined(_WIN32)
    std::size_t remaining = size;
    std::uintptr_t cur = addr;
    auto* dst = static_cast<std::uint8_t*>(out);
    while (remaining > 0) {
        MEMORY_BASIC_INFORMATION mi{};
        if (!VirtualQuery(reinterpret_cast<const void*>(cur), &mi, sizeof(mi)) || mi.State != MEM_COMMIT ||
            (mi.Protect & (PAGE_GUARD | PAGE_NOACCESS)) != 0 ||
            (mi.Protect & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READ |
                           PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) == 0)
            return false;
        const std::uintptr_t regionEnd = reinterpret_cast<std::uintptr_t>(mi.BaseAddress) + mi.RegionSize;
        if (cur >= regionEnd) return false;
        const std::size_t chunk = std::min<std::size_t>(remaining, regionEnd - cur);
        std::memcpy(dst, reinterpret_cast<const void*>(cur), chunk);
        cur += chunk;
        dst += chunk;
        remaining -= chunk;
    }
    return true;
#else
    (void)addr;
    (void)out;
    (void)size;
    return false;
#endif
}

bool SafeReadCString(std::uintptr_t addr, char* out, std::size_t cap) {
    if (addr < 0x10000u || !out || cap < 2) return false;
    std::size_t i = 0;
    for (; i + 1 < cap; ++i) {
        char ch = 0;
        if (!SafeReadBytes(addr + i, &ch, 1)) return false;
        out[i] = ch;
        if (ch == '\0') return true;
    }
    out[cap - 1] = '\0';
    return true;
}

// ---------------------------------------------------------------------------------------------------------------
// Minimal typed native invocation helpers on top of vise::NativeCall

inline bool PushArg(vise::NativeCall& call, bool v) { return call.push_bool(v); }
inline bool PushArg(vise::NativeCall& call, std::int32_t v) { return call.push_i32(v); }
inline bool PushArg(vise::NativeCall& call, std::uint32_t v) { return call.push_u32(v); }
inline bool PushArg(vise::NativeCall& call, std::uint64_t v) { return call.push_u64(v); }
inline bool PushArg(vise::NativeCall& call, float v) { return call.push_f32(v); }
inline bool PushArg(vise::NativeCall& call, vise::NativeHandle h) { return call.push_handle(h); }
inline bool PushArg(vise::NativeCall& call, vise::Vec3 v) { return call.push_vec3(v); }
template <class T>
inline bool PushArg(vise::NativeCall& call, T* p) {
    return call.push_u64(static_cast<std::uint64_t>(reinterpret_cast<std::uintptr_t>(p)));
}

template <class... Args>
bool InvokeRaw(std::uint64_t hash, vise::NativeCall& call, Args&&... args) {
    call.reset();
    if (!(PushArg(call, std::forward<Args>(args)) && ...)) return false;
    g_crashRing.Record(vendetta::CrashRing::kKindNative, hash, g_nowMs.load(), "");
    return g_host.invoke_native(hash, call) == VISE_OK;
}

template <class... Args>
void CallVoid(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    InvokeRaw(hash, call, std::forward<Args>(args)...);
}

template <class... Args>
bool CallBool(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 1u) return false;
    return call.return_bool();
}

template <class... Args>
std::int32_t CallI32(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 1u) return 0;
    return call.return_i32();
}

template <class... Args>
std::uint32_t CallU32(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 1u) return 0;
    return call.return_u32();
}

template <class... Args>
std::uint64_t CallU64(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 1u) return 0;
    return call.return_u64();
}

template <class... Args>
float CallF32(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 1u) return 0.0f;
    return call.return_f32();
}

template <class... Args>
vise::NativeHandle CallHandle(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 2u) return {};
    return call.return_handle();
}

template <class... Args>
vise::Vec3 CallVec3(std::uint64_t hash, Args&&... args) {
    vise::NativeCall call{};
    if (!InvokeRaw(hash, call, std::forward<Args>(args)...) || call.ctx.return_count < 2u) return {};
    return call.return_vec3();
}

vise::NativeHandle PlayerPed() { return CallHandle(N::PLAYER::PLAYER_PED_ID); }

// ---------------------------------------------------------------------------------------------------------------
// Optional availability check

struct Optional {
    bool year = true, month = true, safeCoord = true, sphereVisible = true, camRot = true, flee = true,
         wander = true, inWater = true, inAir = true, damagedBy = true, inCombat = true, armed = true,
         accuracy = true, maxHealth = true, setHealth = true, invincible = true, isPed = true,
         keep = true, camera = true, missionFlag = true,
         netEntity = true, netTutorial = true, netPlayerActive = true, playerId = true;
};
Optional g_has;

bool CheckNatives() {
    auto hasName = [](const char* full) {
        std::uint64_t h = 0;
        return g_host.resolve_native_name(full, &h) == VISE_OK && h != 0;
    };

    const char* required[] = {
        "PLAYER::PLAYER_PED_ID",
        "PLAYER::IS_PLAYER_PLAYING",
        "ENTITY::DOES_ENTITY_EXIST",
        "ENTITY::IS_ENTITY_DEAD",
        "ENTITY::GET_ENTITY_COORDS",
        "ENTITY::GET_ENTITY_HEADING",
        "ENTITY::GET_ENTITY_HEALTH",
        "ENTITY::GET_ENTITY_MAX_HEALTH",
        "ENTITY::GET_ENTITY_MODEL",
        "PED::GET_PED_NEARBY_PEDS",
        "PED::GET_PED_RELATIONSHIP_GROUP_HASH",
        "TASK::TASK_COMBAT_PED",
    };
    std::string missingReq;
    for (const char* name : required) {
        if (!hasName(name)) {
            missingReq += std::string(missingReq.empty() ? "" : ", ") + name;
        }
    }
    if (!missingReq.empty()) {
        Log("natives missing (required): " + missingReq + " - Vendetta stays idle");
        g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, g_nowMs.load(), "natives:missing_required");
        HostNotify("Vendetta : natives indispensables absentes (voir vise.log)", 8000);
        return false;
    }

    struct Item {
        const char* name;
        bool* flag;
    };
    const Item items[] = {
        {"CLOCK::GET_CLOCK_YEAR", &g_has.year},
        {"CLOCK::GET_CLOCK_MONTH", &g_has.month},
        {"PATH::GET_SAFE_COORD_FOR_PED", &g_has.safeCoord},
        {"CAMERA::IS_SPHERE_VISIBLE", &g_has.sphereVisible},
        {"CAMERA::GET_GAMEPLAY_CAM_ROT", &g_has.camRot},
        {"TASK::TASK_FLEE_PED", &g_has.flee},
        {"TASK::TASK_WANDER_STANDARD", &g_has.wander},
        {"ENTITY::IS_ENTITY_IN_WATER", &g_has.inWater},
        {"ENTITY::IS_ENTITY_IN_AIR", &g_has.inAir},
        {"ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY", &g_has.damagedBy},
        {"PED::IS_PED_IN_COMBAT", &g_has.inCombat},
        {"WEAPON::IS_PED_ARMED", &g_has.armed},
        {"PED::SET_PED_ACCURACY", &g_has.accuracy},
        {"ENTITY::SET_ENTITY_MAX_HEALTH", &g_has.maxHealth},
        {"ENTITY::SET_ENTITY_HEALTH", &g_has.setHealth},
        {"ENTITY::SET_ENTITY_INVINCIBLE", &g_has.invincible},
        {"ENTITY::IS_ENTITY_A_PED", &g_has.isPed},
        {"NETWORK::NETWORK_GET_ENTITY_IS_NETWORKED", &g_has.netEntity},
        {"NETWORK::NETWORK_IS_IN_TUTORIAL_SESSION", &g_has.netTutorial},
        {"NETWORK::NETWORK_IS_PLAYER_ACTIVE", &g_has.netPlayerActive},
        {"PLAYER::PLAYER_ID", &g_has.playerId},
    };
    std::string missing;
    for (const Item& item : items) {
        *item.flag = hasName(item.name);
        if (!*item.flag) missing += std::string(missing.empty() ? "" : ", ") + item.name;
    }
    const char* keepNatives[] = {
        "ENTITY::SET_ENTITY_AS_MISSION_ENTITY", "ENTITY::SET_ENTITY_COORDS_NO_OFFSET",
        "ENTITY::FREEZE_ENTITY_POSITION",       "ENTITY::SET_ENTITY_VISIBLE",
        "ENTITY::SET_ENTITY_ALPHA",             "PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS",
        "TASK::CLEAR_PED_TASKS_IMMEDIATELY",    "ENTITY::SET_ENTITY_INVINCIBLE",
        "ENTITY::SET_ENTITY_HEADING",           "ENTITY::SET_ENTITY_MAX_HEALTH",
        "ENTITY::SET_ENTITY_HEALTH",
    };
    g_has.keep = true;
    for (const char* name : keepNatives) {
        if (hasName(name)) continue;
        g_has.keep = false;
        missing += std::string(missing.empty() ? "" : ", ") + name + " (rivals' own peds)";
    }
    const char* cameraNatives[] = {
        "CAMERA::CREATE_CAMERA",   "CAMERA::SET_CAM_COORD",
        "CAMERA::SET_CAM_ROT",     "CAMERA::POINT_CAM_AT_COORD",
        "CAMERA::SET_CAM_ACTIVE",  "CAMERA::RENDER_SCRIPT_CAMS",
        "CAMERA::DESTROY_CAM",     "ENTITY::GET_ENTITY_FORWARD_VECTOR",
    };
    g_has.camera = true;
    for (const char* name : cameraNatives) {
        if (hasName(name)) continue;
        g_has.camera = false;
        missing += std::string(missing.empty() ? "" : ", ") + name + " (test camera)";
    }
    Log(missing.empty() ? "natives: all present" : "natives missing: " + missing);
    g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, g_nowMs.load(),
                       missing.empty() ? "natives:ok" : "natives:partial");
    return true;
}

bool IsOnlineSession(const char*& reason) {
    reason = nullptr;
    if (g_has.netEntity) {
        const vise::NativeHandle player = PlayerPed();
        if (Valid(player) && CallBool(N::NETWORK::NETWORK_GET_ENTITY_IS_NETWORKED, player)) {
            reason = "player entity is networked";
            return true;
        }
    }
    if (g_has.netTutorial && CallBool(N::NETWORK::NETWORK_IS_IN_TUTORIAL_SESSION)) {
        reason = "tutorial session active";
        return true;
    }
    if (g_has.netPlayerActive && g_has.playerId) {
        const std::int32_t localId = CallI32(N::PLAYER::PLAYER_ID);
        for (std::int32_t i = 0; i < 32; ++i) {
            if (i != localId && CallBool(N::NETWORK::NETWORK_IS_PLAYER_ACTIVE, i)) {
                reason = "remote network player active";
                return true;
            }
        }
    }
    return false;
}

// ---------------------------------------------------------------------------------------------------------------
// Tracked peds (accessed exclusively from the VISE script fibers, which run cooperatively on one thread).

using RefKey = std::pair<std::uint64_t, std::uint64_t>;

struct Followed {
    vise::NativeHandle ref{};
    bool mod = false;
    bool damaged = false;
    long long lastFlagMs = 0;
    bool kept = false;
    bool missionDone = false;
    bool hidePending = false;
    bool hidden = false;
    vise::Vec3 hideAt{};
    int baseMaxHealth = 0;
};

std::map<RefKey, std::int64_t> g_idOf;
std::map<std::int64_t, Followed> g_followed;
std::int64_t g_nextId = 1;

std::int64_t IdOf(const vise::NativeHandle& ref) {
    const RefKey key{ref.lo, ref.hi};
    auto it = g_idOf.find(key);
    if (it != g_idOf.end()) return it->second;
    const std::int64_t id = g_nextId++;
    g_idOf[key] = id;
    return id;
}

void Forget(std::int64_t id) {
    auto it = g_followed.find(id);
    if (it == g_followed.end()) return;
    g_idOf.erase(RefKey{it->second.ref.lo, it->second.ref.hi});
    g_followed.erase(it);
}

bool RefOf(std::int64_t id, vise::NativeHandle& ref) {
    auto it = g_followed.find(id);
    if (it == g_followed.end() || !Valid(it->second.ref) ||
        !CallBool(N::ENTITY::DOES_ENTITY_EXIST, it->second.ref))
        return false;
    ref = it->second.ref;
    return true;
}

std::atomic<bool> g_playerInvincible{false};
std::atomic<bool> g_coreStarted{false};
std::atomic<bool> g_coreRunning{false};
Clock::time_point g_ownCameraUntil{};

void SetPlayerInvincible(bool on) {
    const vise::NativeHandle player = PlayerPed();
    if (Valid(player)) CallVoid(N::ENTITY::SET_ENTITY_INVINCIBLE, player, on);
    g_playerInvincible = on;
    Log(on ? "test: player invincible" : "test: player takes damage again");
}

// ---------------------------------------------------------------------------------------------------------------
// Snapshot published for the core thread

std::mutex g_snapMutex;
vd_snapshot g_snap{};
std::vector<vd_ped> g_snapPeds;
bool g_haveSnap = false;
std::atomic<std::uint32_t> g_keys{0};

struct Reader {
    Clock::time_point last = Clock::now();
    long long realMs = 0;
    std::uint32_t sequence = 0;
    Clock::time_point nextSlow{};
    std::vector<std::uint32_t> scripts;
    std::vector<std::uint32_t> kits;
    bool kitsRead = false;
    long long now = 0;
};

void ReadScripts(Reader& r) {
    r.scripts.clear();
    CallVoid(N::SCRIPT::SCRIPT_THREAD_ITERATOR_RESET);
    for (int i = 0; i < 1024 && static_cast<int>(r.scripts.size()) < VD_MAX_SCRIPTS; ++i) {
        const std::int32_t id = CallI32(N::SCRIPT::SCRIPT_THREAD_ITERATOR_GET_NEXT_THREAD_ID);
        if (id == 0) break;
        const std::uint64_t namePtr = CallU64(N::SCRIPT::GET_NAME_OF_SCRIPT_WITH_THIS_ID, id);
        if (namePtr == 0) continue;
        char nameBuf[128]{};
        if (SafeReadCString(static_cast<std::uintptr_t>(namePtr), nameBuf, sizeof(nameBuf)) && nameBuf[0]) {
            r.scripts.push_back(JoaatLower(nameBuf));
        }
    }
}

void ReadKits(Reader& r, vise::NativeHandle player) {
    const auto count = vise::wardrobe::item_count(g_host, player);
    if (!count.has_value()) {
        r.kitsRead = false;
        return;
    }
    r.kits.clear();
    const std::uint32_t limit = std::min<std::uint32_t>(*count, VD_MAX_KITS);
    for (std::uint32_t i = 0; i < limit; ++i) {
        const auto item = vise::wardrobe::get_item(g_host, player, i);
        if (!item.has_value()) break;
        r.kits.push_back(*item);
    }
    r.kitsRead = true;
}

// Decodes the RAGE 9 scrArray* returned by PED::GET_PED_NEARBY_PEDS:
//   +0x08 u32 count, +0x10 u32 stride (16 bytes), +0x28 16-byte entity handles.
bool ReadNearbyPedArray(vise::NativeHandle anchor, std::vector<vise::NativeHandle>& out, std::size_t cap = 64u) {
    out.clear();
    alignas(16) std::uint64_t rawBuf[8]{};
    CallVoid(N::PED::GET_PED_NEARBY_PEDS, anchor, rawBuf, static_cast<std::int32_t>(-1));
    const std::uintptr_t arr = static_cast<std::uintptr_t>(rawBuf[0]);
    if (arr < 0x10000u) return false;
    std::uint32_t count = 0;
    std::uint32_t stride = 0;
    if (!SafeReadBytes(arr + 0x08u, &count, sizeof(count)) ||
        !SafeReadBytes(arr + 0x10u, &stride, sizeof(stride)))
        return false;
    if (count > 512u || (count > 0u && stride < 16u)) return false;
    for (std::uint32_t i = 0; i < count && out.size() < cap; ++i) {
        std::uint64_t pair[2]{};
        if (!SafeReadBytes(arr + 0x28u + static_cast<std::uintptr_t>(i) * stride, pair, sizeof(pair))) break;
        const vise::NativeHandle h{pair[0], pair[1]};
        if (Valid(h)) out.push_back(h);
    }
    return true;
}

vd_ped ReadPed(const Followed& f, std::int64_t id, vise::NativeHandle player) {
    vd_ped p{};
    p.id = id;
    const vise::Vec3 at = CallVec3(N::ENTITY::GET_ENTITY_COORDS, f.ref, false);
    p.x = at.x;
    p.y = at.y;
    p.z = at.z;
    const bool dead = CallBool(N::ENTITY::IS_ENTITY_DEAD, f.ref);
    const int maxHealth = std::max(1, CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, f.ref, false));
    p.health = dead ? 0.0f : std::clamp(static_cast<float>(CallI32(N::ENTITY::GET_ENTITY_HEALTH, f.ref)) / maxHealth, 0.0f, 1.0f);
    const std::uint64_t fullKey = CallU64(N::ENTITY::GET_ENTITY_MODEL, f.ref);
    p.model = static_cast<std::uint32_t>(fullKey);
    p.model_key = (fullKey >> 32) != 0 ? fullKey : 0u;
    p.group = CallU32(N::PED::GET_PED_RELATIONSHIP_GROUP_HASH, f.ref);
    std::uint32_t flags = 0;
    if (!dead) {
        flags |= VD_PED_ALIVE;
        if (CallBool(N::PED::IS_PED_FLEEING, f.ref)) flags |= VD_PED_FLEEING;
        if (g_has.inCombat && CallBool(N::PED::IS_PED_IN_COMBAT, f.ref, player)) flags |= VD_PED_IN_COMBAT;
        if (g_has.armed && CallBool(N::WEAPON::IS_PED_ARMED, f.ref, static_cast<std::int32_t>(6))) flags |= VD_PED_ARMED;
    } else {
        p.death_cause = CallU32(N::PED::GET_PED_CAUSE_OF_DEATH, f.ref);
        const vise::NativeHandle killer = CallHandle(N::PED::GET_PED_SOURCE_OF_DEATH, f.ref);
        p.killer = Same(killer, player) ? VD_KILLER_PLAYER : Valid(killer) ? IdOf(killer) : 0;
    }
    if (f.damaged) flags |= VD_PED_DAMAGED;
    if (CallBool(N::ENTITY::IS_ENTITY_ON_SCREEN, f.ref)) flags |= VD_PED_ON_SCREEN;
    if (f.mod) flags |= VD_PED_MOD;
    else if (CallBool(N::ENTITY::IS_ENTITY_A_MISSION_ENTITY, f.ref)) flags |= VD_PED_MISSION;
    p.flags = flags;
    return p;
}

void ScanPeds(Reader& r, vise::NativeHandle player, const vise::Vec3& me) {
    std::vector<vise::NativeHandle> nearby;
    ReadNearbyPedArray(player, nearby, 64u);
    for (const vise::NativeHandle& ped : nearby) {
        if (!Valid(ped) || Same(ped, player) || CallBool(N::PED::IS_PED_A_PLAYER, ped)) continue;
        if (Distance(CallVec3(N::ENTITY::GET_ENTITY_COORDS, ped, false), me) > kFollowRadius) continue;
        const bool dead = CallBool(N::ENTITY::IS_ENTITY_DEAD, ped);
        bool flagged = false, damaged = false;
        if (!dead) {
            flagged = g_has.inCombat && CallBool(N::PED::IS_PED_IN_COMBAT, ped, player);
            damaged = g_has.damagedBy && CallBool(N::ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped, player, true, false);
        } else {
            const auto it = g_idOf.find(RefKey{ped.lo, ped.hi});
            if (it == g_idOf.end() || !g_followed.count(it->second)) {
                flagged = Same(CallHandle(N::PED::GET_PED_SOURCE_OF_DEATH, ped), player);
            }
        }
        if (!flagged && !damaged) continue;
        const std::int64_t id = IdOf(ped);
        Followed& f = g_followed[id];
        f.ref = ped;
        f.damaged |= damaged;
        f.lastFlagMs = r.now;
    }

    // Refresh already-followed peds (e.g. fighters that moved past GET_PED_NEARBY_PEDS' ~55 m reach).
    for (auto it = g_followed.begin(); it != g_followed.end();) {
        Followed& f = it->second;
        const bool exists = Valid(f.ref) && CallBool(N::ENTITY::DOES_ENTITY_EXIST, f.ref);
        bool forget = !exists;
        if (exists && !f.mod) {
            const float d = Distance(CallVec3(N::ENTITY::GET_ENTITY_COORDS, f.ref, false), me);
            if (!CallBool(N::ENTITY::IS_ENTITY_DEAD, f.ref)) {
                const bool combat = g_has.inCombat && CallBool(N::PED::IS_PED_IN_COMBAT, f.ref, player);
                const bool dmg = g_has.damagedBy && CallBool(N::ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, f.ref, player, true, false);
                f.damaged |= dmg;
                if (combat || dmg) f.lastFlagMs = r.now;
            }
            forget = d > kForgetRadius || r.now - f.lastFlagMs > kForgetAfterMs;
        }
        if (forget) {
            g_idOf.erase(RefKey{f.ref.lo, f.ref.hi});
            it = g_followed.erase(it);
        } else {
            ++it;
        }
    }
}

void ReadWorld(Reader& r) {
    const auto now = Clock::now();
    r.realMs += std::min<long long>(1000, std::chrono::duration_cast<std::chrono::milliseconds>(now - r.last).count());
    r.last = now;
    r.now = r.realMs;
    g_nowMs = r.realMs;

    const vise::NativeHandle player = PlayerPed();
    if (!Valid(player)) return;
    const vise::Vec3 me = CallVec3(N::ENTITY::GET_ENTITY_COORDS, player, true);

    vd_snapshot s{};
    s.size = sizeof(vd_snapshot);
    s.sequence = ++r.sequence;
    s.real_ms = r.realMs;
    s.day = CallI32(N::CLOCK::GET_CLOCK_DAY_OF_MONTH);
    s.hour = CallI32(N::CLOCK::GET_CLOCK_HOURS);
    s.minute = CallI32(N::CLOCK::GET_CLOCK_MINUTES);
    if (g_has.year && g_has.month) {
        s.year = CallI32(N::CLOCK::GET_CLOCK_YEAR);
        s.month = CallI32(N::CLOCK::GET_CLOCK_MONTH);
    }
    s.wanted = CallI32(N::PLAYER::GET_PLAYER_WANTED_LEVEL, player);
    s.x = me.x;
    s.y = me.y;
    s.z = me.z;
    s.heading = CallF32(N::ENTITY::GET_ENTITY_HEADING, player) * 180.0f / kPi;
    const int maxHealth = std::max(1, CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, player, false));
    s.health = std::clamp(static_cast<float>(CallI32(N::ENTITY::GET_ENTITY_HEALTH, player)) / maxHealth, 0.0f, 1.0f);
    s.player_model = CallU32(N::ENTITY::GET_ENTITY_MODEL, player);

    std::uint32_t flags = 0;
    const bool dead = CallBool(N::ENTITY::IS_ENTITY_DEAD, player) || CallBool(N::PLAYER::IS_PLAYER_DEAD, static_cast<std::int32_t>(0));
    if (dead) {
        flags |= VD_PLAYER_DEAD;
        s.death_cause = CallU32(N::PED::GET_PED_CAUSE_OF_DEATH, player);
        const vise::NativeHandle killer = CallHandle(N::PED::GET_PED_SOURCE_OF_DEATH, player);
        if (Valid(killer) && !Same(killer, player) && (!g_has.isPed || CallBool(N::ENTITY::IS_ENTITY_A_PED, killer))) {
            s.killer = IdOf(killer);
            if (!g_followed.count(s.killer)) {
                Followed& f = g_followed[s.killer];
                f.ref = killer;
                f.lastFlagMs = r.now;
            }
        }
    }
    if (CallBool(N::PLAYER::IS_PLAYER_BEING_ARRESTED, player, false)) flags |= VD_PLAYER_ARRESTED;
    if (CallBool(N::PED::IS_PED_IN_ANY_VEHICLE, player, false, false, false)) {
        flags |= VD_PLAYER_IN_VEHICLE;
        if (g_has.inWater && CallBool(N::ENTITY::IS_ENTITY_IN_WATER, player)) flags |= VD_PLAYER_IN_WATER;
        if (g_has.inAir && CallBool(N::ENTITY::IS_ENTITY_IN_AIR, player)) flags |= VD_PLAYER_IN_AIR;
    }
    if (CallI32(N::INTERIOR::GET_INTERIOR_FROM_ENTITY, player) != 0) flags |= VD_PLAYER_INTERIOR;
    if (CallBool(N::STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS)) flags |= VD_PLAYER_SWITCHING;
    const bool missionActive = g_has.missionFlag && CallBool(kViseIsMissionActive);
    if ((!CallBool(N::CAMERA::IS_GAMEPLAY_CAM_RENDERING) && Clock::now() >= g_ownCameraUntil) || missionActive) {
        flags |= VD_CAMERA_SCRIPTED;
    }
    if (CallBool(N::CAMERA::IS_SCREEN_FADED_OUT)) flags |= VD_SCREEN_FADED;
    if (CallBool(N::DLC::GET_IS_LOADING_SCREEN_ACTIVE)) flags |= VD_LOADING;
    if (CallBool(N::AUDIO::_IS_ANY_SPEECH_OR_CONVERSATION_PLAYING) ||
        CallBool(N::AUDIO::_IS_PED_IN_ANY_CONVERSATION, player, false))
        flags |= VD_CONVERSATION;
    if (CallBool(N::PED::IS_PED_RUNNING_MOBILE_PHONE_TASK, player, false)) flags |= VD_PHONE;
    if (CallBool(N::PLAYER::IS_PLAYER_PLAYING, static_cast<std::int32_t>(0))) flags |= VD_PLAYER_PLAYING;
    if (s.year > 0) flags |= VD_CLOCK_HAS_DATE;

    if (now >= r.nextSlow) {
        r.nextSlow = now + std::chrono::seconds(1);
        ReadScripts(r);
        ReadKits(r, player);
    }
    if (r.kitsRead) flags |= VD_KITS_READ;
    s.flags = flags;
    s.script_count = static_cast<std::int32_t>(r.scripts.size());
    std::copy(r.scripts.begin(), r.scripts.end(), s.scripts);
    s.kit_count = static_cast<std::int32_t>(r.kits.size());
    std::copy(r.kits.begin(), r.kits.end(), s.kits);

    ScanPeds(r, player, me);
    std::vector<vd_ped> peds;
    peds.reserve(g_followed.size());
    for (const auto& [id, f] : g_followed) peds.push_back(ReadPed(f, id, player));
    std::sort(peds.begin(), peds.end(), [&](const vd_ped& a, const vd_ped& b) {
        const bool am = (a.flags & VD_PED_MOD) != 0, bm = (b.flags & VD_PED_MOD) != 0;
        if (am != bm) return am;
        const float da = (a.x - me.x) * (a.x - me.x) + (a.y - me.y) * (a.y - me.y);
        const float db = (b.x - me.x) * (b.x - me.x) + (b.y - me.y) * (b.y - me.y);
        return da < db;
    });
    if (peds.size() > VD_MAX_PEDS) peds.resize(VD_MAX_PEDS);
    s.ped_count = static_cast<std::int32_t>(peds.size());

    std::lock_guard lock(g_snapMutex);
    g_snap = s;
    g_snapPeds = std::move(peds);
    g_haveSnap = true;
}

// ---------------------------------------------------------------------------------------------------------------
// Messages (GameUI tip notice -> VISE::_SHOW_HINT fallback) and subtitles (VISE::_SHOW_SUBTITLE)

struct Message {
    std::string text;
    std::int32_t ms;
};
std::mutex g_msgMutex;
std::deque<Message> g_messages;
Clock::time_point g_msgUntil{};

bool TryShowGameUiNotice(const char* text, std::int32_t ms) {
#if defined(_WIN32)
    static bool tried = false;
    static vise_gameui_api_v1 ui{};
    static bool ready = false;
    if (!tried) {
        tried = true;
        using GetGameUiFn = int(VISE_CALL*)(void*, std::uint32_t);
        HMODULE coreMod = GetModuleHandleW(L"vise_core.dll");
        auto get = coreMod ? reinterpret_cast<GetGameUiFn>(GetProcAddress(coreMod, "vise_core_get_gameui_api"))
                           : nullptr;
        if (get && get(&ui, sizeof(ui)) && ui.available && ui.version == VISE_GAMEUI_API_VERSION &&
            ui.size >= offsetof(vise_gameui_api_v1, notice_show) + sizeof(ui.notice_show) &&
            ui.notice_show != nullptr) {
            ready = true;
            Log("gameui: notice_show available (tip notices enabled)");
        }
    }
    if (!ready) return false;
    std::uint32_t id = 0;
    const float seconds = std::clamp(static_cast<float>(ms) / 1000.0f, 1.0f, 30.0f);
    return ui.notice_show(ui.ctx, VISE_GAMEUI_NOTICE_TIP, "Vendetta", text, 0, seconds, nullptr, 0, &id) == VISE_OK;
#else
    (void)text;
    (void)ms;
    return false;
#endif
}

bool TryShowHint(const char* text, std::int32_t ms) {
    const float seconds = std::clamp(static_cast<float>(ms) / 1000.0f, 0.5f, 60.0f);
    static constexpr char kTitle[] = "Vendetta";
    vise::NativeCall call{};
    if (!call.push_u64(static_cast<std::uint64_t>(reinterpret_cast<std::uintptr_t>(kTitle))) ||
        !call.push_u64(static_cast<std::uint64_t>(reinterpret_cast<std::uintptr_t>(text))) ||
        !call.push_f32(seconds) || !call.push_u32(0u) || !call.push_u32(0u) || !call.push_u32(0u) ||
        !call.push_u32(0u)) {
        return false;
    }
    return g_host.invoke_native(kViseShowHint, call) == VISE_OK && call.ctx.return_count >= 1u &&
           call.return_u32() != 0u;
}

void ShowMessages() {
    if (Clock::now() < g_msgUntil) return;
    Message m;
    {
        std::lock_guard lock(g_msgMutex);
        if (g_messages.empty()) return;
        m = std::move(g_messages.front());
        g_messages.pop_front();
    }
    std::string body = m.text;
    for (std::size_t at = body.find(" | "); at != std::string::npos; at = body.find(" | ", at)) {
        body.replace(at, 3, "\n");
    }
    if (body.size() > 250u) body.resize(250u);
    const std::int32_t ms = m.ms > 0 ? m.ms : 5000;
    if (!TryShowGameUiNotice(body.c_str(), ms)) {
        TryShowHint(body.c_str(), ms);
    }
    g_msgUntil = Clock::now() + std::chrono::milliseconds(ms + 500);
}

void HostNotify(const char* text, std::int32_t ms);

struct Subtitle {
    std::uint64_t seq;
    std::string text;
    std::int32_t ms;
};
std::mutex g_subMutex;
std::deque<Subtitle> g_subtitles;
std::uint64_t g_subSeq = 0;
Clock::time_point g_subUntil{};

void ShowSubtitles() {
    if (Clock::now() < g_subUntil) return;
    Subtitle s;
    {
        std::lock_guard lock(g_subMutex);
        if (g_subtitles.empty()) return;
        s = g_subtitles.front();
        g_subtitles.pop_front();
    }
    const std::int32_t ms = std::clamp<std::int32_t>(s.ms, 1000, 15000);
    const auto handle = vise::subtitle::show(g_host, s.text.c_str(), ms);
    if (handle.has_value() && *handle != 0u) {
        g_subUntil = Clock::now() + std::chrono::milliseconds(ms + 300);
        Log("subtitle shown: " + s.text);
    } else {
        Log("subtitle not available: as a message");
        HostNotify(s.text.c_str(), ms);
    }
}

void WatchFiber(void*) {
    bool ok = CheckNatives();
    if (ok) {
        const char* onlineWhy = nullptr;
        if (IsOnlineSession(onlineWhy)) {
            LogF("online session detected (%s): Vendetta refuses to start outside single-player", onlineWhy);
            g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, g_nowMs.load(), "online:blocked");
            HostNotify("Vendetta : mode solo uniquement (session en ligne détectée)", 8000);
            ok = false;
        }
    }
    {
        std::lock_guard lock(g_startMutex);
        g_startAllowed = ok;
        g_startDecided = true;
        if (!ok) g_stop = true;
    }
    g_startCv.notify_all();
    if (!ok) {
        FlushLogs();
        return;
    }

    Reader r;
    int ticks = 0;
    for (;;) {
        if (g_host.script_wait(250.0) != VISE_OK || g_stop.load()) return;
        FlushLogs();
        if ((++ticks % 8) == 0) {
            const char* onlineWhy = nullptr;
            if (IsOnlineSession(onlineWhy)) {
                LogF("online session detected (%s): stopping Vendetta (single-player only)", onlineWhy);
                g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, g_nowMs.load(), "online:stopped");
                {
                    std::lock_guard lock(g_jobMutex);
                    g_stop = true;
                }
                g_jobDone.notify_all();
                FlushLogs();
                return;
            }
        }
        if (g_playerInvincible.load() && !g_coreRunning.load()) SetPlayerInvincible(false);
        ReadWorld(r);
        ShowSubtitles();
        ShowMessages();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Core commands (executed on CommandFiber)

struct Job {
    vd_command cmd{};
    vd_result result{};
    int status = VD_E_TIMEOUT;
    bool done = false;
    bool abandoned = false;
};

std::deque<std::shared_ptr<Job>> g_jobs;

struct PendingDelete {
    std::int64_t id;
    Clock::time_point since;
};
std::vector<PendingDelete> g_deletes;
std::mt19937 g_rng{0x5EEDu};

float Uniform(float a, float b) { return std::uniform_real_distribution<float>(a, b)(g_rng); }

int FindSpawn(const vd_command& c, vd_result& out) {
    const vise::NativeHandle player = PlayerPed();
    const vise::Vec3 me = CallVec3(N::ENTITY::GET_ENTITY_COORDS, player, true);
    const float minD = std::max(1.0f, c.a), maxD = std::max(minD, c.b);
    const float camYaw = (g_has.camRot ? CallVec3(N::CAMERA::GET_GAMEPLAY_CAM_ROT, static_cast<std::int32_t>(2)).z
                                       : CallF32(N::ENTITY::GET_ENTITY_HEADING, player)) *
                         180.0f / kPi;
    const float behind = camYaw + 180.0f;
    vise::Vec3 last{};
    const char* how = "no known ground";
    int noGround = 0, tooClose = 0, seen = 0;
    constexpr int kTries = 18;
    for (int attempt = 0; attempt < kTries; ++attempt) {
        const float spread = attempt < 6 ? 75.0f : attempt < 12 ? 135.0f : 180.0f;
        const float angle = (behind + Uniform(-spread, spread)) * kPi / 180.0f;
        const float d = Uniform(minD, maxD);
        vise::Vec3 p{me.x - std::sin(angle) * d, me.y + std::cos(angle) * d, me.z};
        last = p;
        if (g_has.safeCoord) {
            AlignedVec3 safe{};
            if (!CallBool(N::PATH::GET_SAFE_COORD_FOR_PED, p, true, &safe, static_cast<std::int32_t>(0))) {
                ++noGround;
                continue;
            }
            const vise::Vec3 sp{safe.x, safe.y, safe.z};
            if (Distance(sp, me) < minD * 0.9f) {
                ++tooClose;
                continue;
            }
            p = sp;
            how = "GET_SAFE_COORD_FOR_PED";
        }
        if (g_has.sphereVisible && CallBool(N::CAMERA::IS_SPHERE_VISIBLE, p, 1.5f)) {
            ++seen;
            continue;
        }
        out.x = p.x;
        out.y = p.y;
        out.z = p.z;
        LogF("spawn point %.0f m away (%s, attempt %d, %s; camera yaw %.0f, failed before: %d no ground, %d too "
             "close, %d in sight)",
             Distance(p, me), how, attempt + 1,
             attempt < 6 ? "behind the camera" : attempt < 12 ? "wide behind" : "all around", camYaw, noGround,
             tooClose, seen);
        return VD_OK;
    }
    if (!g_has.safeCoord) {
        out.x = last.x;
        out.y = last.y;
        out.z = last.z;
        Log("spawn point: at the player's height, for lack of better");
        return VD_OK;
    }
    LogF("spawn point: none in %d attempts (%d no ground, %d too close, %d in sight; camera yaw %.0f, %.0f to %.0f m)",
         kTries, noGround, tooClose, seen, camYaw, minD, maxD);
    return VD_E_FAILED;
}

bool ModelMatches(std::uint64_t readKey, std::uint64_t requested) {
    if (readKey == 0 || requested == 0) return false;
    if ((requested >> 32) != 0 && (readKey >> 32) != 0) return readKey == requested;
    return static_cast<std::uint32_t>(readKey) == static_cast<std::uint32_t>(requested);
}

vise::NativeHandle FindClosestPedNear(const vise::Vec3& at, float radius) {
    AlignedHandle outPed{};
    const bool ok = CallBool(N::PED::GET_CLOSEST_PED, at, radius, true, true, &outPed, false, true, true, false);
    if (!ok) return {};
    return vise::NativeHandle{outPed.lo, outPed.hi};
}

// VISE::_CREATE_PED queues an asynchronous spawn and returns 1 (no handle). Snapshot nearby ped handles first,
// submit the request, then poll on the script fiber for the newly arrived ped matching the requested model.
int Spawn(const vd_command& c, vd_result& out, bool mod) {
    const vise::Vec3 at{c.x, c.y, c.z};
    const vise::NativeHandle player = PlayerPed();
    std::set<RefKey> before;
    for (const auto& [key, _] : g_idOf) before.insert(key);
    {
        const vise::NativeHandle closest = FindClosestPedNear(at, 12.0f);
        if (Valid(closest)) before.insert(RefKey{closest.lo, closest.hi});
    }
    if (Valid(player)) {
        std::vector<vise::NativeHandle> nearPlayer;
        if (ReadNearbyPedArray(player, nearPlayer, 64u)) {
            for (const auto& h : nearPlayer) before.insert(RefKey{h.lo, h.hi});
        }
    }

    const auto start = Clock::now();
    vise::NativeCall call{};
    if (!call.push_u64(c.model) || !call.push_vec3(at) || !call.push_f32(c.heading * kPi / 180.0f)) {
        return VD_E_FAILED;
    }
    if (g_host.invoke_native(kViseCreatePed, call) != VISE_OK || call.ctx.return_count < 1u ||
        call.return_i32() == 0) {
        LogF("spawn refused by VISE::_CREATE_PED (%lld ms)", ElapsedMs(start));
        return VD_E_FAILED;
    }

    vise::NativeHandle made{};
    for (int poll = 0; poll < 60 && !g_stop.load(); ++poll) {
        if (g_host.script_wait(100.0) != VISE_OK) return VD_E_STOPPING;
        const vise::NativeHandle candidate = FindClosestPedNear(at, 12.0f);
        if (Valid(candidate) && !Same(candidate, player) && !before.count(RefKey{candidate.lo, candidate.hi}) &&
            CallBool(N::ENTITY::DOES_ENTITY_EXIST, candidate) &&
            ModelMatches(CallU64(N::ENTITY::GET_ENTITY_MODEL, candidate), c.model)) {
            made = candidate;
            break;
        }
        if (Valid(player) && Distance(CallVec3(N::ENTITY::GET_ENTITY_COORDS, player, true), at) < 60.0f) {
            std::vector<vise::NativeHandle> nearPlayer;
            if (ReadNearbyPedArray(player, nearPlayer, 64u)) {
                for (const auto& h : nearPlayer) {
                    if (!Valid(h) || Same(h, player) || before.count(RefKey{h.lo, h.hi})) continue;
                    if (Distance(CallVec3(N::ENTITY::GET_ENTITY_COORDS, h, false), at) <= 15.0f &&
                        ModelMatches(CallU64(N::ENTITY::GET_ENTITY_MODEL, h), c.model)) {
                        made = h;
                        break;
                    }
                }
                if (Valid(made)) break;
            }
        }
    }
    if (!Valid(made)) {
        LogF("spawn timed out waiting for ped handle (%lld ms)", ElapsedMs(start));
        return VD_E_FAILED;
    }

    // GTA 6 async-created peds arrive hidden with alpha 0.
    CallVoid(N::ENTITY::SET_ENTITY_VISIBLE, made, true);
    CallVoid(N::ENTITY::SET_ENTITY_ALPHA, made, static_cast<std::int32_t>(255), false);
    if (mod) CallVoid(N::ENTITY::SET_ENTITY_AS_MISSION_ENTITY, made, true, true);

    const std::int64_t id = IdOf(made);
    Followed& f = g_followed[id];
    f.ref = made;
    f.mod = mod;
    f.missionDone = mod;
    f.lastFlagMs = g_nowMs.load();
    if (c.i0 > 0 && g_has.maxHealth && g_has.setHealth) {
        const int health = std::max(1, CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, made, false) * c.i0 / 100);
        CallVoid(N::ENTITY::SET_ENTITY_MAX_HEALTH, made, health);
        CallVoid(N::ENTITY::SET_ENTITY_HEALTH, made, health, vise::NativeHandle{}, false, false);
    }
    if (c.i1 >= 0 && g_has.accuracy) CallVoid(N::PED::SET_PED_ACCURACY, made, c.i1);
    out.ped = id;
    LogF("ped %lld created in %lld ms", static_cast<long long>(id), ElapsedMs(start));
    return VD_OK;
}

void HideNow(std::int64_t id, Followed& f) {
    const vise::Vec3 from = CallVec3(N::ENTITY::GET_ENTITY_COORDS, f.ref, true);
    CallVoid(N::TASK::CLEAR_PED_TASKS_IMMEDIATELY, f.ref, false, false);
    CallVoid(N::PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, f.ref, true);
    CallVoid(N::ENTITY::SET_ENTITY_INVINCIBLE, f.ref, true);
    CallVoid(N::ENTITY::SET_ENTITY_COORDS_NO_OFFSET, f.ref, f.hideAt, false, false, false, 0.0f);
    CallVoid(N::ENTITY::FREEZE_ENTITY_POSITION, f.ref, true);
    CallVoid(N::ENTITY::SET_ENTITY_VISIBLE, f.ref, false);
    f.hidePending = false;
    f.hidden = true;
    const vise::Vec3 now = CallVec3(N::ENTITY::GET_ENTITY_COORDS, f.ref, true);
    LogF("ped %lld hidden %.0f m from where it stood (%.1f m from the hiding place)", static_cast<long long>(id),
         Distance(from, f.hideAt), Distance(now, f.hideAt));
}

int Keep(const vd_command& c) {
    if (!g_has.keep) return VD_E_UNSUPPORTED;
    vise::NativeHandle ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    if (CallBool(N::ENTITY::IS_ENTITY_DEAD, ped)) return VD_E_FAILED;
    Followed& f = g_followed[c.ped];
    f.mod = true;
    f.kept = true;
    if (f.baseMaxHealth <= 0) f.baseMaxHealth = CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, ped, false);
    if (!f.missionDone) {
        CallVoid(N::ENTITY::SET_ENTITY_AS_MISSION_ENTITY, ped, true, true);
        f.missionDone = true;
    }
    LogF("ped %lld kept for its rival (mission entity set)", static_cast<long long>(c.ped));
    return VD_OK;
}

int Hide(const vd_command& c) {
    vise::NativeHandle ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    Followed& f = g_followed[c.ped];
    if (!f.kept) return VD_E_FAILED;
    if (CallBool(N::ENTITY::IS_ENTITY_DEAD, ped)) {
        f.hidePending = false;
        f.kept = false;
        return VD_E_FAILED;
    }
    f.hideAt = vise::Vec3{c.x, c.y, c.z};
    f.hidePending = true;
    if (f.missionDone) HideNow(c.ped, f);
    return VD_OK;
}

int Bring(const vd_command& c) {
    vise::NativeHandle ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    Followed& f = g_followed[c.ped];
    if (!f.kept || CallBool(N::ENTITY::IS_ENTITY_DEAD, ped)) return VD_E_FAILED;
    const bool wasHidden = f.hidden;
    f.hidePending = false;
    f.hidden = false;
    CallVoid(N::TASK::CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
    CallVoid(N::ENTITY::FREEZE_ENTITY_POSITION, ped, false);
    CallVoid(N::ENTITY::SET_ENTITY_COORDS_NO_OFFSET, ped, vise::Vec3{c.x, c.y, c.z}, false, false, false, 0.0f);
    CallVoid(N::ENTITY::SET_ENTITY_HEADING, ped, c.heading * kPi / 180.0f);
    CallVoid(N::ENTITY::SET_ENTITY_VISIBLE, ped, true);
    CallVoid(N::ENTITY::SET_ENTITY_ALPHA, ped, static_cast<std::int32_t>(255), false);
    CallVoid(N::ENTITY::SET_ENTITY_INVINCIBLE, ped, false);
    CallVoid(N::PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, ped, false);
    const int base = f.baseMaxHealth > 0 ? f.baseMaxHealth : CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, ped, false);
    const int health = std::max(1, c.i0 > 0 ? base * c.i0 / 100 : base);
    CallVoid(N::ENTITY::SET_ENTITY_MAX_HEALTH, ped, health);
    CallVoid(N::ENTITY::SET_ENTITY_HEALTH, ped, health, vise::NativeHandle{}, false, false);
    if (c.i1 >= 0 && g_has.accuracy) CallVoid(N::PED::SET_PED_ACCURACY, ped, c.i1);
    f.lastFlagMs = g_nowMs.load();
    const vise::Vec3 now = CallVec3(N::ENTITY::GET_ENTITY_COORDS, ped, true);
    LogF("ped %lld brought back%s (%.1f m from its mark, health %d)", static_cast<long long>(c.ped),
         wasHidden ? " from hiding" : " before it was hidden", Distance(now, vise::Vec3{c.x, c.y, c.z}), health);
    return VD_OK;
}

struct Film {
    std::int64_t ped = 0;
    std::int32_t ms = 0;
    bool pending = false;
    bool on = false;
    std::int32_t cam = 0;
    std::int32_t toDestroy = 0;
    Clock::time_point until{};
};
Film g_film;

int AskFilm(const vd_command& c) {
    if (!g_has.camera) return VD_E_UNSUPPORTED;
    vise::NativeHandle ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    if (g_film.on || g_film.pending) return VD_E_FAILED;
    g_film.ped = c.ped;
    g_film.ms = std::clamp(c.i0, 1000, 30000);
    g_film.pending = true;
    CallVoid(N::TASK::CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
    CallVoid(N::ENTITY::FREEZE_ENTITY_POSITION, ped, true);
    return VD_OK;
}

void EndFilm(const char* why) {
    if (g_film.on) {
        CallVoid(N::CAMERA::RENDER_SCRIPT_CAMS, false, false, static_cast<std::int32_t>(0), true, false,
                 static_cast<std::int32_t>(0));
        g_film.toDestroy = g_film.cam;
        g_ownCameraUntil = Clock::now() + std::chrono::seconds(1);
    }
    vise::NativeHandle ped{};
    auto it = g_followed.find(g_film.ped);
    if (it != g_followed.end() && RefOf(g_film.ped, ped) && !(it->second.hidden || it->second.hidePending)) {
        CallVoid(N::ENTITY::FREEZE_ENTITY_POSITION, ped, false);
    }
    LogF("test: camera off (%s)", why);
    g_film.pending = false;
    g_film.on = false;
    g_film.cam = 0;
}

void RunFilm() {
    if (g_film.toDestroy != 0) {
        CallVoid(N::CAMERA::DESTROY_CAM, g_film.toDestroy, false);
        g_film.toDestroy = 0;
    }
    if (g_film.on && Clock::now() >= g_film.until) {
        EndFilm("time up");
        return;
    }
    if (!g_film.pending) return;
    vise::NativeHandle ped{};
    if (!RefOf(g_film.ped, ped)) {
        EndFilm("the ped is gone");
        return;
    }
    const std::int32_t cam = CallI32(N::CAMERA::CREATE_CAMERA, kDefaultScriptedCameraHash, true);
    if (cam == 0) {
        EndFilm("CREATE_CAMERA gave no camera");
        return;
    }
    const vise::Vec3 a = CallVec3(N::ENTITY::GET_ENTITY_COORDS, ped, true);
    const vise::Vec3 fwd = CallVec3(N::ENTITY::GET_ENTITY_FORWARD_VECTOR, ped);
    const float len = std::sqrt(fwd.x * fwd.x + fwd.y * fwd.y);
    const float fx = len > 0.1f ? fwd.x / len : 0.0f, fy = len > 0.1f ? fwd.y / len : 1.0f;
    const vise::Vec3 face{a.x, a.y, a.z + 0.65f};
    const vise::Vec3 at{a.x + fx * 1.5f, a.y + fy * 1.5f, a.z + 0.7f};
    const float dx = face.x - at.x, dy = face.y - at.y, dz = face.z - at.z;
    const float yaw = std::atan2(-dx, dy), pitch = std::atan2(dz, std::sqrt(dx * dx + dy * dy));
    CallVoid(N::CAMERA::SET_CAM_FOV, cam, 40.0f);
    CallVoid(N::CAMERA::SET_CAM_COORD, cam, at, false);
    CallVoid(N::CAMERA::SET_CAM_ROT, cam, vise::Vec3{pitch, 0.0f, yaw}, static_cast<std::int32_t>(2), false);
    CallVoid(N::CAMERA::POINT_CAM_AT_COORD, cam, face);
    CallVoid(N::CAMERA::SET_CAM_ACTIVE, cam, true);
    CallVoid(N::CAMERA::RENDER_SCRIPT_CAMS, true, false, static_cast<std::int32_t>(0), true, false,
             static_cast<std::int32_t>(0));
    g_film.cam = cam;
    g_film.pending = false;
    g_film.on = true;
    g_film.until = Clock::now() + std::chrono::milliseconds(g_film.ms);
    g_ownCameraUntil = g_film.until + std::chrono::seconds(1);
    LogF("test: camera %d on ped %lld's face for %d s", cam, static_cast<long long>(g_film.ped), g_film.ms / 1000);
}

int Order(const vd_command& c) {
    vise::NativeHandle ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    const vise::NativeHandle player = PlayerPed();
    switch (c.kind) {
        case VD_CMD_ATTACK:
            CallVoid(N::TASK::TASK_COMBAT_PED, ped, player, kCombatArg2, static_cast<std::int32_t>(0),
                     static_cast<std::int32_t>(0), kThreatAggressive);
            return VD_OK;
        case VD_CMD_FLEE:
            if (!g_has.flee) return VD_E_UNSUPPORTED;
            CallVoid(N::TASK::TASK_FLEE_PED, ped, player, static_cast<std::int32_t>(0), static_cast<std::int32_t>(0));
            return VD_OK;
        case VD_CMD_RELEASE:
            if (g_has.wander) CallVoid(N::TASK::TASK_WANDER_STANDARD, ped, 0.0f, static_cast<std::int32_t>(0));
            else CallVoid(N::TASK::CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
            return VD_OK;
        default:
            return VD_E_UNSUPPORTED;
    }
}

const char* CommandName(std::int32_t kind) {
    switch (kind) {
        case VD_CMD_FIND_SPAWN: return "find_spawn";
        case VD_CMD_IS_SAFE: return "is_safe";
        case VD_CMD_SPAWN: return "spawn";
        case VD_CMD_SPAWN_AMBIENT: return "spawn_ambient";
        case VD_CMD_SET_HEALTH: return "set_health";
        case VD_CMD_INVINCIBLE: return "invincible";
        case VD_CMD_KEEP: return "keep";
        case VD_CMD_HIDE: return "hide";
        case VD_CMD_BRING: return "bring";
        case VD_CMD_FILM: return "film";
        case VD_CMD_ATTACK: return "attack";
        case VD_CMD_FLEE: return "flee";
        case VD_CMD_RELEASE: return "release";
        case VD_CMD_DELETE: return "delete";
        case VD_CMD_SET_STATUS_KEY: return "status_key";
        default: return "cmd";
    }
}

int Run(Job& job) {
    const vd_command& c = job.cmd;
    g_crashRing.Record(vendetta::CrashRing::kKindCommand, static_cast<std::uint64_t>(c.ped), g_nowMs.load(),
                       CommandName(c.kind));
    switch (c.kind) {
        case VD_CMD_FIND_SPAWN:
            return FindSpawn(c, job.result);
        case VD_CMD_IS_SAFE: {
            const vise::NativeHandle player = PlayerPed();
            if (!Valid(player)) return VD_E_FAILED;
            if (g_has.sphereVisible && CallBool(N::CAMERA::IS_SPHERE_VISIBLE, vise::Vec3{c.x, c.y, c.z}, 1.5f)) {
                return VD_E_FAILED;
            }
            return VD_OK;
        }
        case VD_CMD_SPAWN:
            return Spawn(c, job.result, true);
        case VD_CMD_SPAWN_AMBIENT:
            return Spawn(c, job.result, false);
        case VD_CMD_SET_HEALTH: {
            if (!g_has.setHealth || !g_has.maxHealth) return VD_E_UNSUPPORTED;
            vise::NativeHandle ped{};
            if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
            const int percent = std::clamp(c.i0, 0, 100);
            const int health = CallI32(N::ENTITY::GET_ENTITY_MAX_HEALTH, ped, false) * percent / 100;
            CallVoid(N::ENTITY::SET_ENTITY_HEALTH, ped, health, PlayerPed(), false, false);
            g_followed[c.ped].damaged = true;
            LogF("test: ped %lld health set to %d%%", static_cast<long long>(c.ped), percent);
            return VD_OK;
        }
        case VD_CMD_INVINCIBLE:
            if (!g_has.invincible) return VD_E_UNSUPPORTED;
            SetPlayerInvincible(c.i0 != 0);
            return VD_OK;
        case VD_CMD_KEEP:
            return Keep(c);
        case VD_CMD_HIDE:
            return Hide(c);
        case VD_CMD_BRING:
            return Bring(c);
        case VD_CMD_FILM:
            return AskFilm(c);
        case VD_CMD_ATTACK:
        case VD_CMD_FLEE:
        case VD_CMD_RELEASE:
            return Order(c);
        case VD_CMD_DELETE:
            if (!g_followed.count(c.ped)) return VD_E_UNKNOWN_PED;
            g_deletes.push_back(PendingDelete{c.ped, Clock::now()});
            return VD_OK;
        default:
            return VD_E_UNSUPPORTED;
    }
}

void RunDeletes() {
    if (g_deletes.empty()) return;
    for (const PendingDelete& d : g_deletes) {
        vise::NativeHandle ped{};
        if (RefOf(d.id, ped)) {
            CallVoid(N::ENTITY::SET_ENTITY_AS_MISSION_ENTITY, ped, true, true);
            AlignedHandle h{ped.lo, ped.hi};
            CallVoid(N::PED::DELETE_PED, &h);
            LogF("ped %lld removed (%lld ms after the command)", static_cast<long long>(d.id), ElapsedMs(d.since));
        } else if (ElapsedMs(d.since) > kDeleteGiveUpMs) {
            LogF("ped %lld: missing for %lld s, removal given up", static_cast<long long>(d.id), kDeleteGiveUpMs / 1000);
        }
        Forget(d.id);
    }
    g_deletes.clear();
}

void CommandFiber(void*) {
    for (;;) {
        if (g_host.script_wait(0.0) != VISE_OK || g_stop.load()) return;
        FlushLogs();
        if ((g_film.on || g_film.pending) && g_coreStarted.load() && !g_coreRunning.load()) EndFilm("core stopped");
        for (;;) {
            std::shared_ptr<Job> job;
            {
                std::lock_guard lock(g_jobMutex);
                if (g_jobs.empty()) break;
                job = g_jobs.front();
                g_jobs.pop_front();
            }
            const int status = Run(*job);
            bool orphan = false;
            {
                std::lock_guard lock(g_jobMutex);
                job->status = status;
                job->done = true;
                orphan = job->abandoned && (job->cmd.kind == VD_CMD_SPAWN || job->cmd.kind == VD_CMD_SPAWN_AMBIENT) &&
                         status == VD_OK;
            }
            g_jobDone.notify_all();
            if (orphan) {
                Log("spawn came too late: the ped is removed");
                g_deletes.push_back(PendingDelete{job->result.ped, Clock::now()});
            }
        }
        RunDeletes();
        RunFilm();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// vd_host table (called from the core thread)

void HostLog(const char* text) { QueueLog(text ? text : ""); }

void HostNotify(const char* text, std::int32_t ms) {
    if (!text || !*text) return;
    QueueLog(std::string("message: ") + text);
    std::lock_guard lock(g_msgMutex);
    if (g_messages.size() >= 8) g_messages.pop_front();
    g_messages.push_back(Message{text, ms});
}

void HostSubtitle(const char* text, std::int32_t ms) {
    if (!text || !*text) return;
    QueueLog(std::string("subtitle: ") + text);
    std::lock_guard lock(g_subMutex);
    if (g_subtitles.size() >= 4) g_subtitles.pop_front();
    g_subtitles.push_back(Subtitle{++g_subSeq, text, ms});
}

std::int32_t HostSnapshot(vd_snapshot* out, vd_ped* peds, std::int32_t maxPeds) {
    if (!out || out->size < sizeof(vd_snapshot) || maxPeds < 0) return -1;
    std::lock_guard lock(g_snapMutex);
    if (!g_haveSnap) return -1;
    *out = g_snap;
    out->keys = g_keys.exchange(0);
    const std::int32_t n = std::min<std::int32_t>(maxPeds, static_cast<std::int32_t>(g_snapPeds.size()));
    if (peds && n > 0) std::memcpy(peds, g_snapPeds.data(), sizeof(vd_ped) * static_cast<std::size_t>(n));
    return peds ? n : 0;
}

std::int32_t HostCommand(const vd_command* cmd, vd_result* result, std::int32_t timeoutMs) {
    if (!cmd) return VD_E_FAILED;
    if (g_stop.load()) return VD_E_STOPPING;
    if (cmd->kind == VD_CMD_SET_STATUS_KEY) {
        if (cmd->i0 < 1 || cmd->i0 > 0xFE) return VD_E_FAILED;
        g_statusKey.store(static_cast<std::uint32_t>(cmd->i0));
        return VD_OK;
    }
    auto job = std::make_shared<Job>();
    job->cmd = *cmd;
    std::unique_lock lock(g_jobMutex);
    g_jobs.push_back(job);
    if (timeoutMs <= 0) return VD_QUEUED;
    const bool done =
        g_jobDone.wait_for(lock, std::chrono::milliseconds(timeoutMs), [&] { return job->done || g_stop.load(); });
    if (!done || !job->done) {
        job->abandoned = true;
        return g_stop.load() ? VD_E_STOPPING : VD_E_TIMEOUT;
    }
    if (result) *result = job->result;
    return job->status;
}

std::int32_t HostShouldStop() { return g_stop.load() ? 1 : 0; }

// ---------------------------------------------------------------------------------------------------------------
// Core thread

std::string g_folder;
std::string g_dataDir, g_saveDir;
std::thread g_core;
std::mutex g_coreMutex;
std::condition_variable g_coreDone;
bool g_coreFinished = false;

std::string PluginFolder() {
#if defined(_WIN32)
    HMODULE module = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCWSTR>(&g_moduleAnchor), &module))
        return {};
    wchar_t path[MAX_PATH * 4];
    const DWORD len = GetModuleFileNameW(module, path, static_cast<DWORD>(std::size(path)));
    if (len == 0 || len >= std::size(path)) return {};
    std::wstring w(path, len);
    const std::size_t slash = w.find_last_of(L"\\/");
    w = slash == std::wstring::npos ? L"." : w.substr(0, slash);
    const int bytes = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), -1, nullptr, 0, nullptr, nullptr);
    std::string utf8(static_cast<std::size_t>(bytes > 0 ? bytes - 1 : 0), '\0');
    if (bytes > 1) WideCharToMultiByte(CP_UTF8, 0, w.c_str(), -1, utf8.data(), bytes, nullptr, nullptr);
    return utf8;
#else
    Dl_info info{};
    if (!dladdr(&g_moduleAnchor, &info) || !info.dli_fname) return {};
    std::string path = info.dli_fname;
    const auto slash = path.find_last_of('/');
    return slash == std::string::npos ? std::string(".") : path.substr(0, slash);
#endif
}

void* LoadNative(const std::string& path, std::string& error) {
#if defined(_WIN32)
    const int chars = MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, nullptr, 0);
    std::wstring w(static_cast<std::size_t>(chars > 0 ? chars - 1 : 0), L'\0');
    if (chars > 1) MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, w.data(), chars);
    HMODULE lib = LoadLibraryExW(w.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!lib) error = "LoadLibrary, error " + std::to_string(GetLastError());
    return lib;
#else
    void* lib = dlopen(path.c_str(), RTLD_NOW | RTLD_LOCAL);
    if (!lib) {
        const char* reason = dlerror();
        error = reason ? reason : "dlopen";
    }
    return lib;
#endif
}

void* Symbol(void* lib, const char* name) {
#if defined(_WIN32)
    return reinterpret_cast<void*>(GetProcAddress(static_cast<HMODULE>(lib), name));
#else
    return dlsym(lib, name);
#endif
}

void CoreThread() {
    {
        std::unique_lock lock(g_startMutex);
        g_startCv.wait(lock, [] { return g_startDecided || g_stop.load(); });
        if (!g_startAllowed || g_stop.load()) {
            std::lock_guard coreLock(g_coreMutex);
            g_coreFinished = true;
            g_coreDone.notify_all();
            return;
        }
    }

    const std::string path = g_folder + "/" + kNativeLibrary;
    std::string error;
    void* lib = LoadNative(path, error);
    int rc = -100;
    if (!lib) {
        QueueLog("core not found: " + path + " (" + error + ")");
        HostNotify("Vendetta : Vendetta.Native introuvable (voir vise.log)", 8000);
    } else {
        auto version = reinterpret_cast<vd_abi_version_fn>(Symbol(lib, "vd_abi_version"));
        auto run = reinterpret_cast<vd_run_fn>(Symbol(lib, "vd_run"));
        if (!version || !run || version() != VD_ABI_VERSION) {
            QueueLogF("core incompatible (interface %u, expected %u)", version ? version() : 0u, VD_ABI_VERSION);
            HostNotify("Vendetta : version du cœur incompatible avec le plugin", 8000);
        } else {
            vd_host host{};
            host.size = sizeof(vd_host);
            host.abi = VD_ABI_VERSION;
            host.data_dir = g_dataDir.c_str();
            host.save_dir = g_saveDir.c_str();
            host.log = HostLog;
            host.notify = HostNotify;
            host.snapshot = HostSnapshot;
            host.command = HostCommand;
            host.should_stop = HostShouldStop;
            host.subtitle = HostSubtitle;
            g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, g_nowMs.load(), "core:start");
            g_coreStarted = true;
            g_coreRunning = true;
            rc = run(&host);
            g_coreRunning = false;
            g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, static_cast<std::uint64_t>(rc), g_nowMs.load(),
                               "core:stop");
            QueueLogF("core stopped (code %d)", rc);
        }
        // NativeAOT runtime stays loaded for the life of the process.
    }
    std::lock_guard lock(g_coreMutex);
    g_coreFinished = true;
    g_coreDone.notify_all();
}

void VISE_CALL OnKey(void*, std::uint32_t vk, std::int32_t down, std::uint32_t modifiers) {
    if (down != 0 && (modifiers & VISE_KEY_MOD_REPEAT) == 0u && vk == g_statusKey.load()) {
        g_keys.fetch_or(VD_KEY_STATUS);
    }
}

bool CompatibleViseHost(const vise_host_api_v1* api) {
    if (!api) return false;
    if (api->abi_major != 1u || api->abi_minor < 4u) return false;
    const std::size_t minSize = offsetof(vise_host_api_v1, unregister_key) + sizeof(api->unregister_key);
    return api->size >= minSize;
}

}  // namespace

VISE_PLUGIN_ENTRY(const vise_host_api_v1* api, vise_plugin_info_v1* info) {
    if (!CompatibleViseHost(api)) return VISE_ERR_ABI_MISMATCH;
    if (info) {
        vise::fill_info(info, "Vendetta", "0.2.0", "Mbappinho");
    }
    g_host = vise::Host(api);
    g_stop = false;
    {
        std::lock_guard lock(g_startMutex);
        g_startDecided = false;
        g_startAllowed = false;
    }
    {
        std::lock_guard lock(g_coreMutex);
        g_coreFinished = false;
    }

    vise_target_image_info_v1 img{};
    img.size = sizeof(img);
    const bool haveImg = g_host.target_image(&img) == VISE_OK;
    const std::string_view build = haveImg ? vise::view(img.build) : std::string_view{};
    const bool simulated = (build == "simulated");
    LogF("loaded (VISE host ABI %u.%u, build %.*s)", api->abi_major, api->abi_minor,
         static_cast<int>(build.size()), build.empty() ? "?" : build.data());
    if (!simulated && !build.empty() && build != "1.0.2.1") {
        Log("unexpected build (expected 1.0.2.1): Vendetta stays idle");
        return VISE_OK;
    }
    g_simulated = simulated;

    const std::string baseFolder = PluginFolder();
    if (baseFolder.empty()) {
        Log("plugin folder could not be determined: Vendetta stays idle");
        return VISE_OK;
    }
    g_folder = baseFolder + "/vendetta";
    g_dataDir = g_folder + "/data";
    g_saveDir = g_folder + "/saves";

    std::vector<std::string> prevCrashLines;
    if (g_crashRing.Open(g_folder + "/crash-ring.bin", prevCrashLines)) {
        for (const std::string& line : prevCrashLines) Log(line);
        g_crashRing.Record(vendetta::CrashRing::kKindLifecycle, 0u, 0, "init");
    }

    if (g_host.has_keyboard()) {
        g_host.register_key(OnKey, nullptr, &g_keyHandle);
    }
    vise_status_t st = g_host.register_script(WatchFiber, nullptr, &g_watchScript);
    if (st == VISE_OK) st = g_host.register_script(CommandFiber, nullptr, &g_commandScript);
    if (st != VISE_OK) {
        if (vise_handle_valid(g_watchScript)) g_host.unregister_script(g_watchScript);
        if (vise_handle_valid(g_keyHandle)) g_host.unregister_key(g_keyHandle);
        return st;
    }

    g_core = std::thread(CoreThread);
    return VISE_OK;
}

VISE_PLUGIN_SHUTDOWN(const vise_host_api_v1*) {
    {
        std::lock_guard lock(g_jobMutex);
        g_stop = true;
    }
    g_startCv.notify_all();
    g_jobDone.notify_all();
    if (g_host) {
        if (vise_handle_valid(g_commandScript)) g_host.unregister_script(g_commandScript);
        if (vise_handle_valid(g_watchScript)) g_host.unregister_script(g_watchScript);
        if (vise_handle_valid(g_keyHandle)) g_host.unregister_key(g_keyHandle);
    }
    if (g_core.joinable()) {
        std::unique_lock lock(g_coreMutex);
        if (g_coreDone.wait_for(lock, std::chrono::seconds(5), [] { return g_coreFinished; })) {
            lock.unlock();
            g_core.join();
        } else {
            lock.unlock();
#if defined(_WIN32)
            HMODULE pinned = nullptr;
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                               reinterpret_cast<LPCWSTR>(&g_moduleAnchor), &pinned);
#endif
            Log("core thread did not stop in 5 s: detaching");
            g_core.detach();
        }
    }
    FlushLogs();
    g_crashRing.CloseClean(g_nowMs.load());
}
