# canon.tracy-profiler

This optional native library subscribes to Froglet profiler events for the main thread. Once the package is installed, select it explicitly.

```sh
frog diagnose main.flet --profiler tracy --seconds 5 --stack-depth 6
```

The subscriber starts the Tracy client in the instrumented child, records a zone for each function it sees and launches the two adjacent tools using their absolute paths. The capture uses an ephemeral IPv4 loopback port with broadcasting, code transfer, system tracing and sampling disabled. The program itself needs no source changes.

Look for `capture.tracy` and `trace.json` in the selected profiler’s report directory. Open the capture with Tracy 0.14.1. In the JSON file, inspect `traceEvents` for individual calls and `summary.zones` for aggregated times. The profiler receives function names and IDs. File and line details are unavailable in version 1 of the event interface. The capture and JSON contain local machine information, so keep them private.

The capture window starts after connection. If it expires before the program exits, zones that were still open may be truncated. Increase `--seconds` to cover the full run. A missing helper, connection timeout, empty capture, unbalanced event sequence or failed conversion causes a nonzero profiler status. Check `capture.log` and `convert.log` for details.

## Build the local subscriber

Use a C++20 compiler and a local checkout of Tracy 0.14.1. Supply the matching executables for the current host and a fresh destination directory. The script runs offline.

```sh
bash Packages/canon/tracy-profiler/build.sh \
    "$TRACY_SOURCE" "$TRACY_CAPTURE" "$FROG_TRACY_EXPORT" "$DESTINATION"
```

The result contains `libprofiler.dylib` on macOS or `libprofiler.so` on Linux, `tracy-capture` and `frog-tracy-export`. Keep these three files together with executable permissions. Only use native packages and tools you trust.
