# frog-tracy-export: a Tracy capture (.tracy) written as the black box's trace.json, for Scalpel and Perfetto
# (Docs/froglet/tracy.md). Built against Tracy's own server sources, at the release frog pins (TRACY_DIR: a checkout of
# https://github.com/wolfpld/tracy at v0.14.1, BSD 3-clause); frog diagnose builds it on first use.
cmake_minimum_required(VERSION 3.16)

if(NOT TRACY_DIR)
    message(FATAL_ERROR "TRACY_DIR: the checkout of Tracy (github.com/wolfpld/tracy, v0.14.1) to build against")
endif()

# The export walks the time lines itself and needs none of Tracy's statistics by source location: loading is faster
# without them.
set(NO_STATISTICS ON)

include(${TRACY_DIR}/cmake/version.cmake)

set(CMAKE_CXX_STANDARD 20)

project(frog-tracy-export LANGUAGES C CXX)

include(${TRACY_DIR}/cmake/config.cmake)
include(${TRACY_DIR}/cmake/vendor.cmake)
include(${TRACY_DIR}/cmake/server.cmake)

add_executable(frog-tracy-export export.cpp)
target_link_libraries(frog-tracy-export PRIVATE TracyServer)
target_include_directories(frog-tracy-export PRIVATE ${TRACY_DIR})
