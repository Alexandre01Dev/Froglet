# Froglet.Js browser-visible demo

This opt-in console example demonstrates the experimental, constrained Froglet-to-JavaScript emitter described in
[`Froglet.Js`](../../Froglet.Js/README.md). It is only a small example: it is not a LillyFrame web app compiler,
a Froglet-to-DOM runtime, React support, or a new general-purpose CLI product.

## Requirements and generation

Use the .NET 10 SDK. The generator itself makes no network requests and adds no package dependencies. `dotnet run`
may invoke restore when required; restore can contact package sources configured on your machine.

From the repository root, give it an existing, empty, dedicated output directory. This macOS-friendly example
creates one with `mktemp`:

```sh
OUT="$(mktemp -d)" && \
  dotnet run --project Examples/FrogletJsDemo/FrogletJsDemo.csproj -p:UseAppHost=false -- "$OUT" && \
  python3 -m http.server 8000 --bind 127.0.0.1 --directory "$OUT"
```

The generator writes `demo.mjs` (the complete output of `FletJsCompiler.Compile` for the checked-in `demo.flet`),
`demo.html`, and `adapter.js`, and prints each path. It does not launch a browser or start a server. The server
command runs only if generation succeeds. Visit <http://127.0.0.1:8000/demo.html> in a browser and stop the
Python process with Ctrl-C when finished. Browsers commonly restrict ES-module imports from `file://` pages.
Python's standard HTTP server is for this local demonstration, not production.

Generation requires exactly one output-directory argument. The directory must already exist and be empty; any
preexisting entry, including an unrelated file, causes refusal. There is no `--force` option, and arguments
beginning with `--` are rejected. A failure during file creation or writing can leave partial demo files in the
output directory. The generator reports this and deliberately does not delete, roll back, or replace anything.
There is no atomic multi-file transaction. Use a fresh directory, for example the one returned by `mktemp -d`.

Use a dedicated, trusted directory and do not share it with concurrent writers. `FileMode.CreateNew` refuses an
already occupied output filename (including a link at that filename), but the generator does not prevent or
coordinate other changes to a shared directory. Explicit paths are not a sandbox: path components may resolve
through symbolic links. Python's server can also follow symlinks, so keep the output directory and its path
components trustworthy while serving it; do not treat loopback binding as filesystem confinement.

Click **Exécuter le script Froglet**. The browser-side `adapter.js` is hand-written JavaScript: it imports the
emitted module, calls its synchronous `run(write)` export, and appends each text chunk to the output element with
`textContent`. Froglet itself has no DOM binding here. The HTML, styling, button, and adapter are fixed, trusted
example files; Froglet output is treated as text, never markup.

Expected output:

```text
Bonjour depuis Froglet !
19 + 23 = 42
```

## API and scope

The example references `../../Froglet.Js/Froglet.Js.csproj` and calls exactly
`Froglet.Js.FletJsCompiler.Compile(string source)`. A successful result has a complete ES module in
`result.JavaScript` that exports synchronous `run(write)`; each `write` call receives one Froglet `print` line
ending in LF. On rejection `JavaScript` is `null`, `IsSuccess` is false, and `Diagnostics` contains the compiler
or subset-rejection diagnostics. The example compiles and loads its checked-in source and static templates before
it creates any output file. A diagnostic prints the full diagnostics, exits nonzero, and writes no output.

Only the subset documented exhaustively in [`Froglet.Js/README.md`](../../Froglet.Js/README.md) is supported. In
particular, the source uses untyped initialized `const` and `var` declarations, a simple top-level function,
`print`, and integer arithmetic. Interpolated strings, explicit types, loops, collections, and most other Froglet
features are not supported by this emitter. This does not claim that Froglet supports arbitrary JavaScript or
that arbitrary JavaScript is accepted as Froglet source.

Generating the example does not require Node.js. Node.js is required on `PATH` only to run the Froglet.Js
JavaScript integration/differential tests; the generated module is intended to run in a current browser with ES
module and BigInt support. The symlink test logs an explicit regular-file fallback if the OS refuses to create a
symlink; that fallback verifies `FileMode.CreateNew` against an occupied regular filename but does not verify
symlink-specific behavior in that environment.

This emitter is experimental and is not a sandbox. Do not compile or run untrusted Froglet. Even this subset can
consume excessive time, stack, or memory through deeply nested expressions or an acyclic chain of calls; there is
no VM-equivalent execution budget or general resource-limit parity. JavaScript integer values are limited to the
safe range `±(2^53−1)`, and out-of-range intermediate arithmetic fails at runtime. See the emitter README for the
full numeric, semantic, and runtime limitations.
