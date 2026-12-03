# Froglet in the browser (WebAssembly playground)

`Web/Froglet.Playground.Wasm` runs the Froglet compiler, the bytecode VM, the standard library and the
language server's analysis core on .NET `browser-wasm`. No Core, no FrogUI, no native code.

## Build and serve

```bash
DOTNET_ROOT=$HOME/.dotnet $HOME/.dotnet/dotnet publish Web/Froglet.Playground.Wasm -c Release
node Web/Froglet.Playground.Wasm/serve.mjs          # http://127.0.0.1:8090/
node Web/Froglet.Playground.Wasm/test/smoke.mjs     # Node: compile, run, stdin, budget, LSP, examples
node Web/Froglet.Playground.Wasm/test/browser-proof.mjs   # headless Chrome, screenshots in proof/
```

The static site is `bin/Release/net10.0/publish/wwwroot`: `index.html` (playground with Monaco + the
language server in wasm), `embed.html` (minimal exercise page), `froglet-playground.js` (the API).

## API

```js
import { loadFroglet } from "./froglet-playground.js";
const froglet = await loadFroglet();                       // starts a runtime in a worker
const { diagnostics } = await froglet.compile(source);
const r = await froglet.run(source, { stdin: "3\n4\n", timeoutMs: 3000, maxInstructions: 10_000_000 });
// r = { ok, exitCode, stdout, stderr, stdoutTruncated, diagnostics, instructions, timings, wallMs, timedOut?, stopped? }
froglet.stop();                                            // stops the run in progress (exit 130)
```

- Exit codes: 0 success, 1 compile error, 2 runtime error (FLET5001 = instruction budget), 70 playground
  failure, 124 time limit, 130 stopped. `stderr` is exactly what `FrogletCli` prints.
- Diagnostics: `{ code, message, severity, phase: compile|runtime|host, line, column, endLine, endColumn,
  start, length }`, 1-based lines/columns in UTF-16 units.
- Programs run in a Web Worker: an infinite loop never freezes the page. The VM budget (default 10 M
  instructions) stops it with a located error; `timeoutMs` (default 5 s) terminates the worker and a fresh
  one starts at once.
- `readLine()` (global, returns `String?`) reads `stdin`. It is a playground host function, not `std`.

## Packages: runnable examples (frogpkg)

```js
const froglet = await loadFroglet();
await froglet.usePackages([{ name: "json", version: "1.0.0", integrity: "sha256:…", archive: bytes }, …]);
await froglet.run('import json.{field};\nprint(field("a", "b"));');
```

`usePackages` gives every later compile, run and LSP request a project holding these packages
(`Froglet.Packages/FrogRunnableWorkspace.cs`): each archive is checked against its integrity and unpacked by the same
rules as `frog install`, into .NET's in-memory file system, under a manifest that depends on all of them; a mismatch
refuses them all. A runtime started after a stop or a time limit gets them again. The language server sees them when
the document is `file:///frogpkg/example/main.flet`. Only pure Froglet packages are accepted.

`froglet-runnable.js` (the host page's side), `froglet-code.js` (the code block that is its own editor and shows a
run's values) and `runtime.html` (the shared, invisible runtime frame) are the reusable component frogpkg uses; they
speak `froglet-embed/1` (`Docs/froglet/embed-protocol.md`, parsed by `froglet-embed.js`). `run(source, { traceValues:
true })` also answers with `values`: what each line assigned or computed (`FletValueTrace`). `test/runnable.mjs`
checks the workspace under Node with real archives; `test/embed-protocol.mjs` checks the protocol, with seeded random
messages; `test/froglet-code.mjs` the code block's lexer and editing helpers; `test/runtime-frame.mjs` the runtime
frame with a real runtime, traced runs included.

## Checking an answer (InTrain)

Append hidden test code to the learner's code, run, compare `stdout` (see `embed.html`). InTrain's check
kinds map directly: `stdout`/`stdout-contains` → `r.stdout`, `stderr`/`stderr-contains` → `r.stderr`,
`exit-code` → `r.exitCode`, `compilation` → `r.exitCode !== 1`.

InTrain **interactive sections cannot host it**: they are single files of at most 256 KB with no network,
no module scripts and no `fetch`. Froglet must be an InTrain *runtime*: the app bundles the `wwwroot`
folder and its runner calls `run()`; a course declares a language with that runtime.

## Hosting requirements

- `.wasm` served as `application/wasm`, `.js` as `text/javascript`; serve the precompressed `.br`/`.gz`
  with `Content-Encoding` (as `serve.mjs` does).
- No COOP/COEP needed: the runtime is single threaded, no `SharedArrayBuffer`.
- Same origin is simplest. Cross-origin works (blob worker shim) if `_framework/` sends CORS headers.
- The playground page loads Monaco from jsDelivr; without it, it falls back to a textarea.

## Verification

- `test/smoke.mjs` (Node, 19 checks): compile, run, stdin, runtime error, budget, LSP (initialize, diagnostics,
  completion, hover, semantic tokens), every example of the site, the exercise of `embed.html`.
- `test/browser-proof.mjs` (headless Chromium: Brave 1.99 / Chromium 157 on this machine, Chrome is used when
  installed; real clicks over CDP, 12 checks): run, compile errors underlined by the language server, runtime
  error located, completion, infinite loop stopped at 2 s with the page responsive (main-thread probes ≤ 23 ms),
  restart, light theme, 390 px width without horizontal scroll, `embed.html` 5/5. Screenshots in
  `Web/Froglet.Playground.Wasm/proof/`.
- The 52 Froglet programs of the InTrain course *Structures de données et complexité* (data structures and
  complexity) give, through the wasm
  module, exactly the standard output the desktop CLI recorded.

## Measurements (2026-11-20, after merging lilyframe/main b60e454c)

The machine was heavily loaded by parallel sessions (load average 50–130 on 8 cores): absolute times are
inflated and noisy, ratios between routes measured back to back are more reliable.

| Route 1 (.NET browser-wasm) | value |
|---|---|
| One runtime (framework + API), Brotli | **1 399 KiB** (4 422 KiB uncompressed, 1 698 KiB gzip) |
| Largest parts, Brotli | `dotnet.native.wasm` 397 KiB · CoreLib 384 KiB · Froglet 235 KiB · Regex 93 KiB · `dotnet.runtime.js` 47 KiB · playground + LSP core 42 KiB |
| Site pages, Monaco adapter, grammar | 26 KiB Brotli (Monaco itself from jsDelivr, not counted) |
| Cold load of the site (both runtimes) | 33 requests, 1.5 MiB transferred; runtime ready 0.38–0.72 s, editor + language server 0.97–1.4 s |
| Cold start in Node | 0.17–0.54 s |
| Warm run of a small program | 0.6–1.3 ms (compile 1–20 ms) |
| VM throughput | 1.5–3 M bytecode instructions/s; `fib(25)` 1.7 s |
| .NET AOT instead | `dotnet.native.wasm` 11 MB (2.4 MB Brotli) and *slower* (`fib(25)` 3.3 s): rejected |
| Link `-O2` instead of `-Oz` | +20 KB, no speed gain: `-Oz` kept |

## Route 2: the native C backend compiled to wasm32 (measured only)

`Web/FrogletWasmRoute2/compare.mjs` emits a benchmark-suite kernel through `FletCCompiler` (tool
`EmitC/`), compiles that C with `froglet-rt.c`/`froglet-rt.h` **unchanged** to wasm32 with Emscripten 6.0.4,
runs it in Node (V8) and once in headless Brave, and runs the same program through route 1. Results in
`results.json`; every route agrees on every checksum.

| Kernel | Route 1: VM in mono-wasm, µs/iteration | Route 2: C → wasm `-O2`, µs/iteration | Native C | Route 2 wasm + glue (Brotli) |
|---|---|---|---|---|
| `calls` (recursive fib) | 29,600 – 41,200 | 2.65 – 3.04 (browser 2.37) | 3.06 – 5.09 | 6.1 + 3.4 KiB |
| `nested` | 30 – 42 | 0.20 – 0.23 | 0.06 | 11.3 + 3.6 KiB |
| `record-list` | 25 – 79 | 0.0043 | 0.0036 | 9.3 + 3.6 KiB |
| `units` | 7 – 26 | 0.0012 – 0.0048 | 0.0011 | 6.2 + 3.4 KiB |

Route 2 runs 150× to 20,000× faster and weighs about 10–15 KiB per program instead of 1.4 MiB (the C
optimizer folds much of `record-list` and `units`, so those two ratios measure clang as much as Froglet). `-Oz`
saves about 10 % of size for up to 2.7× the time.

What route 2 would need before it could replace route 1 for exercises:

1. **Coverage.** The C backend emits 5 of the suite's 24 kernels; the other 19 are refused, as the suite report
   lists: no representation for strings, classes, structs, enums, closures, `Null`/optionals, `Result`, refs
   (FLETC1501), no `for … step` or `Map` (FLETC1502), the string kernels refused by the typed lowering
   (FLETC1503), checked narrowing (FLETC1508). The course's programs use classes, strings and maps throughout.
2. **Whole programs.** `CompileFunction` emits one function that returns a value; an exercise needs the module
   initializer, `print` to stdout and runtime errors with source positions.
3. **A compiler where the learner is.** The C has to be compiled after every edit: either on a server, or a
   clang built for wasm in the page (tens of MB). Route 1 compiles in the browser in milliseconds.
4. Nothing in `froglet-rt.c`/`froglet-rt.h` had to change; only the timing harness needed
   `_POSIX_C_SOURCE` for `clock_gettime` under strict C11.

Conclusion: route 1 for exercises today (complete language, compile errors and LSP in the page); route 2 is
the fast path for later, once the C backend covers the language, as an ahead-of-time target.

## Not done

- Froglet's IL backend refuses to run here (`RuntimeFeature.IsDynamicCodeCompiled` is false under mono's
  interpreter); trying dynamic IL interpreted by mono is the most promising speed-up for route 1.
- `readLine()` exists only in this host; moving it to `std` would let the CLI run the same exercises.
