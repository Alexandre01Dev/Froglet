# WebAssembly demo: `compute fun`

A 2000-node force-directed layout, one `compute fun layout`, run in WebAssembly or, with `globalThis.frogletCompute.wasm = false`, in its JavaScript version.

```bash
frog build --target web graph.flet -o H:/lf-build/wasm-demo
cp index.html panel.mjs wat.mjs graph.flet serve.mjs H:/lf-build/wasm-demo/
node H:/lf-build/wasm-demo/serve.mjs H:/lf-build/wasm-demo 7895   # then open http://127.0.0.1:7895/
```

The build needs clang on PATH (or `FROG_CLANG`); without it the page still works and both buttons run JS.

The right panel shows the WebAssembly module as WAT (`wat.mjs`, a small disassembler: no wasm2wat is needed), its
bytes, `graph.flet` and the generated `graph.js`. It reads them from the built folder, so it shows what runs.
