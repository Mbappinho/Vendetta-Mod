# Vendored VISE SDK headers

Minimal C/C++ public ABI and GTA 6 native hash headers from [VISE](https://github.com/letilav0/VISE) **v0.9.7** (MIT License, see [LICENSE](LICENSE)).

Only the public headers needed to build `adapters/vise-gta6` (`vendetta_vise.asi`) offline and reproducibly in CI are copied here:

- `include/vise.h` — VISE public C ABI (`1.4`–`1.10`)
- `include/vise.hpp` — C++20 thin wrapper (`vise::Host`, `vise::NativeCall`, `vise::NativeHandle`, `vise::Vec3`)
- `include/vise_builtins.hpp` — built-in subtitle (`VISE::_SHOW_SUBTITLE`) and wardrobe (`VISEWRD*`) wrappers
- `include/vise_natives.hpp` — GTA 6 build 1.0.2.1 native hashes (`vise::natives::*`)
- `include/vise/game_ui.hpp` — native Game UI bridge C ABI (`vise_gameui_api_v1`)

No VISE binaries or game assets are vendored.
