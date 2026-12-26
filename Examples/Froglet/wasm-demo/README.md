# WebAssembly demo: `compute fun`

A 2000-node force-directed layout, one `compute fun layout`, run in WebAssembly or, with `globalThis.frogletCompute.wasm = false`, in its JavaScript version.

```bash
frog build --target web graph.flet -o H:/lf-build/wasm-demo
cp index.html panel.mjs wat.mjs graph.flet serve.mjs H:/lf-build/wasm-demo/
node H:/lf-build/wasm-demo/serve.mjs H:/lf-build/wasm-demo 7895   # then open http://127.0.0.1:7895/
```

The WebAssembly backend needs clang on PATH (or `FROG_CLANG`). The self-hosted web writer emits a JavaScript
bytecode interpreter. With that build the page opens with 100 nodes, the JS button runs the layout, and
the unavailable WebAssembly controls are disabled. Increase the node count to 2000 to use the original size.
No speed ratio is shown when only one engine is available.

The right panel shows the WebAssembly module as WAT (`wat.mjs`, a small disassembler: no wasm2wat is needed), its
bytes, `graph.flet` and the generated `graph.js`. It reads them from the built folder, so it shows what runs.
