# Add an optional package

## Profile a native program

Start with `frog diagnose main.flet`. Follow [native profiling](profiling.md) to add `canon.tracy-profiler` or `canon.timeline-profiler`. Use the instructions below only to keep recording existing manual zones with the previous adapter.

## Record manual Tracy zones with the legacy adapter

Start with `Examples/Froglet/tracy-local`. This is a separate profiling entry point. The application controls which work is measured. A plain project does not start a Tracy client.

The example uses a local copy of Tracy 0.14.1 (commit `30997d5ca6bb632cc10807a1da8a6d3de0aeeb3c`), a C++20 compiler and the matching `tracy-capture` program. The capture adapter needs Bash and GNU `timeout` or `gtimeout`. Use macOS or Linux. From the repository root, set `TRACY_SOURCE` to your checkout and `FROG_TRACY_CAPTURE` to the absolute path of your capture binary.

```sh
export FROG_DIAGNOSE_TOOL="$PWD/Packages/tracy/diagnose.sh"
bash Packages/tracy/build.sh "$TRACY_SOURCE" Examples/Froglet/tracy-local/native
cd Examples/Froglet/tracy-local
frog install --allow-capability ffi
frog diagnose main.flet --output build/profile --seconds 2 --stack-depth 6
cat build/profile/program.log
```

The result is `42`. Open `build/profile/capture.tracy` in the matching viewer and find the zone named `Calculate`. Check `capture.log` for the frame and zone counts. For another run choose a new output directory. Keep traces private as they may contain labels, paths and timing information.

The library calls a native client. Check its source before allowing `ffi`. Only select a trusted adapter using an absolute path. A project does not choose the executable that `frog diagnose` starts. The example uses a loopback connection with discovery disabled. A missing tool, application failure or empty capture fails the command.

## Read the events without a viewer

The separate `frog-tracy-export` converter can write `trace.json` beside the original capture. Set `FROG_TRACY_EXPORT` to the absolute path of this trusted converter before starting `frog diagnose`. When unset, the adapter only saves the binary capture and logs. A configured converter must succeed for the whole command to succeed.

To build both tools from the repository root with CMake, use the same local Tracy source directory for both. The upstream CMake projects may download their build dependencies.

```sh
cmake -S "$TRACY_SOURCE/capture" -B build/capture -DCMAKE_BUILD_TYPE=Release
cmake --build build/capture --target tracy-capture
cmake -S Tools/TracyExport -B build/convert -DTRACY_DIR="$TRACY_SOURCE" -DCMAKE_BUILD_TYPE=Release
cmake --build build/convert --target frog-tracy-export
export FROG_TRACY_CAPTURE="$PWD/build/capture/tracy-capture"
export FROG_TRACY_EXPORT="$PWD/build/convert/frog-tracy-export"
```

In `traceEvents` look for `Calculate`, `Start` and `frame`. The event duration is in microseconds. The source location of an explicit zone points to the native adapter. Use distinct labels to identify your own functions. The trace and JSON may identify the host and local account.

## Connect a different project

Copy the dependency and platform-specific `native frog_tracy` entries from the example's `project.pad`. Adjust the dependency path and build the client into your profiling project's `native` directory. Keep the release project separate.

```froglet
import tracy.{measure, mark, frame, finishCapture, waitForViewer};

if (!waitForViewer(10000)) {
    throw Error("ViewerTimeout", "No local viewer connected.");
}
measure("Calculate", fun() {
    mark("Start");
    print(6 * 7);
});
frame();
finishCapture();
```

`waitForViewer` takes milliseconds. The adapter passes `--wait` to the sample. `measure` closes the zone even when the callback throws. Call `frame` at a boundary you want to compare and `finishCapture` before a short program exits. `--seconds` limits the capture window. The application should finish on its own. `--stack-depth` accepts 0 to 62 frames. The native client limits nested zones to 128 per thread. Only explicit zones are measured. Remove the tracing import and calls from a release entry point before using [frog export](application-exports.md).

## Use MOSS and DEW independently

Start in a fresh checkout. Python assembles local source packages once. The assembled packages run through Froglet.

```sh
python3 Packages/optional/assemble.py Examples/Froglet/optional-graphics/modules
cd Examples/Froglet/optional-graphics
frog install
frog x --list
frog run main.flet --vm
frog x moss 'style note { padding: 8px }'
frog x dew Tint 'export effect Tint() { pixel { color = picture(uv) } }'
```

The example prints `true` twice. The first command from the packages produces CSS containing `padding:8px`. The second emits a Web GLSL fragment shader beginning with `#version 300 es`. Use `import lilyframe.moss.{compileCss};` for one standalone sheet and `import graphic.dew.{fragment};` for one single-pass effect. Copy just the package you need and its dependency entry. These packages share code with the existing compiler at assembly time. The built-in page and shader paths remain available for existing projects.
