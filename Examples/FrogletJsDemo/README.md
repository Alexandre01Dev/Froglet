# Froglet.Js browser-visible demo

This opt-in console example demonstrates the experimental, constrained Froglet-to-JavaScript emitter described in
[`Froglet.Js`](../../Froglet.Js/README.md). It is only a small example: it is not a LillyFrame web app compiler,
a Froglet-to-DOM runtime, React support, or a new general-purpose CLI product.

## Generate the static demo

From the repository root, provide an explicit output directory:

```sh
dotnet run --project Examples/FrogletJsDemo/FrogletJsDemo.csproj -p:UseAppHost=false -p:NuGetAudit=false -- ./froglet-js-demo
```

The command writes `demo.mjs` (the complete output of `FletJsCompiler.Compile` for the checked-in `demo.flet`),
`demo.html`, and `adapter.js`. It prints the absolute paths it wrote. It does not launch a browser, start a server,
or make network requests. Generation requires the .NET SDK; running the browser demo has no Node, npm, or other
JavaScript package dependency.

The generator refuses to replace any of those three targets. Choose an empty output directory, or explicitly
allow replacement with:

```sh
dotnet run --project Examples/FrogletJsDemo/FrogletJsDemo.csproj -p:UseAppHost=false -p:NuGetAudit=false -- ./froglet-js-demo --force
```

It compiles the checked-in Froglet before creating the output directory or writing any files. On a diagnostic,
it prints every compiler diagnostic and exits nonzero without writing the demo outputs.

## View it in a browser

Browsers commonly restrict ES-module imports from `file://` pages. Serve only the generated directory on loopback
instead. In a second terminal:

```sh
cd ./froglet-js-demo
python3 -m http.server 8000 --bind 127.0.0.1
```

Then visit <http://127.0.0.1:8000/demo.html> in your browser. Stop the Python server with Ctrl-C when finished.
This is a temporary local demonstration server, not a production server; the command serves the current output
directory only and binds to the local machine.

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
or subset-rejection diagnostics. The example does not transform Froglet into DOM operations: the adapter is
ordinary, separately authored JavaScript.

Only the subset documented exhaustively in [`Froglet.Js/README.md`](../../Froglet.Js/README.md) is supported. In
particular, the source uses untyped initialized variables, a simple top-level function, `print`, and integer
arithmetic. Interpolated strings, explicit types, loops, collections, and most other Froglet features are not
supported by this emitter. This does not claim that Froglet supports arbitrary JavaScript or that arbitrary
JavaScript is accepted as Froglet source.

This emitter is experimental and is not a sandbox. Do not compile or run untrusted Froglet. Even this subset can
consume excessive time, stack, or memory through deeply nested expressions or an acyclic chain of calls; there is
no VM-equivalent execution budget or general resource-limit parity. JavaScript integer values are limited to the
safe range `±(2^53−1)`, and out-of-range intermediate arithmetic fails at runtime. See the emitter README for the
full numeric, semantic, and runtime limitations.
