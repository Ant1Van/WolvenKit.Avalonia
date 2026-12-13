cmake_minimum_required(VERSION 3.20)
project(WolvenKitNativeCodec LANGUAGES CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(APPLE)
  set(CMAKE_OSX_ARCHITECTURES arm64)
endif()
option(WK_ASAN "AddressSanitizer instrumentation" OFF)
find_package(Python3 REQUIRED COMPONENTS Interpreter)
get_filename_component(AUDIT_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/../.." ABSOLUTE)
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS
  "${CMAKE_CURRENT_SOURCE_DIR}/prepare_decoder.py"
  "${CMAKE_CURRENT_SOURCE_DIR}/../scripts/dependencies.py"
  "${AUDIT_ROOT}/native-audit/candidate-A/kraken.cpp"
  "${AUDIT_ROOT}/native-audit/candidate-A/kraken.h"
  "${AUDIT_ROOT}/native-audit/candidate-A/compr_match_finder.cpp"
  "${AUDIT_ROOT}/native-audit/candidate-A/compr_util.h")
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
target_include_directories(wkcodec PRIVATE "${GEN_DIR}" "${AUDIT_ROOT}/native-audit/candidate-A/simde")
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
