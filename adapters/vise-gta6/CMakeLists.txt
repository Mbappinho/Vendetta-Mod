# Vendetta for GTA 6: native VISE plugin (vendetta_vise.asi) that loads the exact same NativeAOT core
# (Vendetta.Native.dll / .so, ABI 4) as adapters/gta6.
#
#   dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native     (linux-x64 for the simulator)
#   cmake -S adapters/vise-gta6 -B build/vise -A x64 -DVENDETTA_NATIVE_DIR=build/native
#   cmake --build build/vise --config Release
#   ctest --test-dir build/vise -C Release --output-on-failure
cmake_minimum_required(VERSION 3.24)
project(vendetta_vise_gta6 LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

get_filename_component(VISE_SDK_DIR "${CMAKE_CURRENT_LIST_DIR}/../../third_party/vise-sdk/include" ABSOLUTE)
get_filename_component(VENDETTA_ABI_DIR "${CMAKE_CURRENT_LIST_DIR}/../gta6/include" ABSOLUTE)
get_filename_component(VENDETTA_DATA_DIR "${CMAKE_CURRENT_LIST_DIR}/../../data" ABSOLUTE)
set(VENDETTA_NATIVE_DIR "" CACHE PATH "Folder containing published Vendetta.Native (.dll / .so)")

find_package(Threads REQUIRED)
enable_testing()

set(_plugin_out "${CMAKE_CURRENT_BINARY_DIR}/vise/plugins")

add_library(vendetta_vise MODULE src/plugin.cpp)
target_include_directories(vendetta_vise PRIVATE "${VISE_SDK_DIR}" "${VENDETTA_ABI_DIR}")
target_link_libraries(vendetta_vise PRIVATE Threads::Threads ${CMAKE_DL_LIBS})
if(MSVC)
  target_compile_options(vendetta_vise PRIVATE /utf-8 /W4)
else()
  target_compile_options(vendetta_vise PRIVATE -Wall -Wextra)
endif()
if(WIN32)
  set_target_properties(vendetta_vise PROPERTIES PREFIX "" SUFFIX ".asi"
    RUNTIME_OUTPUT_DIRECTORY "${_plugin_out}"
    LIBRARY_OUTPUT_DIRECTORY "${_plugin_out}")
  foreach(_cfg DEBUG RELEASE RELWITHDEBINFO MINSIZEREL)
    set_target_properties(vendetta_vise PROPERTIES
      RUNTIME_OUTPUT_DIRECTORY_${_cfg} "${_plugin_out}"
      LIBRARY_OUTPUT_DIRECTORY_${_cfg} "${_plugin_out}")
  endforeach()
else()
  set_target_properties(vendetta_vise PROPERTIES PREFIX "" SUFFIX ".so"
    LIBRARY_OUTPUT_DIRECTORY "${_plugin_out}")
endif()

add_executable(vise_sim tools/vise_sim.cpp)
target_include_directories(vise_sim PRIVATE "${VISE_SDK_DIR}")
target_link_libraries(vise_sim PRIVATE Threads::Threads ${CMAKE_DL_LIBS})
if(MSVC)
  target_compile_options(vise_sim PRIVATE /utf-8 /W4)
else()
  target_compile_options(vise_sim PRIVATE -Wall -Wextra)
endif()

file(GLOB _vendetta_data "${VENDETTA_DATA_DIR}/*.json")
set(_vendetta_copy
  COMMAND ${CMAKE_COMMAND} -E make_directory "$<TARGET_FILE_DIR:vendetta_vise>/vendetta/data"
  COMMAND ${CMAKE_COMMAND} -E copy_if_different ${_vendetta_data} "$<TARGET_FILE_DIR:vendetta_vise>/vendetta/data/")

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
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "${_vendetta_native}" "$<TARGET_FILE_DIR:vendetta_vise>/vendetta/")

  add_test(NAME vendetta_vise_sim
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 400 --frame-ms 50 --key 160:0x76
      --expect " 3 factions, " --expect ": slot default, 2 rivals" --expect "(2 disponibles)"
      --expect "preset normal, ")
  set_tests_properties(vendetta_vise_sim PROPERTIES RESOURCE_LOCK vendetta_vise_dir)

  add_test(NAME vendetta_vise_missing_required
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 80 --frame-ms 50
      --missing-native PED::GET_PED_NEARBY_PEDS
      --expect "natives missing (required): PED::GET_PED_NEARBY_PEDS"
      --forbid "ready: slot")
  set_tests_properties(vendetta_vise_missing_required PROPERTIES RESOURCE_LOCK vendetta_vise_dir DEPENDS vendetta_vise_sim)

  add_test(NAME vendetta_vise_missing_optional
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 250 --frame-ms 50
      --missing-native TASK::TASK_FLEE_PED
      --expect "natives missing: TASK::TASK_FLEE_PED"
      --expect ": slot default, 2 rivals")
  set_tests_properties(vendetta_vise_missing_optional PROPERTIES RESOURCE_LOCK vendetta_vise_dir DEPENDS vendetta_vise_missing_required)

  add_test(NAME vendetta_vise_online_guard
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 80 --frame-ms 50 --online
      --expect "online session detected"
      --expect "refuses to start outside single-player"
      --forbid "ready: slot")
  set_tests_properties(vendetta_vise_online_guard PROPERTIES RESOURCE_LOCK vendetta_vise_dir DEPENDS vendetta_vise_missing_optional)

  add_test(NAME vendetta_vise_crash_seed
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 80 --frame-ms 50 --simulate-crash)
  set_tests_properties(vendetta_vise_crash_seed PROPERTIES FIXTURES_SETUP vendetta_vise_crash RESOURCE_LOCK vendetta_vise_dir DEPENDS vendetta_vise_online_guard)

  add_test(NAME vendetta_vise_crash_recovery
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 100 --frame-ms 50
      --expect "crash-ring: previous session"
      --expect "did not shut down cleanly")
  set_tests_properties(vendetta_vise_crash_recovery PROPERTIES FIXTURES_REQUIRED vendetta_vise_crash RESOURCE_LOCK vendetta_vise_dir)

  add_test(NAME vendetta_vise_ingame_flag
    COMMAND ${CMAKE_COMMAND} -E touch "$<TARGET_FILE_DIR:vendetta_vise>/vendetta/test.on")
  set_tests_properties(vendetta_vise_ingame_flag PROPERTIES FIXTURES_SETUP vendetta_vise_ingame RESOURCE_LOCK vendetta_vise_dir DEPENDS vendetta_vise_crash_recovery)
  add_test(NAME vendetta_vise_ingame_sim
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 150 --frame-ms 50
      --expect "in-game test: waiting for the player to be in control")
  set_tests_properties(vendetta_vise_ingame_sim PROPERTIES FIXTURES_REQUIRED vendetta_vise_ingame RESOURCE_LOCK vendetta_vise_dir)
else()
  add_test(NAME vendetta_vise_sim
    COMMAND vise_sim $<TARGET_FILE:vendetta_vise> --frames 120 --frame-ms 50 --expect "core not found")
endif()

add_custom_target(vendetta_vise_files ALL ${_vendetta_copy} VERBATIM)
add_dependencies(vendetta_vise_files vendetta_vise)
