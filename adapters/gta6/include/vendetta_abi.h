/*
 * Vendetta: the C interface between the ScriptHook VI plugin (vendetta.asi) and the core compiled to a
 * native library with NativeAOT (Vendetta.Native.dll). Mirrored in src/Vendetta.Native/Abi.cs; the sizes
 * are checked on both sides.
 *
 * The plugin loads the library, then calls vd_run(&host) from a thread of its own, never from a script
 * fiber. vd_run returns when host.should_stop() says 1. The core reads the game through host.snapshot()
 * and acts through host.command(): every native runs on the plugin's script fibers.
 */
#ifndef VENDETTA_ABI_H
#define VENDETTA_ABI_H

#include <stdint.h>

#define VD_ABI_VERSION 4u
#define VD_MAX_PEDS    96
#define VD_MAX_SCRIPTS 256
#define VD_MAX_KITS    256

/* vd_snapshot.flags */
#define VD_PLAYER_DEAD        0x0001u
#define VD_PLAYER_ARRESTED    0x0002u
#define VD_PLAYER_IN_VEHICLE  0x0004u
#define VD_PLAYER_IN_WATER    0x0008u
#define VD_PLAYER_IN_AIR      0x0010u
#define VD_PLAYER_INTERIOR    0x0020u
#define VD_PLAYER_RESERVED    0x0040u /* the adapter decides "masked" from the kits */
#define VD_PLAYER_SWITCHING   0x0080u
#define VD_CAMERA_SCRIPTED    0x0100u /* the gameplay camera is not rendering (cutscene) */
#define VD_SCREEN_FADED       0x0200u
#define VD_LOADING            0x0400u
#define VD_CONVERSATION       0x0800u
#define VD_PHONE              0x1000u
#define VD_PLAYER_PLAYING     0x2000u
#define VD_CLOCK_HAS_DATE     0x4000u
#define VD_KITS_READ          0x8000u

/* vd_snapshot.keys: pressed since the previous snapshot() */
#define VD_KEY_STATUS 0x01u

/* vd_ped.flags */
#define VD_PED_ALIVE     0x01u
#define VD_PED_FLEEING   0x02u
#define VD_PED_IN_COMBAT 0x04u /* in combat with the player */
#define VD_PED_DAMAGED   0x08u /* damaged by the player */
#define VD_PED_ON_SCREEN 0x10u
#define VD_PED_MISSION   0x20u /* mission entity the mod did not make */
#define VD_PED_MOD       0x40u /* made by the mod */
#define VD_PED_ARMED     0x80u

/* vd_ped.killer and vd_snapshot.killer: a ped id, VD_KILLER_PLAYER, or 0 (unknown) */
#define VD_KILLER_PLAYER (-1)

/* Status codes */
#define VD_OK              0
#define VD_QUEUED          1
#define VD_E_FAILED       (-1)
#define VD_E_TIMEOUT      (-2)
#define VD_E_STOPPING     (-3)
#define VD_E_UNKNOWN_PED  (-4)
#define VD_E_UNSUPPORTED  (-5)

/* vd_command.kind */
#define VD_CMD_FIND_SPAWN 1 /* x,y,z: near; a, b: min and max distance -> result x,y,z */
#define VD_CMD_IS_SAFE    2 /* x,y,z -> VD_OK or VD_E_FAILED */
#define VD_CMD_SPAWN      3 /* model, x,y,z, heading (degrees); i0: health %, 0 keeps; i1: accuracy, -1 keeps -> ped */
#define VD_CMD_ATTACK     4 /* ped attacks the player */
#define VD_CMD_FLEE       5 /* ped flees from the player */
#define VD_CMD_RELEASE    6 /* ped stops fighting and walks away */
#define VD_CMD_DELETE     7 /* ped is deleted on the next owner tick */
#define VD_CMD_SET_STATUS_KEY 8 /* i0: virtual-key code of the status key (gta6.json statusKey); answered at once */
/* A rival keeps the ped he was born from (his face): */
#define VD_CMD_KEEP  12 /* ped: followed for good (counts as the mod's), made a mission entity on an owner tick */
#define VD_CMD_HIDE  13 /* ped, x,y,z: kept ped moved there out of sight (frozen, invincible, invisible, no collision) */
#define VD_CMD_BRING 14 /* ped, x,y,z, heading (degrees); i0: health %, 0 keeps; i1: accuracy, -1 keeps -> VD_OK,
                           VD_E_UNKNOWN_PED when gone, VD_E_FAILED when dead */
/* In-game test (test.on) only: */
#define VD_CMD_SPAWN_AMBIENT 9  /* as VD_CMD_SPAWN, but the ped counts as the game's (no VD_PED_MOD) -> ped */
#define VD_CMD_SET_HEALTH    10 /* ped; i0: health in % of its maximum, the player as the cause (0 kills) */
#define VD_CMD_INVINCIBLE    11 /* i0: 1 makes the player invincible, 0 gives back normal damage */
#define VD_CMD_FILM          15 /* ped; i0: ms: a script camera on its face (next owner tick), the ped frozen meanwhile */

typedef struct vd_ped {
    int64_t  id;          /* the plugin's handle, never reused in a session */
    float    x, y, z;
    float    health;      /* 0..1 of its maximum */
    uint32_t model;       /* GET_ENTITY_MODEL (low 32 bits of the model key) */
    uint32_t group;       /* relationship group hash */
    uint32_t death_cause; /* once dead */
    uint32_t flags;       /* VD_PED_* */
    int64_t  killer;      /* once dead */
    uint64_t model_key;   /* the whole 64-bit model key GET_ENTITY_MODEL returns, 0 when it did not look whole */
} vd_ped;

typedef struct vd_snapshot {
    uint32_t size;        /* sizeof(vd_snapshot), set by the caller */
    uint32_t sequence;    /* +1 for every new reading of the game */
    int64_t  real_ms;     /* real ms of play since the plugin started, pauses excluded */
    int32_t  year, month, day, hour, minute; /* year and month 0 without VD_CLOCK_HAS_DATE */
    int32_t  wanted;
    float    x, y, z;     /* player */
    float    heading;     /* degrees */
    float    health;      /* 0..1 */
    uint32_t flags;       /* VD_PLAYER_*, VD_CAMERA_*, ... */
    uint32_t player_model;
    uint32_t player_weapon;
    uint32_t death_cause; /* the player's, once dead */
    uint32_t keys;        /* VD_KEY_* */
    int64_t  killer;      /* the player's killer, once dead */
    int32_t  ped_count;   /* peds the plugin follows (the array given to snapshot() gets the first ones) */
    int32_t  script_count;
    int32_t  kit_count;
    uint32_t reserved;
    uint32_t scripts[VD_MAX_SCRIPTS]; /* name hashes of the running game scripts */
    uint32_t kits[VD_MAX_KITS];       /* item kits the player has equipped */
} vd_snapshot;

typedef struct vd_command {
    int32_t  kind;
    int32_t  i0;
    int64_t  ped;
    uint64_t model;
    float    x, y, z;
    float    heading;
    float    a, b;
    int32_t  i1;
    int32_t  reserved;
} vd_command;

typedef struct vd_result {
    int32_t status;
    int32_t reserved;
    int64_t ped;
    float   x, y, z;
    float   reserved2;
} vd_result;

typedef struct vd_host {
    uint32_t    size; /* sizeof(vd_host) */
    uint32_t    abi;  /* VD_ABI_VERSION */
    const char* data_dir; /* UTF-8: factions.json, traits.json, names.json, balance.json, gta6.json */
    const char* save_dir; /* UTF-8: where the mod writes its saves */
    void    (*log)(const char* utf8);
    void    (*notify)(const char* utf8, int32_t duration_ms);
    /* Copies the latest reading; returns the number of peds written to `peds` (<= max_peds), or -1 before
       the first reading. Keys are reported once. */
    int32_t (*snapshot)(vd_snapshot* out, vd_ped* peds, int32_t max_peds);
    /* Queues an order for the script fiber. timeout_ms 0: returns VD_QUEUED at once; otherwise waits for
       the result (VD_E_TIMEOUT when it takes longer). */
    int32_t (*command)(const vd_command* cmd, vd_result* result, int32_t timeout_ms);
    int32_t (*should_stop)(void);
    /* ABI 4: a rival's line in the game's subtitles, "Name: line" (UTF-8); shown one at a time, as a message
       when the game's subtitles cannot be reached. */
    void    (*subtitle)(const char* utf8, int32_t duration_ms);
} vd_host;

typedef uint32_t (*vd_abi_version_fn)(void);
typedef int32_t (*vd_run_fn)(const vd_host* host);

#ifdef __cplusplus
static_assert(sizeof(vd_ped) == 56, "vd_ped");
static_assert(sizeof(vd_snapshot) == 2152, "vd_snapshot");
static_assert(sizeof(vd_command) == 56, "vd_command");
static_assert(sizeof(vd_result) == 32, "vd_result");
static_assert(sizeof(vd_host) == 72, "vd_host");
#endif

#endif /* VENDETTA_ABI_H */
