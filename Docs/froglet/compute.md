# `compute fun`: numeric functions compiled to WebAssembly in the web build

`frog build --target web` compiles Froglet to JavaScript ([web.md](web.md)). For a function that only computes
on numbers (a layout, a physics step, a hash), write `compute fun`: the web build also compiles it to
WebAssembly, and the page calls that version. The rest of the module (UI, DOM, the page runtime) stays
JavaScript.

```froglet
include std.math as math;

compute fun dist(ax: Float, ay: Float, bx: Float, by: Float): Float {
    return math.sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}

compute fun relax(xs: List<Float>, ys: List<Float>, rounds: Int): Float { ... }
```

## Syntax

Write `compute` before `fun`: `compute fun f(...)`, or `export compute fun f(...)`. `compute` is a
contextual word, like `async`: it acts only before `fun` at the top of a module. Anywhere else it is an ordinary
name, so a function or a variable called `compute` still compiles. The annotation `@compute`, on the line above
the `fun`, means exactly the same thing. The parser turns `compute fun` into that annotation, so nothing after
the parser can tell the two apart.

The compiler drops the annotation before it writes bytecode, so a module compiles to the same instructions,
constants and native ids with or without `compute`. The self-hosted compiler's sources, which do not use it, are
unaffected. `@compute` takes no argument (`FLETJS021`), and it cannot go on an async, extern or generic function.

On every other target (the VM, IL, native C, `frog build --lib`), `compute` does nothing: the function is an
ordinary function.

## The compute subset

The web build checks every `@compute` function, and each function it calls, against the subset below. A
function outside it is an error, `FLETJS020`. The error names the function, the construct at fault (with its
position), and the callee involved, if any.

| | In the subset |
|---|---|
| Parameters | `Int`, `Float`, `Bool`, `List<Float>`, `List<Int>` |
| Result | `Int`, `Float`, `Bool`, or nothing |
| Locals | `Int`, `Float`, `Bool`, and lists that alias a parameter |
| Module values | constants stored once with a literal (`const R = 150.0;`, `math.PI`), read as that literal |
| Operators | arithmetic, comparisons, `!`, `&&`, `||`, unary `-`, mixed Int and Float as Froglet widens them |
| Control flow | `if`/`else`, `while`, `for (i in a..b step s)`, `break`, `continue`, `return` |
| Lists | `xs[i]`, `xs[i] = v`, `xs[i] += v` (negative indexes count from the end), `len(xs)` |
| Calls | `std.math` (all of it), `min`, `max`, `clamp`, `Int(x)`, `Float(x)`, and any function that is itself in the subset (marked or not) |

These are out of the subset: strings, records, maps, closures, module variables other than those constants, `print`
and any other native, `try`/`throw`, `for (x in list)` (write an index loop instead), and creating a list or
changing its length (`add`, `remove`, slices).

## Semantics: the same results and the same failures

- **Int** is 64 bits in WebAssembly. Every operation is checked as the VM checks it: an overflow, a division by
  zero, `Int(x)` of a Float outside Int's range, or a range `step` of zero traps.
- **A trap is not reported by WebAssembly.** The call is run again by the function's JavaScript version, which
  fails exactly as the VM does (`FLET2003`, `FLET2002`, `FLET2501`, `FLET2009`, `FLET2505`, with the VM's
  message). A compute function has no side effect outside its lists, and the lists are only copied back after a
  call that succeeds, so running it again is safe.
- **Float** follows IEEE 754 as JavaScript does. `sqrt`, `abs`, `floor`, `ceil` and `min`/`max` are WebAssembly
  instructions. `sin`, `cos`, `tan`, `atan2`, `exp`, `log`, `log10`, `hypot`, `pow`, `round` and `%` on Floats
  are imported from the browser's `Math`: they are the same functions the JavaScript build calls, so both versions
  give the same bits. A layout run in JavaScript and in WebAssembly gives identical results (see the bench).
- An Int argument beyond 2^53 is a BigInt in the web build. The export cannot take it exactly, so that call goes
  to JavaScript. An Int result beyond 2^53 traps and runs in JavaScript as well.

## How the page calls it

The module embeds the `.wasm` file (base64, a few hundred bytes to a few KiB) and the function's JavaScript
version. When the module loads, it creates the instance synchronously. If the browser refuses (some limit large
modules on the main thread), it creates it asynchronously, and the JavaScript version serves the calls until the
instance is ready. Once the instance exists, the function's name is rebound to a guard that calls the export.
Calls from JavaScript and from other functions both go through that guard. Calls between compute functions stay
inside WebAssembly.

When WebAssembly is missing, the JavaScript version serves every call. When the build finds no clang for wasm32,
it warns (`FLETJS022`) and the module is plain JavaScript.

### The page's switch: one function, run both ways

`globalThis.frogletCompute.wasm = false` sends every compute function to its JavaScript version, which the module
keeps anyway as the fallback; `true` (the default) sends them back to WebAssembly. The guard reads the switch at
each call, so a page can flip it between two calls. To compare JavaScript with WebAssembly, write the function
once and flip the switch around the two calls: no second copy of the function in the source.

The module creates `globalThis.frogletCompute` (`{ wasm: true }`) when it loads, unless the page made it first: a
page that sets `{ wasm: false }` before importing the module starts in JavaScript. The switch is the page's, not
the program's. It adds no syntax, no native and no bytecode: Froglet code does not see it, and on every other
target there is nothing to switch. `Examples/Froglet/wasm-demo` uses it for its JS and WASM buttons.

### Lists: one copy in, one copy back if written

The web build's `List<Float>` is a JavaScript array of boxed Floats (web.md, "Float"). WebAssembly cannot read
that array, so each call copies it:

1. **In:** each list argument is written as doubles into the instance's memory. Floats are unboxed on the way.
   This copy is O(n) and happens on every call.
2. **Back:** only if the function wrote to the list (a flag in memory says so), its elements are written back.
   Unchanged elements keep their box, and the list's version is bumped as `xs[i] = v` bumps it.

The same list passed as two arguments would be two copies, so that call goes to JavaScript to keep the aliasing
exact. A function that touches each element once (a sum) pays the copy for nothing more than the loop it
replaces. A function that loops over the elements many times (a layout, n² pairs) pays it once and keeps the
gain.

## Toolchain

LLVM's own `clang` has the `wasm32` target, and `wasm-ld` comes with it. Neither wasi-sdk nor emscripten is
needed, because the code calls nothing but its imports. The build runs:

```
clang --target=wasm32 -O3 -nostdlib -ffreestanding -fno-builtin -Wl,--no-entry -Wl,--export=__heap_base
      -Wl,--strip-all -Wl,--gc-sections
```

`FROG_CLANG` names the clang to use, else the one found on `PATH`, then `C:\Program Files\LLVM\bin\clang.exe`.
The result is cached by the hash of its C text in `FROG_WASM_CACHE` (default: `<temp>/frog-wasm`).
`FROG_WASM_DUMP=1` prints each compute function's typed bytecode as the emitter reads it.

The C is generated from the same typed lowering the JavaScript and C backends use: a stack machine becomes C
variables and gotos, and clang -O3 turns them into plain code. The files are under
`Froglet.Js/Web/Wasm/`: `WasmComputeSites` finds the annotations, `WasmCEmitter` writes C,
`WasmToolchain` runs clang, and `WasmComputeBuild` writes the bridge.

## When it pays, and when it does not

The bench (`Tests/Froglet.Js.Tests/Web/bench/compute/`) compares a JavaScript and a WebAssembly copy of the same
function. Both versions give identical results.

| Bench | Node 22 JS | Node 22 wasm | Edge JS | Edge wasm |
|---|---|---|---|---|
| Force layout, 2000 nodes × 10 rounds (n² pairs, `List<Float>`) | 3150 ms | 323 ms | see below | |
| Int hash loop, 5·10⁶ iterations | 55 ms | 26 ms | | |
| 100 sums of a 10⁵ `List<Float>` (copy dominates) | 335 ms | 62 ms | | |
| 10⁶ calls of a 4-Float scalar function | 32 ms | 24 ms | | |

The gain comes from two sources: unboxed doubles in place of `$F` boxes, and native 64-bit Ints in place of the
Number/BigInt checks. The call itself costs little: V8 calls a WebAssembly export from JavaScript about as fast as
a JavaScript function.

Most of a UI's time is elsewhere. In Kassina, a profile of the web page puts all JavaScript (Froglet and its
runtime) at about 1.4 % of the time, and style, layout and paint at the rest. No pure numeric function there
exceeds 25 ms. Marking its small helpers `@compute` changes nothing measurable. `@compute` is meant for real
kernels: layout of large graphs, simulation, parsing of numeric data, image math.
