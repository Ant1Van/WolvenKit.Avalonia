cmake_minimum_required(VERSION 3.20)
project(WolvenKitReadOnlyCodec LANGUAGES CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_OSX_ARCHITECTURES arm64)
option(WK_ASAN "AddressSanitizer instrumentation" OFF)
find_package(Python3 REQUIRED COMPONENTS Interpreter)
get_filename_component(AUDIT_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/../.." ABSOLUTE)
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS
  "${CMAKE_CURRENT_SOURCE_DIR}/prepare_decoder.py"
  "${CMAKE_CURRENT_SOURCE_DIR}/../scripts/dependencies.py"
  "${AUDIT_ROOT}/native-audit/candidate-A/kraken.cpp"
  "${AUDIT_ROOT}/native-audit/candidate-A/kraken.h"
  "${AUDIT_ROOT}/native-audit/candidate-A/compr_util.h")
execute_process(
  COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/prepare_decoder.py" "${CMAKE_CURRENT_BINARY_DIR}/generated"
  COMMAND_ERROR_IS_FATAL ANY)
add_library(wkcodec SHARED boundary.cpp "${CMAKE_CURRENT_BINARY_DIR}/generated/decoder.cpp")
target_include_directories(wkcodec PRIVATE "${AUDIT_ROOT}/native-audit/candidate-A/simde")
target_compile_definitions(wkcodec PRIVATE SIMDE_ENABLE_NATIVE_ALIASES)
target_compile_options(wkcodec PRIVATE -fvisibility=hidden -fno-strict-aliasing)
set_target_properties(wkcodec PROPERTIES OUTPUT_NAME wkcodec)
if(WK_ASAN)
  add_compile_options(-fsanitize=address -fno-omit-frame-pointer -g)
  add_link_options(-fsanitize=address)
  target_compile_options(wkcodec PRIVATE -fsanitize=address -fno-omit-frame-pointer -g)
  target_link_options(wkcodec PRIVATE -fsanitize=address)
endif()
add_executable(boundary-tests tests/boundary_tests.cpp)
target_include_directories(boundary-tests PRIVATE .)
target_link_libraries(boundary-tests PRIVATE wkcodec)
target_compile_options(boundary-tests PRIVATE -UNDEBUG)
enable_testing()
add_test(NAME boundary COMMAND boundary-tests)

add_executable(corpus-tests tests/corpus_tests.cpp)
target_include_directories(corpus-tests PRIVATE .)
target_link_libraries(corpus-tests PRIVATE wkcodec)
target_compile_options(corpus-tests PRIVATE -UNDEBUG)
