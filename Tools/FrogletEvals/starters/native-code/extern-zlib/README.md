# Calling a C library through extern

`zlib.flet` declares part of zlib's C API in an `extern "z"` block (constants, `ref` out-buffers, `CULong`) and wraps
it in ordinary functions; `main.flet` uses them. `project.pad` says `native z`: the libraries externs may load.
Needs the system zlib (on Linux `libz.so`, package `zlib1g-dev`).

Run: frog run main.flet

Change first: add another zlib function to the `extern "z"` block and an exported wrapper beside it.
