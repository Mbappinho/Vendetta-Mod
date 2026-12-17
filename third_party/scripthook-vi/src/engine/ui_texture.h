// PORTABLE. ABI 1.18 ui_texture_*: a plugin's picture in a texture dictionary of the game's own, so the game's UI
// (its menus, the phone, toasts, sprite natives) shows it as one of its own pictures. draw_image (ABI 1.11) draws
// over the finished frame instead.
//
//   any thread                       game thread, once per frame (Pump)                platform (Backend)
//   ui_texture_add ──> Waiting ──────> the name is free in the game's store? ─────────> Submit (the game decodes)
//                                      Decoding: ready? ───────────────────────────────> Check, Keep (hold it)
//                                      Shown                         failed ─────────> Cancel
//   ui_texture_remove / unload ──────> Drop (the game frees it once nothing shows it)
//
// The registry keeps the plugin's bytes (a copy) until the backend says the game no longer reads them, also after
// a remove or a failure: the game decodes on its own threads. The backend is called only from Pump, on the game
// thread; the C ABI functions take the registry's lock and never call the game.
#pragma once
#include "script/hash.h"

#include <shvi/shvi.h>

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <functional>
#include <memory>
#include <mutex>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace shvi::uitex {

inline constexpr std::size_t kMaxName = 63;            // bytes, a-z 0-9 _
inline constexpr std::size_t kMaxBytes = 16u << 20;    // one image file
inline constexpr std::size_t kMaxTextures = 256;       // held at once, all plugins
inline constexpr int kMaxDecoding = 4;                 // submitted at once: the game's own pictures share its slots
inline constexpr std::uint64_t kWaitMs = 10000;        // for the name (or a slot) to come free
inline constexpr std::uint64_t kDecodeMs = 30000;      // for the game to decode one picture

enum class Progress { Pending, Ready, Failed };

// The game's side, one platform each. Every call comes from Registry::Pump on the game thread.
class Backend {
public:
    virtual ~Backend() = default;
    // The game has a dictionary with this key now (its own, or one of ours it still holds).
    virtual bool Exists(std::uint64_t key) = 0;
    // Hand the game one picture to decode into dictionary `key` named `name`. SHVI_OK and *slot (the request),
    // SHVI_E_NOT_READY when it has no free request right now, or another status when it refused.
    virtual int Submit(std::uint64_t key, std::string_view name, const std::uint8_t* data, std::size_t size,
                       int* slot) = 0;
    virtual Progress Check(int slot) = 0;
    // A Ready request: hold its dictionary for the plugin (*handle) and give the request back. false if it can't.
    virtual bool Keep(int slot, std::uint32_t* handle) = 0;
    // Give back a request that is pending or failed.
    virtual void Cancel(int slot) = 0;
    // The game may still read `data` for request `slot` (true when unsure).
    virtual bool Reads(int slot, const std::uint8_t* data) = 0;
    // Let go of a dictionary Keep held. The game frees it once nothing else shows it.
    virtual void Drop(std::uint32_t handle) = 0;
};

// 1-63 bytes of a-z, 0-9 and _ : the game folds case and treats some characters specially; this keeps the
// name, its key and what a UI file writes the same.
inline bool ValidName(const char* name) {
    if (!name) return false;
    std::size_t n = 0;
    for (; name[n]; ++n) {
        const char c = name[n];
        if (n >= kMaxName || !((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
    }
    return n > 0;
}
// The dictionary's key, as the game hashes a dictionary name: MurmurHash3 x64_128 (seed 0), low 64 bits.
inline std::uint64_t DictionaryKey(std::string_view name) { return script::Mm3(name); }
// The texture's name hash inside the dictionary (atStringHash).
inline std::uint32_t TextureHash(std::string_view name) { return script::Joaat(name); }

class Registry {
public:
    using Log = std::function<void(const std::string&)>;

    void SetBackend(Backend* b) {
        std::lock_guard<std::mutex> lock(mu_);
        backend_ = b;
    }
    void SetLog(Log log) {
        std::lock_guard<std::mutex> lock(mu_);
        log_ = std::move(log);
    }
    bool Supported() const {
        std::lock_guard<std::mutex> lock(mu_);
        return backend_ != nullptr;
    }

    // ui_texture_add. Any thread: copies the bytes and queues the picture for the next Pump.
    int Add(void* owner, const char* name, const void* data, std::size_t size, std::uint64_t* key) {
        if (key) *key = 0;
        if (!ValidName(name) || !data || size < 16 || size > kMaxBytes) return SHVI_E_INVALID_ARG;
        std::lock_guard<std::mutex> lock(mu_);
        if (!backend_) return SHVI_E_UNSUPPORTED;
        std::size_t live = 0;
        for (const auto& e : entries_) {
            if (e->removed) continue;
            if (e->name == name) return SHVI_E_INVALID_ARG;  // remove it first
            ++live;
        }
        if (live >= kMaxTextures) return SHVI_E_INVALID_ARG;
        auto e = std::make_unique<Entry>();
        e->name = name;
        e->key = DictionaryKey(e->name);
        e->owner = owner;
        e->data.assign(static_cast<const std::uint8_t*>(data), static_cast<const std::uint8_t*>(data) + size);
        if (key) *key = e->key;
        entries_.push_back(std::move(e));
        return SHVI_OK;
    }

    // ui_texture_status. SHVI_OK shown, SHVI_E_NOT_READY on its way, SHVI_E_FAILED, SHVI_E_INVALID_ARG unknown.
    int Status(const char* name) const {
        if (!ValidName(name)) return SHVI_E_INVALID_ARG;
        std::lock_guard<std::mutex> lock(mu_);
        if (!backend_) return SHVI_E_UNSUPPORTED;
        for (const auto& e : entries_) {
            if (e->removed || e->name != name) continue;
            switch (e->state) {
            case State::Shown: return SHVI_OK;
            case State::Failed: return SHVI_E_FAILED;
            default: return SHVI_E_NOT_READY;
            }
        }
        return SHVI_E_INVALID_ARG;
    }

    // ui_texture_remove. Any thread; the game lets go at the next Pump.
    int Remove(const char* name) {
        if (!ValidName(name)) return SHVI_E_INVALID_ARG;
        std::lock_guard<std::mutex> lock(mu_);
        if (!backend_) return SHVI_E_UNSUPPORTED;
        for (auto& e : entries_)
            if (!e->removed && e->name == name) {
                e->removed = true;
                return SHVI_OK;
            }
        return SHVI_E_INVALID_ARG;
    }

    // module_unregister, plugin unload: every picture of `owner` goes.
    void RemoveOwner(void* owner) {
        std::lock_guard<std::mutex> lock(mu_);
        for (auto& e : entries_)
            if (e->owner == owner) e->removed = true;
    }

    // Once per frame on the game thread, while plugins run.
    void Pump(std::uint64_t nowMs) {
        std::lock_guard<std::mutex> lock(mu_);
        if (!backend_) return;
        for (std::size_t i = 0; i < stale_.size();) {
            if (backend_->Reads(stale_[i].slot, stale_[i].data.data())) {
                ++i;
                continue;
            }
            stale_.erase(stale_.begin() + static_cast<std::ptrdiff_t>(i));
        }
        int decoding = 0;
        for (const auto& e : entries_) decoding += e->state == State::Decoding && !e->removed ? 1 : 0;
        for (std::size_t i = 0; i < entries_.size();) {
            Entry& e = *entries_[i];
            if (e.removed) {
                Retire(e);
                entries_.erase(entries_.begin() + static_cast<std::ptrdiff_t>(i));
                continue;
            }
            ++i;
            if (!e.since) e.since = nowMs ? nowMs : 1;
            if (e.state == State::Waiting) {
                if (decoding >= kMaxDecoding) continue;
                if (backend_->Exists(e.key)) {
                    if (nowMs - e.since > kWaitMs) Fail(e, "the game has a dictionary of that name");
                    continue;
                }
                int slot = -1;
                const int rc = backend_->Submit(e.key, e.name, e.data.data(), e.data.size(), &slot);
                if (rc == SHVI_OK && slot >= 0) {
                    e.state = State::Decoding;
                    e.slot = slot;
                    e.since = nowMs ? nowMs : 1;
                    ++decoding;
                } else if (rc == SHVI_E_NOT_READY) {
                    if (nowMs - e.since > kWaitMs) Fail(e, "the game had no free picture request");
                } else {
                    Fail(e, "the game refused the picture");
                }
            } else if (e.state == State::Decoding) {
                const Progress p = backend_->Check(e.slot);
                if (p == Progress::Pending && nowMs - e.since <= kDecodeMs) continue;
                --decoding;
                std::uint32_t handle = 0;
                if (p == Progress::Ready && backend_->Keep(e.slot, &handle)) {
                    e.state = State::Shown;
                    e.handle = handle;
                    Stale(e);  // the request is given back: the copy goes once the game is done with it
                    Say("ui_texture: " + e.name + " is in the game's textures");
                    continue;
                }
                backend_->Cancel(e.slot);
                Stale(e);
                Fail(e, p == Progress::Pending ? "the game did not decode it in time"
                                               : "the game could not decode it (a PNG, JPEG or DDS file?)");
            }
        }
    }

    // How many copies wait for the game to stop reading them (tests).
    std::size_t StaleCount() const {
        std::lock_guard<std::mutex> lock(mu_);
        return stale_.size();
    }

private:
    enum class State { Waiting, Decoding, Shown, Failed };
    struct Entry {
        std::string name;
        std::uint64_t key = 0;
        void* owner = nullptr;
        std::vector<std::uint8_t> data;
        State state = State::Waiting;
        int slot = -1;
        std::uint32_t handle = 0;
        std::uint64_t since = 0;
        bool removed = false;
    };
    struct Copy {
        int slot;
        std::vector<std::uint8_t> data;  // moved, not copied: the game may hold this very buffer
    };

    void Say(const std::string& m) {
        if (log_) log_(m);
    }
    void Fail(Entry& e, const char* why) {
        e.state = State::Failed;
        if (e.slot < 0) std::vector<std::uint8_t>().swap(e.data);  // never handed to the game
        Say("ui_texture: " + e.name + " not shown: " + why);
    }
    void Stale(Entry& e) {
        if (e.slot >= 0 && !e.data.empty()) stale_.push_back({e.slot, std::move(e.data)});
        e.data = {};
        e.slot = -1;
    }
    void Retire(Entry& e) {
        if (e.state == State::Decoding) {
            backend_->Cancel(e.slot);
            Stale(e);
        } else if (e.state == State::Shown) {
            backend_->Drop(e.handle);
        }
    }

    mutable std::mutex mu_;
    Backend* backend_ = nullptr;
    Log log_;
    std::vector<std::unique_ptr<Entry>> entries_;
    std::vector<Copy> stale_;
};

}  // namespace shvi::uitex
