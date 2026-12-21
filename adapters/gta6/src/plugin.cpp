// Vendetta for GTA 6: ScriptHook VI plugin (build 1794606036 = Xbox 1.0.2.1).
//
// The plugin holds none of Vendetta's rules. It reads the game, runs the core's commands and is its door
// (vendetta_abi.h):
//   - "watch" fiber: every 250 ms, the player's state, the screen, the clock and the tracked peds (the mod's
//     own and those fighting the player), plus the game's scripts and the equipped kits every second;
//   - "command" fiber: every frame, the core's commands (spawn point, spawn, attack, flee, send away, removal
//     on the next owner tick, and a rival's own ped kept out of sight between his returns);
//   - "core" thread: loads vendetta/Vendetta.Native.dll (the C# core compiled to native code) and calls vd_run.
//     .NET never runs on a ScriptHook VI fiber.
// Rivals' lines go to the game's own subtitles (engine functions checked byte by byte; the help bubble otherwise).
// The status key (statusKey in gta6.json, F7 by default) shows Vendetta's status. shvi.log lines start with "vendetta: ".
// The in-game test (a test.on file in vendetta/) adds four commands: spawn a ped that counts as the game's, set a
// ped's health, make the player invincible (given back by the watch fiber if the core stops first), film a ped's face.
#include "vendetta_abi.h"

#include <shvi/natives_full.hpp>
#include <shvi/shvi.hpp>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <deque>
#include <iterator>
#include <map>
#include <memory>
#include <mutex>
#include <random>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#if defined(_WIN32)
#  include <windows.h>
#else
#  include <dlfcn.h>
#endif

namespace {

namespace N = shvi::nativedb;
using Clock = std::chrono::steady_clock;

constexpr std::uint32_t kExpectedBuild = 1794606036u;
// Status key: F7 until the core has passed the one from gta6.json (F10 opens the overlay of some players'
// compatibility layer).
std::atomic<std::uint32_t> g_statusKey{0x76};
constexpr std::uint32_t kStory000 = 0x5B5EEFFEu;
// TASK_COMBAT_PED values validated by the probe (the ped attacks the player).
constexpr std::uint32_t kCombatArg2 = 0x00100000u;
constexpr std::int32_t kThreatAggressive = static_cast<std::int32_t>(0xC91D8B07u);
constexpr float kFollowRadius = 100.0f;
constexpr float kForgetRadius = 250.0f;
constexpr long long kForgetAfterMs = 180000;
constexpr long long kDeleteGiveUpMs = 60000;
constexpr int kMaxWorldPeds = 1024;
constexpr float kPi = 3.14159265358979f;

#if defined(_WIN32)
constexpr const char* kNativeLibrary = "Vendetta.Native.dll";
#else
constexpr const char* kNativeLibrary = "Vendetta.Native.so";
#endif

// ---------------------------------------------------------------------------------------------------------------
// Log. Calls from the core thread are queued and flushed on the game/simulator fibers so shvi_sim's
// unsynchronized log vector is never written from two threads at once.

std::mutex g_logMutex;
std::deque<std::string> g_pendingLogs;

void Log(const std::string& text) {
    std::string line = "vendetta: " + text;
    shvi::api()->log(line.c_str());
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
    std::deque<std::string> pending;
    {
        std::lock_guard lock(g_logMutex);
        pending.swap(g_pendingLogs);
    }
    for (const std::string& line : pending) shvi::api()->log(line.c_str());
}

void LogF(const char* fmt, ...) {
    char buf[700];
    va_list args;
    va_start(args, fmt);
    std::vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    Log(buf);
}

bool Valid(const shvi_entity_ref& r) { return r.lo != 0 || r.hi != 0; }
bool Same(const shvi_entity_ref& a, const shvi_entity_ref& b) { return a.lo == b.lo && a.hi == b.hi; }

float Distance(const N::Vec3& a, const N::Vec3& b) {
    const float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
    return std::sqrt(dx * dx + dy * dy + dz * dz);
}

long long ElapsedMs(Clock::time_point since) {
    return std::chrono::duration_cast<std::chrono::milliseconds>(Clock::now() - since).count();
}

// A native missing from the installed table does nothing and returns zeros: the natives whose result matters
// and that the probe has not checked in game yet are checked once.
struct Optional {
    bool year = false, month = false, safeCoord = false, sphereVisible = false, camRot = false, flee = false,
         wander = false, inWater = false, inAir = false, damagedBy = false, inCombat = false, armed = false,
         accuracy = false, maxHealth = false, setHealth = false, invincible = false, isPed = false,
         keep = false, camera = false;
};
Optional g_has;

void CheckNatives() {
    struct Item {
        const char* name;
        bool* flag;
    };
    const Item items[] = {{"GET_CLOCK_YEAR", &g_has.year},
                          {"GET_CLOCK_MONTH", &g_has.month},
                          {"GET_SAFE_COORD_FOR_PED", &g_has.safeCoord},
                          {"IS_SPHERE_VISIBLE", &g_has.sphereVisible},
                          {"GET_GAMEPLAY_CAM_ROT", &g_has.camRot},
                          {"TASK_FLEE_PED", &g_has.flee},
                          {"TASK_WANDER_STANDARD", &g_has.wander},
                          {"IS_ENTITY_IN_WATER", &g_has.inWater},
                          {"IS_ENTITY_IN_AIR", &g_has.inAir},
                          {"HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY", &g_has.damagedBy},
                          {"IS_PED_IN_COMBAT", &g_has.inCombat},
                          {"IS_PED_ARMED", &g_has.armed},
                          {"SET_PED_ACCURACY", &g_has.accuracy},
                          {"SET_ENTITY_MAX_HEALTH", &g_has.maxHealth},
                          {"SET_ENTITY_HEALTH", &g_has.setHealth},
                          {"SET_ENTITY_INVINCIBLE", &g_has.invincible},
                          {"IS_ENTITY_A_PED", &g_has.isPed}};
    std::string missing;
    for (const Item& item : items) {
        *item.flag = shvi::native_exists(item.name);
        if (!*item.flag) missing += std::string(missing.empty() ? "" : ", ") + item.name;
    }
    // Keeping a rival's own ped between his returns, and the in-game test's camera: all or nothing.
    const char* keepNatives[] = {"SET_ENTITY_AS_MISSION_ENTITY", "SET_ENTITY_COORDS_NO_OFFSET", "FREEZE_ENTITY_POSITION",
                                 "SET_ENTITY_VISIBLE", "SET_BLOCKING_OF_NON_TEMPORARY_EVENTS", "CLEAR_PED_TASKS_IMMEDIATELY",
                                 "SET_ENTITY_INVINCIBLE", "SET_ENTITY_HEADING", "SET_ENTITY_MAX_HEALTH", "SET_ENTITY_HEALTH"};
    const char* cameraNatives[] = {"CREATE_CAMERA", "SET_CAM_COORD", "SET_CAM_ROT", "POINT_CAM_AT_COORD", "SET_CAM_ACTIVE",
                                   "RENDER_SCRIPT_CAMS", "DESTROY_CAM", "GET_ENTITY_FORWARD_VECTOR"};
    g_has.keep = true;
    for (const char* name : keepNatives) {
        if (shvi::native_exists(name)) continue;
        g_has.keep = false;
        missing += std::string(missing.empty() ? "" : ", ") + name + " (rivals' own peds)";
    }
    g_has.camera = true;
    for (const char* name : cameraNatives) {
        if (shvi::native_exists(name)) continue;
        g_has.camera = false;
        missing += std::string(missing.empty() ? "" : ", ") + name + " (test camera)";
    }
    Log(missing.empty() ? "natives: all present" : "natives missing: " + missing);
}

// ---------------------------------------------------------------------------------------------------------------
// Tracked peds. Both fibers run one after the other on the game thread: no lock between them.

using RefKey = std::pair<std::uint64_t, std::uint64_t>;

struct Followed {
    shvi_entity_ref ref{};
    bool mod = false;
    bool damaged = false;
    long long lastFlagMs = 0;
    // A rival's own ped (VD_CMD_KEEP): made a mission entity on an owner tick, then hidden until his next return.
    bool kept = false;
    bool missionDone = false;
    bool hidePending = false;
    bool hidden = false;
    N::Vec3 hideAt{};
    int baseMaxHealth = 0;  // its maximum before the first return, so that the health multiplier does not add up
};

std::map<RefKey, std::int64_t> g_idOf;
std::map<std::int64_t, Followed> g_followed;
std::int64_t g_nextId = 1;

std::int64_t IdOf(const shvi_entity_ref& ref) {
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

// The in-game test makes the player invincible. If the core stops before giving normal damage back (error,
// unload), the watch fiber gives it back.
std::atomic<bool> g_playerInvincible{false};
std::atomic<long long> g_nowMs{0};  // the watch fiber's play time (Reader::now), for the command fiber
std::atomic<bool> g_coreStarted{false};
std::atomic<bool> g_coreRunning{false};
// The in-game test's own script camera (VD_CMD_FILM) is not a cutscene: while it renders, and for a second after,
// the snapshot does not say VD_CAMERA_SCRIPTED (the first run, 2026-12-17, abandoned the encounter for "story").
Clock::time_point g_ownCameraUntil{};

void SetPlayerInvincible(bool on) {
    N::ENTITY::SET_ENTITY_INVINCIBLE(N::PLAYER::PLAYER_PED_ID(), on);
    g_playerInvincible = on;
    Log(on ? "test: player invincible" : "test: player takes damage again");
}

// ---------------------------------------------------------------------------------------------------------------
// Snapshot published for the core

std::mutex g_snapMutex;
vd_snapshot g_snap{};
std::vector<vd_ped> g_snapPeds;
bool g_haveSnap = false;
std::atomic<std::uint32_t> g_keys{0};
std::atomic<bool> g_stop{false};
// In the simulator, frames follow each other without waiting: they are paced on real time so that the core
// thread has time to start.
bool g_simulated = false;

struct Reader {
    Clock::time_point last = Clock::now();
    long long realMs = 0;
    std::uint32_t sequence = 0;
    Clock::time_point nextSlow{};
    std::vector<std::uint32_t> scripts;
    std::vector<std::uint32_t> kits;
    bool kitsRead = false;
    bool storyWarned = false;
    long long now = 0;  // realMs, for the tracked peds
};

void ReadScripts(Reader& r) {
    r.scripts.clear();
    N::SCRIPT::SCRIPT_THREAD_ITERATOR_RESET();
    for (int i = 0; i < 1024 && static_cast<int>(r.scripts.size()) < VD_MAX_SCRIPTS; ++i) {
        const std::int32_t id = N::SCRIPT::SCRIPT_THREAD_ITERATOR_GET_NEXT_THREAD_ID();
        if (id == 0) break;
        r.scripts.push_back(N::SCRIPT::_GET_HASH_OF_THREAD(id));
    }
}

struct Kit {
    std::uint32_t kit, state, category, value;
};

void ReadKits(Reader& r, shvi_entity_ref player) {
    shvi::ScriptContext ctx(kStory000);
    if (!ctx.Ok()) {
        r.kitsRead = false;
        if (!r.storyWarned) {
            Log("outfit: the story000 script is not running, mask unreadable");
            r.storyWarned = true;
        }
        return;
    }
    shvi::ScriptArray array(N::MISC::_GET_EQUIPPED_ITEM_KIT_DATA_FOR_PED(player));
    if (!array.Ok()) {
        r.kitsRead = false;
        return;
    }
    r.kits.clear();
    const std::uint32_t count = array.Count();
    for (std::uint32_t i = 0; i < count && r.kits.size() < VD_MAX_KITS; ++i) {
        Kit k{};
        if (!array.Read(i, &k)) break;
        r.kits.push_back(k.kit);
    }
    r.kitsRead = true;
}

// GET_ENTITY_MODEL's result cell holds the model's whole 64-bit key (ScriptHook VI's own script layer keeps it);
// the typed wrapper cuts it to 32 bits. 0 when the cell does not look like a whole key of this model.
std::uint64_t WholeModelKey(shvi_entity_ref e, std::uint32_t model32) {
    const shvi_api* a = shvi::api();
    a->native_init(shvi::sdk::EngineHash("GET_ENTITY_MODEL"));
    a->native_push64(e.lo);
    a->native_push64(e.hi);
    const std::uint64_t* r = a->native_call();
    const std::uint64_t key = r ? r[0] : 0;
    return (key >> 32) != 0 && static_cast<std::uint32_t>(key) == model32 ? key : 0;
}

vd_ped ReadPed(const Followed& f, std::int64_t id, shvi_entity_ref player) {
    vd_ped p{};
    p.id = id;
    const N::Vec3 at = N::ENTITY::GET_ENTITY_COORDS(f.ref, false);
    p.x = at.x;
    p.y = at.y;
    p.z = at.z;
    const bool dead = N::ENTITY::IS_ENTITY_DEAD(f.ref);
    const int maxHealth = std::max(1, N::ENTITY::GET_ENTITY_MAX_HEALTH(f.ref, false));
    p.health = dead ? 0.0f : std::clamp(static_cast<float>(N::ENTITY::GET_ENTITY_HEALTH(f.ref)) / maxHealth, 0.0f, 1.0f);
    p.model = N::ENTITY::GET_ENTITY_MODEL(f.ref);
    p.model_key = WholeModelKey(f.ref, p.model);
    p.group = N::PED::GET_PED_RELATIONSHIP_GROUP_HASH(f.ref);
    std::uint32_t flags = 0;
    if (!dead) {
        flags |= VD_PED_ALIVE;
        if (N::PED::IS_PED_FLEEING(f.ref)) flags |= VD_PED_FLEEING;
        if (g_has.inCombat && N::PED::IS_PED_IN_COMBAT(f.ref, player)) flags |= VD_PED_IN_COMBAT;
        if (g_has.armed && N::WEAPON::IS_PED_ARMED(f.ref, 6)) flags |= VD_PED_ARMED;
    } else {
        p.death_cause = N::PED::GET_PED_CAUSE_OF_DEATH(f.ref);
        const shvi_entity_ref killer = N::PED::GET_PED_SOURCE_OF_DEATH(f.ref);
        p.killer = Same(killer, player) ? VD_KILLER_PLAYER : Valid(killer) ? IdOf(killer) : 0;
    }
    if (f.damaged) flags |= VD_PED_DAMAGED;
    if (N::ENTITY::IS_ENTITY_ON_SCREEN(f.ref)) flags |= VD_PED_ON_SCREEN;
    if (f.mod) flags |= VD_PED_MOD;
    else if (N::ENTITY::IS_ENTITY_A_MISSION_ENTITY(f.ref)) flags |= VD_PED_MISSION;
    p.flags = flags;
    return p;
}

// Nearby peds who fight the player, or whom the player hurt or killed, become tracked; a tracked ped stays so
// while it exists, stays within 250 m and has fought in the last 3 minutes. The mod's own peds, always.
void ScanPeds(Reader& r, shvi_entity_ref player, const N::Vec3& me) {
    static shvi_entity_ref buf[kMaxWorldPeds];
    const int n = shvi::world_get_all(SHVI_ENTITY_PED, buf, kMaxWorldPeds);
    for (int i = 0; i < n && i < kMaxWorldPeds; ++i) {
        const shvi_entity_ref ped = buf[i];
        if (!Valid(ped) || Same(ped, player) || N::PED::IS_PED_A_PLAYER(ped)) continue;
        if (Distance(N::ENTITY::GET_ENTITY_COORDS(ped, false), me) > kFollowRadius) continue;
        const bool dead = N::ENTITY::IS_ENTITY_DEAD(ped);
        bool flagged = false, damaged = false;
        if (!dead) {
            flagged = g_has.inCombat && N::PED::IS_PED_IN_COMBAT(ped, player);
            damaged = g_has.damagedBy && N::ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY(ped, player, true, false);
        } else {
            const auto it = g_idOf.find(RefKey{ped.lo, ped.hi});
            if (it == g_idOf.end() || !g_followed.count(it->second)) {
                // A body that was not tracked: only if the player killed it.
                flagged = Same(N::PED::GET_PED_SOURCE_OF_DEATH(ped), player);
            }
        }
        if (!flagged && !damaged) continue;
        const std::int64_t id = IdOf(ped);
        Followed& f = g_followed[id];
        f.ref = ped;
        f.damaged |= damaged;
        f.lastFlagMs = r.now;
    }

    for (auto it = g_followed.begin(); it != g_followed.end();) {
        Followed& f = it->second;
        const bool exists = Valid(f.ref) && N::ENTITY::DOES_ENTITY_EXIST(f.ref);
        bool forget = !exists;
        if (exists && !f.mod) {
            const float d = Distance(N::ENTITY::GET_ENTITY_COORDS(f.ref, false), me);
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

    const shvi_entity_ref player = N::PLAYER::PLAYER_PED_ID();
    if (!Valid(player)) return;
    const N::Vec3 me = N::ENTITY::GET_ENTITY_COORDS(player, true);

    vd_snapshot s{};
    s.size = sizeof(vd_snapshot);
    s.sequence = ++r.sequence;
    s.real_ms = r.realMs;
    s.day = N::CLOCK::GET_CLOCK_DAY_OF_MONTH();
    s.hour = N::CLOCK::GET_CLOCK_HOURS();
    s.minute = N::CLOCK::GET_CLOCK_MINUTES();
    if (g_has.year && g_has.month) {
        s.year = N::CLOCK::GET_CLOCK_YEAR();
        s.month = N::CLOCK::GET_CLOCK_MONTH();
    }
    s.wanted = N::PLAYER::GET_PLAYER_WANTED_LEVEL(player);
    s.x = me.x;
    s.y = me.y;
    s.z = me.z;
    s.heading = N::ENTITY::GET_ENTITY_HEADING(player) * 180.0f / kPi;  // GTA 6 gives radians, the ABI degrees
    const int maxHealth = std::max(1, N::ENTITY::GET_ENTITY_MAX_HEALTH(player, false));
    s.health = std::clamp(static_cast<float>(N::ENTITY::GET_ENTITY_HEALTH(player)) / maxHealth, 0.0f, 1.0f);
    s.player_model = N::ENTITY::GET_ENTITY_MODEL(player);

    std::uint32_t flags = 0;
    const bool dead = N::ENTITY::IS_ENTITY_DEAD(player) || N::PLAYER::IS_PLAYER_DEAD(0);
    if (dead) {
        flags |= VD_PLAYER_DEAD;
        s.death_cause = N::PED::GET_PED_CAUSE_OF_DEATH(player);
        const shvi_entity_ref killer = N::PED::GET_PED_SOURCE_OF_DEATH(player);
        if (Valid(killer) && !Same(killer, player) && (!g_has.isPed || N::ENTITY::IS_ENTITY_A_PED(killer))) {
            s.killer = IdOf(killer);
            if (!g_followed.count(s.killer)) {
                Followed& f = g_followed[s.killer];
                f.ref = killer;
                f.lastFlagMs = r.now;
            }
        }
    }
    if (N::PLAYER::IS_PLAYER_BEING_ARRESTED(player, false)) flags |= VD_PLAYER_ARRESTED;
    const bool inVehicle = N::PED::IS_PED_IN_ANY_VEHICLE(player, false, false, false);
    if (inVehicle) {
        flags |= VD_PLAYER_IN_VEHICLE;
        if (g_has.inWater && N::ENTITY::IS_ENTITY_IN_WATER(player)) flags |= VD_PLAYER_IN_WATER;
        if (g_has.inAir && N::ENTITY::IS_ENTITY_IN_AIR(player)) flags |= VD_PLAYER_IN_AIR;
    }
    if (N::INTERIOR::GET_INTERIOR_FROM_ENTITY(player) != 0) flags |= VD_PLAYER_INTERIOR;
    if (N::STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS()) flags |= VD_PLAYER_SWITCHING;
    if (!N::CAM::IS_GAMEPLAY_CAM_RENDERING() && Clock::now() >= g_ownCameraUntil) flags |= VD_CAMERA_SCRIPTED;
    if (N::CAM::IS_SCREEN_FADED_OUT()) flags |= VD_SCREEN_FADED;
    if (N::DLC::GET_IS_LOADING_SCREEN_ACTIVE()) flags |= VD_LOADING;
    if (N::AUDIO::_IS_ANY_CONVERSATION_PLAYING(false) || N::AUDIO::_IS_PED_IN_ANY_CONVERSATION(player, false))
        flags |= VD_CONVERSATION;
    if (N::PED::IS_PED_RUNNING_MOBILE_PHONE_TASK(player, false)) flags |= VD_PHONE;
    if (N::PLAYER::IS_PLAYER_PLAYING(0)) flags |= VD_PLAYER_PLAYING;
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
    // The mod's peds first, then the nearest.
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

// Core messages. ScriptHook VI's notification goes through its drawing layer, which does not always attach to
// the game's screen ("overlay status: not attached": nothing shows). Messages therefore go through the game's
// help bubble (top left), one at a time, and through the notification only if the bubble is refused.
struct Message {
    std::string text;
    std::int32_t ms;
};
std::mutex g_msgMutex;
std::deque<Message> g_messages;
Clock::time_point g_msgUntil{};
bool g_helpFailedLogged = false;

void ShowMessages() {
    if (Clock::now() < g_msgUntil) return;
    Message m;
    {
        std::lock_guard lock(g_msgMutex);
        if (g_messages.empty()) return;
        m = std::move(g_messages.front());
        g_messages.pop_front();
    }
    std::string help = m.text;
    for (std::size_t at = help.find(" | "); at != std::string::npos; at = help.find(" | ", at)) help.replace(at, 3, "~n~");
    const std::int32_t ms = m.ms > 0 ? m.ms : 5000;
    const int rc = shvi::hud_help_show(help.c_str(), ms);
    if (rc != SHVI_OK) {
        if (!g_helpFailedLogged) {
            LogF("help bubble refused (code %d): messages as notifications", rc);
            g_helpFailedLogged = true;
        }
        shvi::notify(m.text.c_str(), ms);
    }
    g_msgUntil = Clock::now() + std::chrono::milliseconds(ms + 500);
}

void HostNotify(const char* text, std::int32_t ms);

// Rivals' lines, in the game's own subtitles. ScriptHook VI refuses the subtitle native on this build, so the
// plugin calls the engine's functions of build 1794606036, as the probe did in game on 2026-12-16 (line shown at
// the bottom, the game's "Name: line" form with the name in colour): GetSubtitleData (+0x22D3360) gives the
// subtitle object, SubtitleData::AddSubtitle (+0x27F76F0) queues a line (duration in ms, UTF-8 text, copied).
// Addresses and byte checks from the leonida-voices mod (MIT, ssyst3mfr), after notes by heavy-chassis. Both
// functions are checked byte by byte before any call; elsewhere the line goes to the help bubble.
using GetSubtitleDataFn = void* (*)();
using AddSubtitleFn = int (*)(void*, std::uint32_t, const char*);

bool CodeMatches(const std::uint8_t* base, std::size_t size, std::size_t offset, const char* hex) {
    std::size_t length = 0;
    for (const char* q = hex; *q;) {
        while (*q == ' ') ++q;
        if (!*q) break;
        if (q[0] == '?' && q[1] != '?') return false;
        if (q[0] != '?' && (!q[1] || q[1] == ' ')) return false;
        ++length;
        q += 2;
    }
    if (!base || offset > size || length > size - offset) return false;
    const std::uint8_t* at = base + offset;
#if defined(_WIN32)
    MEMORY_BASIC_INFORMATION mi{};
    if (!VirtualQuery(at, &mi, sizeof mi) || mi.State != MEM_COMMIT ||
        (mi.Protect & (PAGE_GUARD | PAGE_NOACCESS)) != 0 ||
        !(mi.Protect & (PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)))
        return false;
    const auto* regionEnd = static_cast<const std::uint8_t*>(mi.BaseAddress) + mi.RegionSize;
    if (at + length > regionEnd) return false;
#endif
    for (const char* q = hex; *q;) {
        while (*q == ' ') ++q;
        if (!*q) break;
        if (q[0] != '?') {
            const char pair[3] = {q[0], q[1], 0};
            if (*at != static_cast<std::uint8_t>(std::strtoul(pair, nullptr, 16))) return false;
        }
        ++at;
        q += 2;
    }
    return true;
}

// 1: the engine took the line; 0: functions not found on this game; -1: the subtitle object is not ready yet.
int GameSubtitle(const char* utf8, std::uint32_t ms) {
    static int state = 0;  // 0 not looked for, 1 found, 2 absent
    static GetSubtitleDataFn getData = nullptr;
    static AddSubtitleFn add = nullptr;
    if (state == 0) {
        std::size_t size = 0;
        const auto* base = static_cast<const std::uint8_t*>(shvi::game_image(&size));
        const bool ok = CodeMatches(base, size, 0x22D3360, "48 8b 05 ?? ?? ?? ?? c3") &&
                        CodeMatches(base, size, 0x27F76F0, "41 56 56 57 55 53 48 83 ec 20 4d 89 c6 89 d5 48 89 ce");
        if (ok) {
            getData = reinterpret_cast<GetSubtitleDataFn>(const_cast<std::uint8_t*>(base) + 0x22D3360);
            add = reinterpret_cast<AddSubtitleFn>(const_cast<std::uint8_t*>(base) + 0x27F76F0);
        }
        state = ok ? 1 : 2;
        LogF("subtitles: engine functions %s (game image %s, %zu bytes)", ok ? "found, bytes match" : "not found",
             base ? "known" : "unknown", size);
    }
    if (state != 1) return 0;
    void* data = getData();
    if (!data) return -1;
    add(data, ms, utf8);
    return 1;
}

struct Subtitle {
    std::uint64_t seq;
    std::string text;
    std::int32_t ms;
    Clock::time_point queued;
};
std::mutex g_subMutex;
std::deque<Subtitle> g_subtitles;
std::uint64_t g_subSeq = 0;
Clock::time_point g_subUntil{};

// One line at a time, each for its own duration. A line the engine cannot show within 2 s becomes a message.
void ShowSubtitles() {
    if (Clock::now() < g_subUntil) return;
    Subtitle s;
    {
        std::lock_guard lock(g_subMutex);
        if (g_subtitles.empty()) return;
        s = g_subtitles.front();
    }
    const std::int32_t ms = std::clamp<std::int32_t>(s.ms, 1000, 15000);
    const int rc = GameSubtitle(s.text.c_str(), static_cast<std::uint32_t>(ms));
    if (rc == -1 && Clock::now() - s.queued < std::chrono::seconds(2)) return;  // try again on the next pass
    {
        std::lock_guard lock(g_subMutex);
        if (!g_subtitles.empty() && g_subtitles.front().seq == s.seq) g_subtitles.pop_front();
    }
    if (rc == 1) {
        g_subUntil = Clock::now() + std::chrono::milliseconds(ms + 300);
        Log("subtitle shown: " + s.text);
    } else {
        Log(std::string("subtitle ") + (rc == 0 ? "not available" : "object not ready") + ": as a message");
        HostNotify(s.text.c_str(), ms);
    }
}

void WatchFiber(void*) {
    CheckNatives();
    Reader r;
    for (;;) {
        shvi::wait(250);
        if (g_stop.load()) return;
        FlushLogs();
        if (shvi::api()->is_blocked()) continue;
        if (g_playerInvincible.load() && !g_coreRunning.load()) SetPlayerInvincible(false);
        ReadWorld(r);
        ShowSubtitles();
        ShowMessages();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Core commands

struct Job {
    vd_command cmd{};
    vd_result result{};
    int status = VD_E_TIMEOUT;
    bool done = false;
    bool abandoned = false;  // the core no longer waits: a spawn that succeeds too late is removed
};

std::mutex g_jobMutex;
std::condition_variable g_jobDone;
std::deque<std::shared_ptr<Job>> g_jobs;

struct PendingDelete {
    std::int64_t id;
    Clock::time_point since;
};
std::vector<PendingDelete> g_deletes;
std::mt19937 g_rng{0x5EEDu};

float Uniform(float a, float b) { return std::uniform_real_distribution<float>(a, b)(g_rng); }

int FindSpawn(const vd_command& c, vd_result& out) {
    const shvi_entity_ref player = N::PLAYER::PLAYER_PED_ID();
    const N::Vec3 me = N::ENTITY::GET_ENTITY_COORDS(player, true);
    const float minD = std::max(1.0f, c.a), maxD = std::max(minD, c.b);
    // GTA 6's angle natives work in radians (the probe's eighth run, 2026-12-17); this function thinks in degrees.
    const float camYaw = (g_has.camRot ? N::CAM::GET_GAMEPLAY_CAM_ROT(2).z : N::ENTITY::GET_ENTITY_HEADING(player)) *
                         180.0f / kPi;
    const float behind = camYaw + 180.0f;
    N::Vec3 last{};
    const char* how = "no known ground";
    // Behind the camera first; then wider, then all around (still out of sight): with the camera read in radians
    // (2026-12-17), the 12 tries behind the player found nothing in the in-game test, where the old wrong direction
    // had always found a point. Why each try failed goes to the log.
    int noGround = 0, tooClose = 0, seen = 0;
    constexpr int kTries = 18;
    for (int attempt = 0; attempt < kTries; ++attempt) {
        const float spread = attempt < 6 ? 75.0f : attempt < 12 ? 135.0f : 180.0f;
        const float angle = (behind + Uniform(-spread, spread)) * kPi / 180.0f;
        const float d = Uniform(minD, maxD);
        // Game heading: 0 = north (+Y), 90 = west (-X).
        N::Vec3 p{me.x - std::sin(angle) * d, me.y + std::cos(angle) * d, me.z, 0.0f};
        last = p;
        if (g_has.safeCoord) {
            N::Vec3 safe{};
            if (!N::PATHFIND::GET_SAFE_COORD_FOR_PED(p, true, shvi_p2u(&safe), 0)) { ++noGround; continue; }
            if (Distance(safe, me) < minD * 0.9f) { ++tooClose; continue; }
            p = safe;
            how = "GET_SAFE_COORD_FOR_PED";
        }
        if (g_has.sphereVisible && N::CAM::IS_SPHERE_VISIBLE(p, 1.5f)) { ++seen; continue; }
        out.x = p.x;
        out.y = p.y;
        out.z = p.z;
        LogF("spawn point %.0f m away (%s, attempt %d, %s; camera yaw %.0f, failed before: %d no ground, %d too "
             "close, %d in sight)", Distance(p, me), how, attempt + 1,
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

int Spawn(const vd_command& c, vd_result& out, bool mod) {
    shvi_entity_ref made{};
    const auto start = Clock::now();
    const int rc = shvi::ped_create(c.model, c.x, c.y, c.z, c.heading * kPi / 180.0f, 0, &made);
    if (rc != SHVI_OK || !Valid(made)) {
        LogF("spawn refused by the game (code %d, %lld ms)", rc, ElapsedMs(start));
        return VD_E_FAILED;
    }
    const std::int64_t id = IdOf(made);
    Followed& f = g_followed[id];
    f.ref = made;
    f.mod = mod;
    f.lastFlagMs = g_nowMs.load();  // an ambient ped is followed like a fighter from now on
    if (c.i0 > 0 && g_has.maxHealth && g_has.setHealth) {
        const int health = std::max(1, N::ENTITY::GET_ENTITY_MAX_HEALTH(made, false) * c.i0 / 100);
        N::ENTITY::SET_ENTITY_MAX_HEALTH(made, health);
        N::ENTITY::SET_ENTITY_HEALTH(made, health, shvi_entity_ref{}, false, false);
    }
    if (c.i1 >= 0 && g_has.accuracy) N::PED::SET_PED_ACCURACY(made, c.i1);
    out.ped = id;
    LogF("ped %lld created in %lld ms", static_cast<long long>(id), ElapsedMs(start));
    return VD_OK;
}

bool RefOf(std::int64_t id, shvi_entity_ref& ref) {
    auto it = g_followed.find(id);
    if (it == g_followed.end() || !Valid(it->second.ref) || !N::ENTITY::DOES_ENTITY_EXIST(it->second.ref)) return false;
    ref = it->second.ref;
    return true;
}

// ---------------------------------------------------------------------------------------------------------------
// A rival's own ped. In GTA 6 a model is a population of faces and no native reads or copies a face (the probe's
// ninth run, 2026-12-17: a clone of the same model key is another person): the ped the rival was born from is kept
// alive, hidden out of sight between his returns, and brought back for the next encounter.

void HideNow(std::int64_t id, Followed& f) {
    const N::Vec3 from = N::ENTITY::GET_ENTITY_COORDS(f.ref, true);
    N::TASK::CLEAR_PED_TASKS_IMMEDIATELY(f.ref, false, false);
    N::PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(f.ref, true);
    N::ENTITY::SET_ENTITY_INVINCIBLE(f.ref, true);
    N::ENTITY::SET_ENTITY_COORDS_NO_OFFSET(f.ref, f.hideAt, false, false, false, 0.0f);
    N::ENTITY::FREEZE_ENTITY_POSITION(f.ref, true);
    N::ENTITY::SET_ENTITY_VISIBLE(f.ref, false);
    f.hidePending = false;
    f.hidden = true;
    const N::Vec3 now = N::ENTITY::GET_ENTITY_COORDS(f.ref, true);
    LogF("ped %lld hidden %.0f m from where it stood (%.1f m from the hiding place)", static_cast<long long>(id),
         Distance(from, f.hideAt), Distance(now, f.hideAt));
}

int Keep(const vd_command& c) {
    if (!g_has.keep) return VD_E_UNSUPPORTED;
    shvi_entity_ref ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    if (N::ENTITY::IS_ENTITY_DEAD(ped)) return VD_E_FAILED;
    Followed& f = g_followed[c.ped];
    f.mod = true;
    f.kept = true;
    if (f.baseMaxHealth <= 0) f.baseMaxHealth = N::ENTITY::GET_ENTITY_MAX_HEALTH(ped, false);
    LogF("ped %lld kept for its rival (mission entity on the next owner tick)", static_cast<long long>(c.ped));
    return VD_OK;
}

int Hide(const vd_command& c) {
    shvi_entity_ref ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    Followed& f = g_followed[c.ped];
    if (!f.kept) return VD_E_FAILED;
    if (N::ENTITY::IS_ENTITY_DEAD(ped)) {
        f.hidePending = false;
        f.kept = false;
        return VD_E_FAILED;
    }
    f.hideAt = N::Vec3{c.x, c.y, c.z, 0.0f};
    f.hidePending = true;
    if (f.missionDone) HideNow(c.ped, f);  // otherwise on the owner tick that makes it a mission entity
    return VD_OK;
}

int Bring(const vd_command& c) {
    shvi_entity_ref ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    Followed& f = g_followed[c.ped];
    if (!f.kept) return VD_E_FAILED;
    if (N::ENTITY::IS_ENTITY_DEAD(ped)) return VD_E_FAILED;
    const bool wasHidden = f.hidden;
    f.hidePending = false;
    f.hidden = false;
    N::TASK::CLEAR_PED_TASKS_IMMEDIATELY(ped, false, false);
    N::ENTITY::FREEZE_ENTITY_POSITION(ped, false);
    N::ENTITY::SET_ENTITY_COORDS_NO_OFFSET(ped, N::Vec3{c.x, c.y, c.z, 0.0f}, false, false, false, 0.0f);
    N::ENTITY::SET_ENTITY_HEADING(ped, c.heading * kPi / 180.0f);  // GTA 6 works in radians
    N::ENTITY::SET_ENTITY_VISIBLE(ped, true);
    N::ENTITY::SET_ENTITY_INVINCIBLE(ped, false);
    N::PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(ped, false);
    const int base = f.baseMaxHealth > 0 ? f.baseMaxHealth : N::ENTITY::GET_ENTITY_MAX_HEALTH(ped, false);
    const int health = std::max(1, c.i0 > 0 ? base * c.i0 / 100 : base);
    N::ENTITY::SET_ENTITY_MAX_HEALTH(ped, health);
    N::ENTITY::SET_ENTITY_HEALTH(ped, health, shvi_entity_ref{}, false, false);
    if (c.i1 >= 0 && g_has.accuracy) N::PED::SET_PED_ACCURACY(ped, c.i1);
    f.lastFlagMs = g_nowMs.load();
    const N::Vec3 now = N::ENTITY::GET_ENTITY_COORDS(ped, true);
    LogF("ped %lld brought back%s (%.1f m from its mark, health %d)", static_cast<long long>(c.ped),
         wasHidden ? " from hiding" : " before it was hidden", Distance(now, N::Vec3{c.x, c.y, c.z, 0.0f}), health);
    return VD_OK;
}

// SET_ENTITY_AS_MISSION_ENTITY only works (and does not crash) on an owner tick: the game no longer cleans the ped up.
void RunKeeps() {
    bool waiting = false;
    for (const auto& [id, f] : g_followed) waiting |= f.kept && !f.missionDone;
    if (!waiting || shvi::script_owner_tick() != SHVI_OK) return;
    for (auto& [id, f] : g_followed) {
        if (!f.kept || f.missionDone || !Valid(f.ref) || !N::ENTITY::DOES_ENTITY_EXIST(f.ref)) continue;
        if (N::ENTITY::IS_ENTITY_DEAD(f.ref)) {
            f.hidePending = false;
            f.kept = false;
            continue;
        }
        N::ENTITY::SET_ENTITY_AS_MISSION_ENTITY(f.ref, true, true);
        f.missionDone = true;
        LogF("ped %lld is now a mission entity", static_cast<long long>(id));
        if (f.hidePending) HideNow(id, f);
    }
}

// In-game test: a script camera 1.5 m in front of a ped's face, at head height, for a few seconds (the probe's
// close-ups, ninth run). CREATE_CAMERA gives a camera only on an owner tick; a camera belongs to the script that made it.
struct Film {
    std::int64_t ped = 0;
    std::int32_t ms = 0;
    bool pending = false;
    bool on = false;
    std::int32_t cam = 0;
    std::int32_t toDestroy = 0;
    Clock::time_point askedAt{};
    Clock::time_point until{};
};
Film g_film;

int AskFilm(const vd_command& c) {
    if (!g_has.camera) return VD_E_UNSUPPORTED;
    shvi_entity_ref ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    if (g_film.on || g_film.pending) return VD_E_FAILED;
    g_film.ped = c.ped;
    g_film.ms = std::clamp(c.i0, 1000, 30000);
    g_film.pending = true;
    g_film.askedAt = Clock::now();
    // A badly hurt ped may lie on the ground: on its feet first (first run, 2026-12-17: the close-up at the birth
    // showed the place and not the face).
    N::TASK::CLEAR_PED_TASKS_IMMEDIATELY(ped, false, false);
    N::ENTITY::FREEZE_ENTITY_POSITION(ped, true);
    return VD_OK;
}

void EndFilm(const char* why) {
    if (g_film.on) {
        N::CAM::RENDER_SCRIPT_CAMS(false, false, 0, true, false, 0);
        g_film.toDestroy = g_film.cam;
        g_ownCameraUntil = Clock::now() + std::chrono::seconds(1);
    }
    shvi_entity_ref ped{};
    auto it = g_followed.find(g_film.ped);
    if (RefOf(g_film.ped, ped) && !(it->second.hidden || it->second.hidePending))
        N::ENTITY::FREEZE_ENTITY_POSITION(ped, false);
    LogF("test: camera off (%s)", why);
    g_film.pending = false;
    g_film.on = false;
    g_film.cam = 0;
}

void RunFilm() {
    const bool owner = (g_film.toDestroy != 0 || g_film.pending) && shvi::script_owner_tick() == SHVI_OK;
    if (g_film.toDestroy != 0 && owner) {
        N::CAM::DESTROY_CAM(g_film.toDestroy, false);
        g_film.toDestroy = 0;
    }
    if (g_film.on && Clock::now() >= g_film.until) {
        EndFilm("time up");
        return;
    }
    if (!g_film.pending) return;
    shvi_entity_ref ped{};
    if (!RefOf(g_film.ped, ped)) {
        EndFilm("the ped is gone");
        return;
    }
    if (!owner) {
        if (Clock::now() - g_film.askedAt > std::chrono::seconds(20)) EndFilm("no owner tick in 20 s");
        return;
    }
    const std::int32_t cam = N::CAM::CREATE_CAMERA(0x019286A9u, true);  // default_scripted_camera
    if (cam == 0) {
        EndFilm("CREATE_CAMERA gave no camera");
        return;
    }
    const N::Vec3 a = N::ENTITY::GET_ENTITY_COORDS(ped, true);
    const N::Vec3 fwd = N::ENTITY::GET_ENTITY_FORWARD_VECTOR(ped);
    const float len = std::sqrt(fwd.x * fwd.x + fwd.y * fwd.y);
    const float fx = len > 0.1f ? fwd.x / len : 0.0f, fy = len > 0.1f ? fwd.y / len : 1.0f;
    const N::Vec3 face{a.x, a.y, a.z + 0.65f, 0.0f};
    const N::Vec3 at{a.x + fx * 1.5f, a.y + fy * 1.5f, a.z + 0.7f, 0.0f};
    const float dx = face.x - at.x, dy = face.y - at.y, dz = face.z - at.z;
    const float yaw = std::atan2(-dx, dy), pitch = std::atan2(dz, std::sqrt(dx * dx + dy * dy));  // radians
    if (shvi::native_exists("SET_CAM_FOV")) N::CAM::SET_CAM_FOV(cam, 40.0f);
    N::CAM::SET_CAM_COORD(cam, at, false);
    N::CAM::SET_CAM_ROT(cam, N::Vec3{pitch, 0.0f, yaw, 0.0f}, 2, false);
    N::CAM::POINT_CAM_AT_COORD(cam, face);
    N::CAM::SET_CAM_ACTIVE(cam, true);
    N::CAM::RENDER_SCRIPT_CAMS(true, false, 0, true, false, 0);
    g_film.cam = cam;
    g_film.pending = false;
    g_film.on = true;
    g_film.until = Clock::now() + std::chrono::milliseconds(g_film.ms);
    g_ownCameraUntil = g_film.until + std::chrono::seconds(1);
    const N::Vec3 me = N::ENTITY::GET_ENTITY_COORDS(N::PLAYER::PLAYER_PED_ID(), true);
    LogF("test: camera %d on ped %lld's face for %d s (ped at %.1f %.1f %.1f, %.0f m from the player, forward %.2f %.2f; "
         "camera at %.1f %.1f %.1f, yaw %.0f pitch %.0f)", cam, static_cast<long long>(g_film.ped), g_film.ms / 1000, a.x,
         a.y, a.z, Distance(a, me), fx, fy, at.x, at.y, at.z, yaw * 180.0f / kPi, pitch * 180.0f / kPi);
}

int Order(const vd_command& c) {
    shvi_entity_ref ped{};
    if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
    const shvi_entity_ref player = N::PLAYER::PLAYER_PED_ID();
    switch (c.kind) {
        case VD_CMD_ATTACK:
            N::TASK::TASK_COMBAT_PED(ped, player, kCombatArg2, 0, 0, kThreatAggressive);
            return VD_OK;
        case VD_CMD_FLEE:
            if (!g_has.flee) return VD_E_UNSUPPORTED;
            N::TASK::TASK_FLEE_PED(ped, player, 0, 0);
            return VD_OK;
        case VD_CMD_RELEASE:
            if (g_has.wander) N::TASK::TASK_WANDER_STANDARD(ped, 0.0f, 0);
            else N::TASK::CLEAR_PED_TASKS_IMMEDIATELY(ped, false, false);
            return VD_OK;
        default:
            return VD_E_UNSUPPORTED;
    }
}

int Run(Job& job) {
    const vd_command& c = job.cmd;
    switch (c.kind) {
        case VD_CMD_FIND_SPAWN:
            return FindSpawn(c, job.result);
        case VD_CMD_IS_SAFE: {
            const shvi_entity_ref player = N::PLAYER::PLAYER_PED_ID();
            if (!Valid(player)) return VD_E_FAILED;
            if (g_has.sphereVisible && N::CAM::IS_SPHERE_VISIBLE(N::Vec3{c.x, c.y, c.z, 0.0f}, 1.5f))
                return VD_E_FAILED;
            return VD_OK;
        }
        case VD_CMD_SPAWN:
            return Spawn(c, job.result, true);
        case VD_CMD_SPAWN_AMBIENT:
            return Spawn(c, job.result, false);
        case VD_CMD_SET_HEALTH: {
            if (!g_has.setHealth || !g_has.maxHealth) return VD_E_UNSUPPORTED;
            shvi_entity_ref ped{};
            if (!RefOf(c.ped, ped)) return VD_E_UNKNOWN_PED;
            const int percent = std::clamp(c.i0, 0, 100);
            const int health = N::ENTITY::GET_ENTITY_MAX_HEALTH(ped, false) * percent / 100;
            N::ENTITY::SET_ENTITY_HEALTH(ped, health, N::PLAYER::PLAYER_PED_ID(), false, false);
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

// DELETE_PED only works on an owner tick (sometimes more than 20 s of waiting in game).
void RunDeletes() {
    if (g_deletes.empty() || shvi::script_owner_tick() != SHVI_OK) {
        for (auto it = g_deletes.begin(); it != g_deletes.end();) {
            if (ElapsedMs(it->since) > kDeleteGiveUpMs) {
                LogF("ped %lld: no owner tick in %lld s, removal given up", static_cast<long long>(it->id),
                     kDeleteGiveUpMs / 1000);
                it = g_deletes.erase(it);
            } else {
                ++it;
            }
        }
        return;
    }
    for (const PendingDelete& d : g_deletes) {
        shvi_entity_ref ped{};
        if (RefOf(d.id, ped)) {
            N::ENTITY::SET_ENTITY_AS_MISSION_ENTITY(ped, true, true);
            N::PED::DELETE_PED(shvi_p2u(&ped));
            LogF("ped %lld removed (%lld ms after the command)", static_cast<long long>(d.id), ElapsedMs(d.since));
        }
        Forget(d.id);
    }
    g_deletes.clear();
}

void CommandFiber(void*) {
    for (;;) {
        shvi::wait(0);
        if (g_simulated) std::this_thread::sleep_for(std::chrono::milliseconds(20));
        if (g_stop.load()) return;
        FlushLogs();
        if (shvi::api()->is_blocked()) continue;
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
        RunKeeps();
        RunFilm();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Table given to the core (called from its thread)

void HostLog(const char* text) { QueueLog(text ? text : ""); }

void HostNotify(const char* text, std::int32_t ms) {
    if (!text || !*text) return;
    QueueLog(std::string("message: ") + text);
    std::lock_guard lock(g_msgMutex);
    if (g_messages.size() >= 8) g_messages.pop_front();  // an overflowing queue keeps the most recent
    g_messages.push_back(Message{text, ms});
}

void HostSubtitle(const char* text, std::int32_t ms) {
    if (!text || !*text) return;
    QueueLog(std::string("subtitle: ") + text);
    std::lock_guard lock(g_subMutex);
    if (g_subtitles.size() >= 4) g_subtitles.pop_front();  // an old line is no longer worth saying
    g_subtitles.push_back(Subtitle{++g_subSeq, text, ms, Clock::now()});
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
    const bool done = g_jobDone.wait_for(lock, std::chrono::milliseconds(timeoutMs), [&] { return job->done || g_stop.load(); });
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

std::string g_folder;  // <plugins>/vendetta (UTF-8)
std::string g_dataDir, g_saveDir;
std::thread g_core;
std::mutex g_coreMutex;
std::condition_variable g_coreDone;
bool g_coreFinished = false;

std::string PluginFolder() {
#if defined(_WIN32)
    HMODULE module = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCWSTR>(SHVI_THIS_MODULE), &module))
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
    if (!dladdr(SHVI_THIS_MODULE, &info) || !info.dli_fname) return {};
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
        const char* reason = dlerror();  // a second call would return nullptr: read it once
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
    const std::string path = g_folder + "/" + kNativeLibrary;
    std::string error;
    void* lib = LoadNative(path, error);
    int rc = -100;
    if (!lib) {
        QueueLog("core not found: " + path + " (" + error + ")");
        HostNotify("Vendetta : Vendetta.Native introuvable (voir shvi.log)", 8000);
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
            g_coreStarted = true;
            g_coreRunning = true;
            rc = run(&host);
            g_coreRunning = false;
            QueueLogF("core stopped (code %d)", rc);
        }
        // The library stays loaded: unloading a .NET runtime is not supported.
    }
    std::lock_guard lock(g_coreMutex);
    g_coreFinished = true;
    g_coreDone.notify_all();
}

void OnKey(std::uint32_t vk, int down, void*) {
    if (down && vk == g_statusKey.load()) g_keys.fetch_or(VD_KEY_STATUS);
}

}  // namespace

extern "C" SHVI_PLUGIN_EXPORT int shvi_plugin_load(const shvi_api* a) {
    if (!shvi_api_compatible(a)) return SHVI_E_ABI_MISMATCH;
    shvi::api() = a;
    const std::uint32_t build = a->game_build();
    const char* gameName = a->game_name();
    // The ScriptHook VI simulator reports build 0.
    const bool simulated = build == 0 && gameName && std::strstr(gameName, "simulated");
    LogF("loaded: game %s, build %u, ABI %u.%u", gameName ? gameName : "?", build, a->abi_major, a->abi_minor);
    if (build != kExpectedBuild && !simulated) {
        LogF("unexpected build %u (expected %u): Vendetta stays idle", build, kExpectedBuild);
        return SHVI_OK;
    }
    g_simulated = simulated;
    const std::string baseFolder = PluginFolder();
    if (baseFolder.empty()) {
        Log("plugin folder could not be determined: Vendetta stays idle");
        return SHVI_OK;
    }
    g_folder = baseFolder + "/vendetta";
    g_dataDir = g_folder + "/data";
    g_saveDir = g_folder + "/saves";
    a->keyboard_register(OnKey, nullptr);
    int rc = a->script_register(SHVI_THIS_MODULE, WatchFiber, nullptr);
    if (rc == SHVI_OK) rc = a->script_register(SHVI_THIS_MODULE, CommandFiber, nullptr);
    if (rc != SHVI_OK) return rc;
    g_core = std::thread(CoreThread);
    return SHVI_OK;
}

extern "C" SHVI_PLUGIN_EXPORT void shvi_plugin_unload(void) {
    {
        std::lock_guard lock(g_jobMutex);
        g_stop = true;
    }
    g_jobDone.notify_all();
    if (g_core.joinable()) {
        std::unique_lock lock(g_coreMutex);
        if (g_coreDone.wait_for(lock, std::chrono::seconds(5), [] { return g_coreFinished; })) {
            lock.unlock();
            g_core.join();
        } else {
            lock.unlock();
#if defined(_WIN32)
            // Keep the module mapped so the still-running core thread never returns into unmapped memory.
            HMODULE pinned = nullptr;
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                               reinterpret_cast<LPCWSTR>(SHVI_THIS_MODULE), &pinned);
#endif
            Log("core thread did not stop in 5 s: detaching");
            g_core.detach();
        }
    }
    FlushLogs();
}
