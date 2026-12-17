# Vendetta for GTA 6: ScriptHook VI plugin (vendetta.asi) that loads the core compiled to native code.
# By default, the ScriptHook VI v0.8.1 SDK copied into third_party/scripthook-vi. SHVI_SDK can point elsewhere.
#
#   dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native     (linux-x64 for the simulator)
#   cmake -S adapters/gta6 -B build/gta6 -A x64 -DVENDETTA_NATIVE_DIR=build/native
#   cmake --build build/gta6 --config Release
#   ctest --test-dir build/gta6 -C Release
#
# Next to the plugin, in <build>/shvi/plugins: vendetta/Vendetta.Native.dll (or .so) and vendetta/data/*.json.
cmake_minimum_required(VERSION 3.24)
project(vendetta_gta6 LANGUAGES C CXX)

if(NOT SHVI_SDK)
  set(SHVI_SDK "$ENV{SHVI_SDK}")
endif()
if(NOT SHVI_SDK)
  get_filename_component(SHVI_SDK "${CMAKE_CURRENT_LIST_DIR}/../../third_party/scripthook-vi" ABSOLUTE)
endif()
if(NOT EXISTS "${SHVI_SDK}/sdk/cmake/ShviMod.cmake")
  message(FATAL_ERROR "ScriptHook VI SDK not found in ${SHVI_SDK} (third_party/scripthook-vi or SHVI_SDK)")
endif()

set(VENDETTA_NATIVE_DIR "" CACHE PATH "Folder of the published Vendetta.Native (dotnet publish src/Vendetta.Native -r <rid>)")
get_filename_component(VENDETTA_DATA_DIR "${CMAKE_CURRENT_LIST_DIR}/../../data" ABSOLUTE)

include(${SHVI_SDK}/sdk/cmake/ShviMod.cmake)
enable_testing()
find_package(Threads REQUIRED)

# Expected texts in ASCII: on Windows, accents in a command-line argument go through the ANSI code page and
# no longer match the UTF-8 log.
if(VENDETTA_NATIVE_DIR)
  # The core starts in the simulator: data read ("data loaded: ... 3 factions"), first game snapshot received
  # ("ready: slot default"), status shown by F7, the default status key (--key, "2 disponibles" in the in-game text),
  # the public default preset ("preset normal"; recordTrace is off by default, the recording is tested in .NET).
  # "stopped" is written on unload, after the simulator has checked the log. 1200 frames: on the Windows runners
  # the core sometimes had not shown the status yet when 600 frames were over (also on commits that did not touch it).
  set(_vendetta_expect --expect " 3 factions, " --expect ": slot default, 2 rivals" --expect "(2 disponibles)"
    --expect "preset normal, ")
else()
  set(_vendetta_expect --expect "core not found")
endif()

shvi_add_mod(vendetta SOURCES src/plugin.cpp
  INCLUDES ${CMAKE_CURRENT_LIST_DIR}/include
  LIBS Threads::Threads ${CMAKE_DL_LIBS}
  SIM_ARGS --frames 1200 --frame-ms 50 --key 300:0x76 ${_vendetta_expect})

# The vendetta\ folder next to the plugin: data, and the native core if published. Copied again on every build
# (not only when the plugin changes) so that a stale core or stale data is never tested.
file(GLOB _vendetta_data "${VENDETTA_DATA_DIR}/*.json")
set(_vendetta_copy
  COMMAND ${CMAKE_COMMAND} -E make_directory "$<TARGET_FILE_DIR:vendetta>/vendetta/data"
  COMMAND ${CMAKE_COMMAND} -E copy_if_different ${_vendetta_data} "$<TARGET_FILE_DIR:vendetta>/vendetta/data/")

if(VENDETTA_NATIVE_DIR)
  if(WIN32)
    set(_vendetta_native "${VENDETTA_NATIVE_DIR}/Vendetta.Native.dll")
  else()
    set(_vendetta_native "${VENDETTA_NATIVE_DIR}/Vendetta.Native.so")
  endif()
  if(NOT EXISTS "${_vendetta_native}")
    message(FATAL_ERROR "${_vendetta_native} not found: publish src/Vendetta.Native first")
  endif()
  list(APPEND _vendetta_copy
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "${_vendetta_native}" "$<TARGET_FILE_DIR:vendetta>/vendetta/")

  # A whole playthrough (fight, rival, return, death, save, load) in the core compiled to native code.
  add_executable(vendetta_selftest tools/selftest.cpp)
  target_link_libraries(vendetta_selftest PRIVATE ${CMAKE_DL_LIBS})
  if(MSVC)
    target_compile_options(vendetta_selftest PRIVATE /utf-8)
  endif()
  add_test(NAME vendetta_selftest_clean COMMAND ${CMAKE_COMMAND} -E rm -rf "${CMAKE_BINARY_DIR}/selftest-saves")
  set_tests_properties(vendetta_selftest_clean PROPERTIES FIXTURES_SETUP vendetta_selftest_saves)
  add_test(NAME vendetta_selftest
    COMMAND vendetta_selftest "${_vendetta_native}" "${VENDETTA_DATA_DIR}" "${CMAKE_BINARY_DIR}/selftest-saves")
  set_tests_properties(vendetta_selftest PROPERTIES FIXTURES_REQUIRED vendetta_selftest_saves)

  # A test.on file next to the data starts the in-game test: the core takes it (renamed test.done) and waits for
  # the player to be in control, which never happens in the simulator. Runs after vendetta_sim, which must not
  # see the file.
  add_test(NAME vendetta_ingame_flag COMMAND ${CMAKE_COMMAND} -E touch "$<TARGET_FILE_DIR:vendetta>/vendetta/test.on")
  set_tests_properties(vendetta_ingame_flag PROPERTIES FIXTURES_SETUP vendetta_ingame DEPENDS vendetta_sim)
  add_test(NAME vendetta_ingame_sim COMMAND shvi_sim $<TARGET_FILE:vendetta> --frames 200 --frame-ms 50
    --expect "in-game test: waiting for the player to be in control")
  set_tests_properties(vendetta_ingame_sim PROPERTIES FIXTURES_REQUIRED vendetta_ingame DEPENDS vendetta_sim)
endif()

add_custom_target(vendetta_files ALL ${_vendetta_copy} VERBATIM)
add_dependencies(vendetta_files vendetta)
