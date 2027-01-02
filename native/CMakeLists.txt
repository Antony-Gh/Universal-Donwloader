cmake_minimum_required(VERSION 3.16)
project(ud_native VERSION 1.0.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_library(ud_native SHARED
    ud_native.cpp
    ud_native.h
)

target_compile_definitions(ud_native PRIVATE UD_NATIVE_EXPORTS)
set_target_properties(ud_native PROPERTIES
    PREFIX ""
    POSITION_INDEPENDENT_CODE ON
)

if (APPLE)
    set_target_properties(ud_native PROPERTIES OUTPUT_NAME "libud_native")
elseif (UNIX)
    set_target_properties(ud_native PROPERTIES OUTPUT_NAME "libud_native")
else ()
    set_target_properties(ud_native PROPERTIES OUTPUT_NAME "ud_native")
endif ()

if (MSVC)
    target_compile_options(ud_native PRIVATE /O2 /W4)
else ()
    target_compile_options(ud_native PRIVATE -O3 -Wall -Wextra -fvisibility=hidden)
    if (WIN32)
        target_link_options(ud_native PRIVATE -static-libgcc -static-libstdc++)
    endif ()
endif ()

enable_testing()
add_executable(ud_native_tests ud_native_tests.cpp)
target_link_libraries(ud_native_tests PRIVATE ud_native)
if (NOT MSVC)
    target_compile_options(ud_native_tests PRIVATE -O2 -Wall -Wextra)
endif ()
add_test(NAME ud_native_tests COMMAND ud_native_tests)
