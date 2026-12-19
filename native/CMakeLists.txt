cmake_minimum_required(VERSION 3.20)
project(WolvenKitNativeCodec LANGUAGES C CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
if(APPLE)
  set(CMAKE_OSX_ARCHITECTURES arm64)
endif()
option(WK_ASAN "AddressSanitizer instrumentation" OFF)
find_package(Python3 REQUIRED COMPONENTS Interpreter)
set(KRAKEN_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/kraken")
set(SIMDE_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/simde")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS
  "${CMAKE_CURRENT_SOURCE_DIR}/prepare_decoder.py"
  "${CMAKE_CURRENT_SOURCE_DIR}/../scripts/dependencies.py"
  "${KRAKEN_DIR}/SHA256SUMS.json"
  "${KRAKEN_DIR}/kraken.cpp"
  "${KRAKEN_DIR}/kraken.h"
  "${KRAKEN_DIR}/compr_match_finder.cpp"
  "${KRAKEN_DIR}/compr_util.h")
set(decoder_options)
if(WIN32)
  list(APPEND decoder_options --windows)
endif()
set(GEN_DIR "${CMAKE_CURRENT_BINARY_DIR}/generated")
execute_process(
  COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/prepare_decoder.py" "${GEN_DIR}" ${decoder_options}
  COMMAND_ERROR_IS_FATAL ANY)
set(KRAKEN_GEN_SOURCES
  "${GEN_DIR}/compress.cpp"
  "${GEN_DIR}/compr_multiarray.cpp"
  "${GEN_DIR}/compr_match_finder.cpp"
  "${GEN_DIR}/compr_leviathan.cpp"
  "${GEN_DIR}/compr_kraken.cpp"
  "${GEN_DIR}/compr_tans.cpp"
  "${GEN_DIR}/compr_entropy.cpp"
  "${GEN_DIR}/kraken.cpp")
add_library(wkcodec SHARED boundary.cpp ${KRAKEN_GEN_SOURCES})
target_include_directories(wkcodec PRIVATE "${GEN_DIR}" "${SIMDE_DIR}")
target_compile_definitions(wkcodec PRIVATE SIMDE_ENABLE_NATIVE_ALIASES)
set_target_properties(wkcodec PROPERTIES OUTPUT_NAME wkcodec)
if(WIN32)
  set_target_properties(wkcodec PROPERTIES PREFIX "" MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()
if(NOT MSVC)
  set_source_files_properties(${KRAKEN_GEN_SOURCES} PROPERTIES COMPILE_OPTIONS "-std=gnu++14")
  target_compile_options(wkcodec PRIVATE -fvisibility=hidden -fno-strict-aliasing -Wno-unused-parameter -Wno-unused-variable -Wno-unused-but-set-variable -Wno-missing-braces -Wno-deprecated-declarations)
endif()
if(WK_ASAN)
  add_compile_options(-fsanitize=address -fno-omit-frame-pointer -g)
  add_link_options(-fsanitize=address)
  target_compile_options(wkcodec PRIVATE -fsanitize=address -fno-omit-frame-pointer -g)
  target_link_options(wkcodec PRIVATE -fsanitize=address)
endif()
add_executable(boundary-tests tests/boundary_tests.cpp)
target_include_directories(boundary-tests PRIVATE .)
target_link_libraries(boundary-tests PRIVATE wkcodec)
if(MSVC)
  target_compile_options(boundary-tests PRIVATE /UNDEBUG)
else()
  target_compile_options(boundary-tests PRIVATE -UNDEBUG)
endif()

enable_testing()
add_test(NAME boundary COMMAND boundary-tests)

if(NOT WIN32)
  add_executable(corpus-tests tests/corpus_tests.cpp)
  target_include_directories(corpus-tests PRIVATE .)
  target_link_libraries(corpus-tests PRIVATE wkcodec)
  target_compile_options(corpus-tests PRIVATE -UNDEBUG)
endif()

if(CMAKE_SYSTEM_NAME STREQUAL "Linux" AND CMAKE_SYSTEM_PROCESSOR MATCHES "^(aarch64|arm64)$")
  find_library(WK_CORPUS_CRYPTO NAMES crypto libcrypto.so.3 REQUIRED)
  target_link_libraries(corpus-tests PRIVATE "${WK_CORPUS_CRYPTO}")
endif()

# Native Wwise WEM -> Ogg Vorbis converter (ww2ogg + revorb + libogg + libvorbis)
set(WWTOOLS_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/wwtools")
set(WWTOOLS_SOURCES
  wwtools_boundary.cpp
  "${WWTOOLS_DIR}/src/ww2ogg/codebook.cpp"
  "${WWTOOLS_DIR}/src/ww2ogg/crc.c"
  "${WWTOOLS_DIR}/src/ww2ogg/packed_codebooks_aoTuV_603.cpp"
  "${WWTOOLS_DIR}/src/ww2ogg/ww2ogg.cpp"
  "${WWTOOLS_DIR}/src/ww2ogg/wwriff.cpp"
  "${WWTOOLS_DIR}/src/revorb/revorb.cpp"
  "${WWTOOLS_DIR}/libogg/src/bitwise.c"
  "${WWTOOLS_DIR}/libogg/src/framing.c"
  "${WWTOOLS_DIR}/libvorbis/lib/mdct.c"
  "${WWTOOLS_DIR}/libvorbis/lib/smallft.c"
  "${WWTOOLS_DIR}/libvorbis/lib/block.c"
  "${WWTOOLS_DIR}/libvorbis/lib/envelope.c"
  "${WWTOOLS_DIR}/libvorbis/lib/window.c"
  "${WWTOOLS_DIR}/libvorbis/lib/lsp.c"
  "${WWTOOLS_DIR}/libvorbis/lib/lpc.c"
  "${WWTOOLS_DIR}/libvorbis/lib/analysis.c"
  "${WWTOOLS_DIR}/libvorbis/lib/synthesis.c"
  "${WWTOOLS_DIR}/libvorbis/lib/psy.c"
  "${WWTOOLS_DIR}/libvorbis/lib/info.c"
  "${WWTOOLS_DIR}/libvorbis/lib/floor1.c"
  "${WWTOOLS_DIR}/libvorbis/lib/floor0.c"
  "${WWTOOLS_DIR}/libvorbis/lib/res0.c"
  "${WWTOOLS_DIR}/libvorbis/lib/mapping0.c"
  "${WWTOOLS_DIR}/libvorbis/lib/registry.c"
  "${WWTOOLS_DIR}/libvorbis/lib/codebook.c"
  "${WWTOOLS_DIR}/libvorbis/lib/sharedbook.c"
  "${WWTOOLS_DIR}/libvorbis/lib/lookup.c"
  "${WWTOOLS_DIR}/libvorbis/lib/bitrate.c")
add_library(wwtools SHARED ${WWTOOLS_SOURCES})
target_include_directories(wwtools PRIVATE
  "${WWTOOLS_DIR}/include"
  "${WWTOOLS_DIR}/libogg/include"
  "${WWTOOLS_DIR}/libvorbis/include"
  "${WWTOOLS_DIR}/libvorbis/lib")
set_target_properties(wwtools PROPERTIES OUTPUT_NAME wwtools POSITION_INDEPENDENT_CODE ON)
if(WIN32)
  set_target_properties(wwtools PROPERTIES PREFIX "" MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()
if(MSVC)
  target_compile_definitions(wwtools PRIVATE _CRT_SECURE_NO_WARNINGS _CRT_SECURE_NO_DEPRECATE _CRT_NONSTDC_NO_DEPRECATE)
else()
  target_compile_options(wwtools PRIVATE -fvisibility=hidden -Wno-unused-parameter -Wno-unused-variable -Wno-unused-but-set-variable -Wno-sign-compare -Wno-deprecated-declarations -Wno-shift-negative-value -Wno-implicit-fallthrough)
endif()
if(UNIX AND NOT APPLE)
  target_link_libraries(wwtools PRIVATE m)
endif()
if(WK_ASAN)
  target_compile_options(wwtools PRIVATE -fsanitize=address -fno-omit-frame-pointer -g)
  target_link_options(wwtools PRIVATE -fsanitize=address)
endif()
