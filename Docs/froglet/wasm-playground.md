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

## Measurements (2026-11-20, machine heavily loaded: load average 35–130 on 8 cores)

| | value |
|---|---|
| One runtime, Brotli (what a page downloads) | ≈ 1.5 MiB transferred for the full site with both runtimes sharing the cache; `dotnet.native.wasm` 406 KB br, CoreLib 388 KB br, Froglet 213 KB br, Regex 95 KB br |
| Uncompressed | ≈ 4.8 MiB |
| Cold start (Chrome, runtime ready) | 0.42–0.72 s; editor + language server ready 1.0–1.4 s |
| Cold start (Node) | ≈ 0.53 s |
| Warm run of a small program | ≈ 1 ms (Node), compile 2–20 ms |
| VM throughput, interpreted wasm | 1.5–3 M instructions/s (fib(25): 1.7 s) |
| .NET AOT variant | dotnet.native.wasm 11 MB (2.4 MB br) and *slower* (fib(25): 3.3 s): not used |
| `-O2` instead of `-Oz` link | +20 KB, no speed gain: `-Oz` kept |

## Not done

- Route 2 (native C backend + `froglet-rt.c` to wasm32) was not measured.
- Froglet's IL backend refuses to run here (`RuntimeFeature.IsDynamicCodeCompiled` is false under mono's
  interpreter); trying dynamic IL interpreted by mono is the most promising speed-up.
