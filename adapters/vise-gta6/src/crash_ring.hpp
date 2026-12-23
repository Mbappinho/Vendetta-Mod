// Memory-mapped ring buffer of recent natives, commands and lifecycle markers for post-crash diagnostics.
// Survives hard crashes or freezes so the next startup can report what ran last in vise.log.
#ifndef VENDETTA_VISE_CRASH_RING_HPP
#define VENDETTA_VISE_CRASH_RING_HPP

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <mutex>
#include <string>
#include <vector>

#if defined(_WIN32)
#  ifndef NOMINMAX
#    define NOMINMAX
#  endif
#  include <windows.h>
#else
#  include <fcntl.h>
#  include <sys/mman.h>
#  include <unistd.h>
#endif

namespace vendetta {

class CrashRing {
public:
    static constexpr std::uint32_t kMagic = 0x56444352u;  // "VDCR"
    static constexpr std::uint32_t kVersion = 1u;
    static constexpr std::uint32_t kCapacity = 63u;
    static constexpr std::size_t kFileSize = 4096u;
    static constexpr std::uint16_t kKindNative = 1u;
    static constexpr std::uint16_t kKindCommand = 2u;
    static constexpr std::uint16_t kKindLifecycle = 3u;

    struct Header {
        std::uint32_t magic;
        std::uint32_t version;
        std::uint32_t active;
        std::uint32_t seq;
        std::uint32_t capacity;
        std::uint32_t pid;
        std::uint64_t startedEpochSec;
        std::uint8_t reserved[32];
    };

    struct Entry {
        std::uint64_t hash;
        std::int64_t uptimeMs;
        std::uint32_t seq;
        std::uint16_t kind;
        std::uint16_t flags;
        char label[40];
    };

    struct Layout {
        Header header;
        Entry entries[kCapacity];
    };

    static_assert(sizeof(Header) == 64u, "CrashRing::Header must be 64 bytes");
    static_assert(sizeof(Entry) == 64u, "CrashRing::Entry must be 64 bytes");
    static_assert(sizeof(Layout) == kFileSize, "CrashRing::Layout must be 4096 bytes");

    CrashRing() = default;
    CrashRing(const CrashRing&) = delete;
    CrashRing& operator=(const CrashRing&) = delete;

    // Deliberately leaves header.active == 1 on unexpected process exit or destruction without CloseClean.
    ~CrashRing() { UnmapOnly(); }

    bool Open(const std::string& path, std::vector<std::string>& outPreviousCrashLines) {
        std::lock_guard lock(mutex_);
        UnmapOnly();
        outPreviousCrashLines.clear();

        std::error_code ec;
        const std::filesystem::path fsPath(path);
        if (fsPath.has_parent_path()) {
            std::filesystem::create_directories(fsPath.parent_path(), ec);
        }

        if (!MapFile(path)) {
            return false;
        }

        if (layout_->header.magic == kMagic && layout_->header.version == kVersion &&
            layout_->header.active == 1u && layout_->header.seq > 0u) {
            CollectPreviousCrash(outPreviousCrashLines);
        }

        std::memset(layout_, 0, sizeof(Layout));
        layout_->header.magic = kMagic;
        layout_->header.version = kVersion;
        layout_->header.active = 1u;
        layout_->header.seq = 0u;
        layout_->header.capacity = kCapacity;
        layout_->header.pid = CurrentPid();
        layout_->header.startedEpochSec = CurrentEpochSec();
        Flush();
        return true;
    }

    void Record(std::uint16_t kind, std::uint64_t hash, std::int64_t uptimeMs, const char* label,
                std::uint16_t flags = 0u) {
        std::lock_guard lock(mutex_);
        if (!layout_) return;
        const std::uint32_t nextSeq = layout_->header.seq + 1u;
        Entry& slot = layout_->entries[(nextSeq - 1u) % kCapacity];
        slot.hash = hash;
        slot.uptimeMs = uptimeMs;
        slot.seq = nextSeq;
        slot.kind = kind;
        slot.flags = flags;
        std::memset(slot.label, 0, sizeof(slot.label));
        if (label && *label) {
            std::snprintf(slot.label, sizeof(slot.label), "%s", label);
            slot.label[sizeof(slot.label) - 1u] = '\0';
        }
        layout_->header.seq = nextSeq;
    }

    void CloseClean(std::int64_t uptimeMs) {
        std::lock_guard lock(mutex_);
        if (!layout_) return;
        const std::uint32_t nextSeq = layout_->header.seq + 1u;
        Entry& slot = layout_->entries[(nextSeq - 1u) % kCapacity];
        slot.hash = 0u;
        slot.uptimeMs = uptimeMs;
        slot.seq = nextSeq;
        slot.kind = kKindLifecycle;
        slot.flags = 0u;
        std::memset(slot.label, 0, sizeof(slot.label));
        std::snprintf(slot.label, sizeof(slot.label), "shutdown");
        layout_->header.seq = nextSeq;
        layout_->header.active = 0u;
        Flush();
        UnmapOnly();
    }

private:
    static std::uint32_t CurrentPid() {
#if defined(_WIN32)
        return static_cast<std::uint32_t>(GetCurrentProcessId());
#else
        return static_cast<std::uint32_t>(getpid());
#endif
    }

    static std::uint64_t CurrentEpochSec() {
        const auto now = std::chrono::system_clock::now().time_since_epoch();
        return static_cast<std::uint64_t>(std::chrono::duration_cast<std::chrono::seconds>(now).count());
    }

    static const char* KindName(std::uint16_t kind) {
        switch (kind) {
            case kKindNative: return "native";
            case kKindCommand: return "cmd";
            case kKindLifecycle: return "life";
            default: return "other";
        }
    }

    void CollectPreviousCrash(std::vector<std::string>& out) const {
        const std::uint32_t total = layout_->header.seq;
        const std::uint32_t available = std::min<std::uint32_t>(total, kCapacity);
        const std::uint32_t show = std::min<std::uint32_t>(available, 12u);
        const std::uint32_t firstSeq = total - show + 1u;

        std::vector<std::string> lines;
        lines.reserve(show);
        for (std::uint32_t s = firstSeq; s <= total; ++s) {
            const Entry& e = layout_->entries[(s - 1u) % kCapacity];
            if (e.seq != s) continue;
            char labelBuf[sizeof(Entry::label)]{};
            std::memcpy(labelBuf, e.label, sizeof(Entry::label));
            labelBuf[sizeof(labelBuf) - 1u] = '\0';
            char buf[160];
            if (labelBuf[0] != '\0') {
                std::snprintf(buf, sizeof(buf), "crash-ring:   #%u +%lldms %s %s (0x%016llX)",
                              e.seq, static_cast<long long>(e.uptimeMs), KindName(e.kind), labelBuf,
                              static_cast<unsigned long long>(e.hash));
            } else {
                std::snprintf(buf, sizeof(buf), "crash-ring:   #%u +%lldms %s 0x%016llX",
                              e.seq, static_cast<long long>(e.uptimeMs), KindName(e.kind),
                              static_cast<unsigned long long>(e.hash));
            }
            lines.emplace_back(buf);
        }

        char head[192];
        std::snprintf(head, sizeof(head),
                      "crash-ring: previous session (pid=%u, seq=%u) did not shut down cleanly; last %u events:",
                      layout_->header.pid, total, static_cast<unsigned>(lines.size()));
        out.emplace_back(head);
        for (auto& line : lines) out.push_back(std::move(line));
    }

    bool MapFile(const std::string& path) {
#if defined(_WIN32)
        const int chars = MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, nullptr, 0);
        if (chars <= 0) return false;
        std::wstring w(static_cast<std::size_t>(chars), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, w.data(), chars);
        file_ = CreateFileW(w.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                            nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file_ == INVALID_HANDLE_VALUE) {
            file_ = nullptr;
            return false;
        }
        LARGE_INTEGER size{};
        size.QuadPart = static_cast<LONGLONG>(kFileSize);
        if (!SetFilePointerEx(file_, size, nullptr, FILE_BEGIN) || !SetEndOfFile(file_)) {
            CloseHandle(file_);
            file_ = nullptr;
            return false;
        }
        mapping_ = CreateFileMappingW(file_, nullptr, PAGE_READWRITE, 0, static_cast<DWORD>(kFileSize), nullptr);
        if (!mapping_) {
            CloseHandle(file_);
            file_ = nullptr;
            return false;
        }
        void* view = MapViewOfFile(mapping_, FILE_MAP_ALL_ACCESS, 0, 0, kFileSize);
        if (!view) {
            CloseHandle(mapping_);
            mapping_ = nullptr;
            CloseHandle(file_);
            file_ = nullptr;
            return false;
        }
        layout_ = static_cast<Layout*>(view);
        return true;
#else
        fd_ = open(path.c_str(), O_RDWR | O_CREAT, 0644);
        if (fd_ < 0) return false;
        if (ftruncate(fd_, static_cast<off_t>(kFileSize)) != 0) {
            close(fd_);
            fd_ = -1;
            return false;
        }
        void* view = mmap(nullptr, kFileSize, PROT_READ | PROT_WRITE, MAP_SHARED, fd_, 0);
        if (view == MAP_FAILED) {
            close(fd_);
            fd_ = -1;
            return false;
        }
        layout_ = static_cast<Layout*>(view);
        return true;
#endif
    }

    void Flush() {
        if (!layout_) return;
#if defined(_WIN32)
        FlushViewOfFile(layout_, kFileSize);
        if (file_) FlushFileBuffers(file_);
#else
        msync(layout_, kFileSize, MS_SYNC);
#endif
    }

    void UnmapOnly() {
        if (layout_) {
#if defined(_WIN32)
            UnmapViewOfFile(layout_);
#else
            munmap(layout_, kFileSize);
#endif
            layout_ = nullptr;
        }
#if defined(_WIN32)
        if (mapping_) {
            CloseHandle(mapping_);
            mapping_ = nullptr;
        }
        if (file_) {
            CloseHandle(file_);
            file_ = nullptr;
        }
#else
        if (fd_ >= 0) {
            close(fd_);
            fd_ = -1;
        }
#endif
    }

    std::mutex mutex_;
    Layout* layout_ = nullptr;
#if defined(_WIN32)
    HANDLE file_ = nullptr;
    HANDLE mapping_ = nullptr;
#else
    int fd_ = -1;
#endif
};

}  // namespace vendetta

#endif  // VENDETTA_VISE_CRASH_RING_HPP
