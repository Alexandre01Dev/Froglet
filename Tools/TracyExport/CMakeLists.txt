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

# Under emscripten a C++ exception is fatal unless asked for, and the converter answers a file that is not a capture
# (or one of another Tracy) by catching the reader's exception: WebAssembly's own exceptions, in every unit.
if(EMSCRIPTEN)
    add_compile_options(-fwasm-exceptions)
    add_link_options(-fwasm-exceptions)
endif()

include(${TRACY_DIR}/cmake/config.cmake)
include(${TRACY_DIR}/cmake/vendor.cmake)
include(${TRACY_DIR}/cmake/server.cmake)

add_executable(frog-tracy-export export.cpp)
target_link_libraries(frog-tracy-export PRIVATE TracyServer)
target_include_directories(frog-tracy-export PRIVATE ${TRACY_DIR})

# The same converter for a web page or node, with emscripten (emcmake cmake …): frog-tracy-export.js and .wasm.
# A module factory: createFrogTracyExport().then(m => { m.FS.writeFile("/c.tracy", bytes);
# m.callMain(["/c.tracy", "/trace.json", "--max-events", "150000"]); json = m.FS.readFile("/trace.json") }).
# Tracy's reader uses threads: in a browser the page must be cross-origin isolated (SharedArrayBuffer) and the call
# made from a worker, as Tracy's own web profiler requires (Docs/froglet/tracy.md).
if(EMSCRIPTEN)
    target_link_options(frog-tracy-export PRIVATE
        -pthread
        -sASSERTIONS=0
        -sINITIAL_MEMORY=128mb
        -sALLOW_MEMORY_GROWTH=1
        -sMAXIMUM_MEMORY=4gb
        -sSTACK_SIZE=1048576
        -sPTHREAD_POOL_SIZE=4
        -sMODULARIZE=1
        -sEXPORT_NAME=createFrogTracyExport
        -sINVOKE_RUN=0
        -sEXIT_RUNTIME=0
        -sEXPORTED_RUNTIME_METHODS=callMain,FS
        -sENVIRONMENT=web,worker,node
    )
endif()
