// GTA VI (Xbox build, ts 1794606036): ABI 1.18 ui_texture_* through the game's own in-memory texture loader.
//
// The game decodes pictures it holds in memory (its photo gallery's) with one manager (global, 0x1478D5450):
//   request(mgr, int* slot, desc*) 0x14274DD60   4: queued in a free entry (0x108 bytes each; mgr+0x3BA0 points at
//                                                them, mgr+0x3B9C counts them). 0: none free. 1: bad description.
//                                                An entry of the same key and name: that entry's state, its slot.
//                                                The entry borrows the bytes (+0x105 = 1): the game never frees them.
//   ready(mgr, slot)  0x14274E030                entry state 9 and not being released
//   failed(mgr, slot) 0x14274E0A0                decode failed (state 6/7), or no such slot
//   handle(mgr, int* out, slot) 0x14274E110      the dictionary's store slot, 0x3FFFFF while not ready
//   release(mgr, slot) 0x14274D7F0               marks the entry; the manager frees it on its next update
// Its update (0x145372860, every frame) parses the bytes (0x14274C250: "DDS ", JPEG, PNG, or a custom decoder),
// decodes them on a job into memory of its own (entry +0xA8), then registers a dictionary in the texture store
// under desc.key holding one texture named after desc.name (0x14274E870: atStringHash of the name) and takes a
// store reference for the entry. When the key is already in the store it uses that dictionary instead
// (0x14274E750), so the backend checks the store's name map first.
// The script-download code (0x14274EA70) is the pattern the backend follows: on ready, take a store reference of
// its own (add_ref(store, slot, 2), 0x14528D8A0) and release the request. The dictionary then lives while a
// reference does; remove_ref (0x14528D980) lets go, and the manager's tracker (0x1406AE750) frees the dictionary
// once only its own reference is left.
//
// The request description (0x14274BA70 builds the default one):
//   +0x00 u64 key      the dictionary's key (MurmurHash3 x64, of the lower-cased name)
//   +0x08 16 bytes     the name as an engine string: inline when it fits (byte 15 = length | 0x80), else
//                      char* +0x08, u16 length +0x10, u16 capacity +0x12, byte 15 = 0. request copies it.
//   +0x18 const u8*    the bytes (borrowed: the entry keeps the pointer, the decode copies the pixels)
//   +0x20 u32 size     at least 16
//   +0x24 u32 1        JPEG scale divisor
//   +0x28 u8           1 (the default): a JPEG becomes BC1. 0 keeps BGRA, but with alpha 0 (it draws as nothing)
//   +0x29 u8           1: decode with the callbacks at +0x30 (not used)
// Found statically in the Xbox build, then run under VODKA with a probe script (the PR that added ui_texture_*).
#pragma once
#include "engine/ui_texture.h"

#include <excpt.h>

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <string_view>

namespace shvi::gta6::uitex {

constexpr std::uint32_t kBuild = 1794606036u;

// The manager's entry table.
constexpr std::size_t kMgrEntryCount = 0x3B9C;   // u32
constexpr std::size_t kMgrEntries = 0x3BA0;      // entry*
constexpr std::size_t kEntryStride = 0x108;
constexpr std::size_t kEntryState = 0x00;        // u32; 10 = free
constexpr std::size_t kEntryData = 0x98;         // const u8*: the request's bytes
constexpr std::uint32_t kStateFree = 10;
constexpr int kQueued = 4;
constexpr std::uint32_t kNoSlot = 0x3FFFFF;
constexpr std::uint32_t kRefKind = 2;

struct Desc {
    std::uint64_t key;
    std::uint8_t name[16];
    const std::uint8_t* data;
    std::uint32_t size;
    std::uint32_t scale;
    std::uint8_t compress;
    std::uint8_t custom;
    std::uint8_t pad[6];
    std::uint64_t decoder[2];
};
static_assert(sizeof(Desc) == 64 && offsetof(Desc, data) == 0x18 && offsetof(Desc, compress) == 0x28);

// Fills `d` for `name`. A name longer than 14 bytes points at `name` itself, which must outlive the request
// call (the game copies it).
inline void BuildDesc(Desc* d, std::uint64_t key, std::string_view name, const std::uint8_t* data,
                      std::uint32_t size) {
    std::memset(d, 0, sizeof *d);
    d->key = key;
    if (name.size() <= 14) {
        std::memcpy(d->name, name.data(), name.size());
        d->name[15] = static_cast<std::uint8_t>(name.size() | 0x80);
    } else {
        const char* p = name.data();
        const auto n = static_cast<std::uint16_t>(name.size());
        const auto cap = static_cast<std::uint16_t>(n + 1);
        std::memcpy(d->name, &p, 8);
        std::memcpy(d->name + 8, &n, 2);
        std::memcpy(d->name + 10, &cap, 2);
    }
    d->data = data;
    d->size = size;
    d->scale = 1;
    d->compress = 1;  // the game's default: a JPEG decoded to BGRA without it draws fully transparent
}

struct Functions {
    std::uintptr_t manager = 0;   // global: manager*
    std::uintptr_t storeId = 0;   // global: u32, the texture store's module id
    std::uintptr_t mapCount = 0, mapHeads = 0, mapNodes = 0;  // the texture store's name map
    int (*request)(void* mgr, std::int32_t* slot, const Desc* desc) = nullptr;
    bool (*ready)(void* mgr, std::uint32_t slot) = nullptr;
    bool (*failed)(void* mgr, std::uint32_t slot) = nullptr;
    void (*handle)(void* mgr, std::uint32_t* out, std::uint32_t slot) = nullptr;
    void (*release)(void* mgr, std::uint32_t slot) = nullptr;
    void (*addRef)(std::uint32_t store, std::uint32_t slot, std::uint32_t kind) = nullptr;
    void (*removeRef)(std::uint32_t store, std::uint32_t slot, std::uint32_t kind) = nullptr;
    bool Valid() const {
        return manager && storeId && mapCount && mapHeads && mapNodes && request && ready && failed && handle &&
               release && addRef && removeRef;
    }
};

// The texture store's name map (as 0x14274E750 reads it): heads[key % count] -> 16-byte nodes {u64 key,
// u32 slot, u32 next}. A slot of -1 or 0x3FFFFF is no dictionary.
inline bool MapHas(const Functions& f, std::uint64_t key) {
    const std::uint32_t count = *reinterpret_cast<const std::uint32_t*>(f.mapCount);
    const auto heads = *reinterpret_cast<const std::uint32_t* const*>(f.mapHeads);
    const auto nodes = *reinterpret_cast<const std::uint8_t* const*>(f.mapNodes);
    if (!count || !heads || !nodes) return false;
    std::uint32_t i = heads[key % count];
    for (int depth = 0; i != 0xFFFFFFFFu; ++depth) {
        if (depth >= 4096) return true;  // a chain that long: treat the name as taken
        const std::uint8_t* node = nodes + static_cast<std::size_t>(i) * 16;
        std::uint64_t k;
        std::uint32_t slot, next;
        std::memcpy(&k, node, 8);
        std::memcpy(&slot, node + 8, 4);
        std::memcpy(&next, node + 12, 4);
        if (k == key) return slot != 0xFFFFFFFFu && (slot & kNoSlot) != kNoSlot;
        i = next;
    }
    return false;
}

// No C++ objects in these: __try cannot share a frame with unwinding.
inline bool SehExists(const Functions* f, std::uint64_t key, bool* out) {
    __try {
        *out = MapHas(*f, key);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
inline bool SehRequest(const Functions* f, const Desc* d, std::int32_t* slot, int* status) {
    __try {
        void* mgr = *reinterpret_cast<void* const*>(f->manager);
        if (!mgr) return false;
        *status = f->request(mgr, slot, d);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
inline bool SehCheck(const Functions* f, std::uint32_t slot, bool* ready, bool* failed) {
    __try {
        void* mgr = *reinterpret_cast<void* const*>(f->manager);
        if (!mgr) return false;
        *failed = f->failed(mgr, slot);
        *ready = !*failed && f->ready(mgr, slot);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
inline bool SehKeep(const Functions* f, std::uint32_t slot, std::uint32_t* handle) {
    __try {
        void* mgr = *reinterpret_cast<void* const*>(f->manager);
        if (!mgr) return false;
        std::uint32_t h = kNoSlot;
        f->handle(mgr, &h, slot);
        if ((h & kNoSlot) == kNoSlot) return false;
        f->addRef(*reinterpret_cast<const std::uint32_t*>(f->storeId), h, kRefKind);
        f->release(mgr, slot);
        *handle = h;
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
inline bool SehRelease(const Functions* f, std::uint32_t slot) {
    __try {
        void* mgr = *reinterpret_cast<void* const*>(f->manager);
        if (mgr) f->release(mgr, slot);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
// True while entry `slot` still holds `data` (not freed, not reused).
inline bool SehReads(const Functions* f, std::uint32_t slot, const std::uint8_t* data, bool* reads) {
    __try {
        const auto* mgr = *reinterpret_cast<const std::uint8_t* const*>(f->manager);
        if (!mgr) {
            *reads = false;  // the manager is gone, and its entries with it
            return true;
        }
        std::uint32_t count;
        std::memcpy(&count, mgr + kMgrEntryCount, 4);
        const auto* entries = *reinterpret_cast<const std::uint8_t* const*>(mgr + kMgrEntries);
        if (slot >= count || !entries) {
            *reads = false;
            return true;
        }
        const std::uint8_t* e = entries + static_cast<std::size_t>(slot) * kEntryStride;
        std::uint32_t state;
        const std::uint8_t* held;
        std::memcpy(&state, e + kEntryState, 4);
        std::memcpy(&held, e + kEntryData, 8);
        *reads = state != kStateFree && held == data;
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}
inline bool SehDrop(const Functions* f, std::uint32_t handle) {
    __try {
        f->removeRef(*reinterpret_cast<const std::uint32_t*>(f->storeId), handle, kRefKind);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

class Backend final : public shvi::uitex::Backend {
public:
    explicit Backend(const Functions& f) : f_(f) {}

    bool Exists(std::uint64_t key) override {
        bool has = true;
        return !SehExists(&f_, key, &has) || has;  // unreadable: treat the name as taken
    }
    int Submit(std::uint64_t key, std::string_view name, const std::uint8_t* data, std::size_t size,
               int* slot) override {
        Desc d;
        BuildDesc(&d, key, name, data, static_cast<std::uint32_t>(size));
        std::int32_t s = -1;
        int status = 0;
        if (!SehRequest(&f_, &d, &s, &status)) return SHVI_E_FAILED;
        if (status == kQueued && s >= 0) {
            *slot = s;
            return SHVI_OK;
        }
        // 0: no free entry. 1: the description was refused. Any other status with a slot: an entry of the same key
        // and name is still there (one we released that the manager has not freed yet, or someone else's). It is
        // not ours to take: wait for it to go.
        if (status == 1) return SHVI_E_FAILED;
        return SHVI_E_NOT_READY;
    }
    shvi::uitex::Progress Check(int slot) override {
        bool ready = false, failed = false;
        if (!SehCheck(&f_, static_cast<std::uint32_t>(slot), &ready, &failed) || failed)
            return shvi::uitex::Progress::Failed;
        return ready ? shvi::uitex::Progress::Ready : shvi::uitex::Progress::Pending;
    }
    bool Keep(int slot, std::uint32_t* handle) override {
        return SehKeep(&f_, static_cast<std::uint32_t>(slot), handle);
    }
    void Cancel(int slot) override { SehRelease(&f_, static_cast<std::uint32_t>(slot)); }
    bool Reads(int slot, const std::uint8_t* data) override {
        bool reads = true;
        return !SehReads(&f_, static_cast<std::uint32_t>(slot), data, &reads) || reads;
    }
    void Drop(std::uint32_t handle) override { SehDrop(&f_, handle); }

private:
    Functions f_;
};

}  // namespace shvi::gta6::uitex
