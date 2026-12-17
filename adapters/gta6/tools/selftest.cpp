// Runs Vendetta.Native's vd_selftest: a whole playthrough on a simulated game, save and load included, in the
// code compiled to native (NativeAOT). Exit code 0 if everything passes.
//   vendetta_selftest <Vendetta.Native.dll|.so> <data folder> <temporary save folder>
#include <cstdio>
#include <string>

#if defined(_WIN32)
#  include <windows.h>
#else
#  include <dlfcn.h>
#endif

using selftest_fn = int (*)(const char*, const char*, void (*)(const char*));

static void Print(const char* line) { std::printf("vd_selftest: %s\n", line); }

int main(int argc, char** argv) {
    if (argc < 4) {
        std::fprintf(stderr, "usage: vendetta_selftest <library> <data dir> <save dir>\n");
        return 2;
    }
#if defined(_WIN32)
    HMODULE lib = LoadLibraryA(argv[1]);
    if (!lib) {
        std::fprintf(stderr, "LoadLibrary %s: %lu\n", argv[1], GetLastError());
        return 3;
    }
    auto fn = reinterpret_cast<selftest_fn>(GetProcAddress(lib, "vd_selftest"));
#else
    void* lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!lib) {
        std::fprintf(stderr, "dlopen %s: %s\n", argv[1], dlerror());
        return 3;
    }
    auto fn = reinterpret_cast<selftest_fn>(dlsym(lib, "vd_selftest"));
#endif
    if (!fn) {
        std::fprintf(stderr, "vd_selftest not found\n");
        return 4;
    }
    const int failures = fn(argv[2], argv[3], Print);
    std::printf("vd_selftest: %d failure(s)\n", failures);
    return failures == 0 ? 0 : 1;
}
