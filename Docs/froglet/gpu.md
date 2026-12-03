# frog.gpu: `@gpu` above a function

`use frog.gpu`, then `@gpu` above a function: its computation runs on the GPU if there is one, otherwise in parallel
on all CPU cores. The native library is frog-gpu (`~/src/frog-gpu`, C ABI `fgpu_`), loaded at run time.

```flet
use frog.gpu;

@gpu
fun boxBlur(src: List<Float32>, dst: List<Float32>, w: Int, h: Int, radius: Int) {
    for (p in 0..w * h) {                 // the parallel loop: one iteration per pixel
        var x = p % w;
        var y = p / w;
        Float32 sum = 0.0;
        var count = 0;
        for (dy in -radius..radius + 1) {
            for (dx in -radius..radius + 1) {
                sum += src[clamp(y + dy, 0, h - 1) * w + clamp(x + dx, 0, w - 1)];
                count += 1;
            }
        }
        dst[p] = sum / Float(count);
    }
}

boxBlur(image, blurred, 512, 512, 2);      // an ordinary call
```

Complete example: `Examples/Froglet/gpu/blur.flet`.

## The shape

- The body of a `@gpu` function is made of local declarations, then **one** `for (i in a..b)` loop. This loop is the
  parallel loop: every index is one iteration, and the iterations run at the same time. Nothing follows the loop.
- The function keeps the meaning of a sequential program:
  - it is called like any function;
  - the results are the same on the VM, on the CPU cores and on the GPU, up to floating-point rounding;
  - without `use frog.gpu`, the body runs as is.
- Every iteration writes its own elements. A variable declared outside the loop cannot be written inside it
  (FLET1929). Two iterations that write the same element of a list are not detected: the result is then that of one
  of them.

## The options

`@gpu(mode: "auto", minItems: 65536, workgroup: 64)`

| Option | Meaning |
|---|---|
| `mode: "auto"` | GPU above `minItems` elements: a copy to the GPU has a cost, and below that the CPU wins. After that, the per-element times measured on both tiers, transfers included, decide. |
| `mode: "gpu"` | The GPU if there is one, otherwise the CPU. |
| `mode: "cpu"` | Always the CPU fallback. |
| `mode: "required"` | The GPU, otherwise the call fails (FLET2030). |
| `minItems` | The threshold of auto mode. |
| `workgroup` | The invocations per GPU workgroup, a power of two from 1 to 1,024. |

The `FROG_GPU_MODE` variable (`auto`, `gpu`, `cpu`, `required`, `vm`) takes precedence over the annotation. `vm` makes
the VM run the original body: it is the sequential reference of the tests.

## The GPU subset

It is checked at compile time. Every rejection points at the line and names the rejected construct.

- **Allowed**:
  - `Int`, `Int32`, `UInt32`, `Float32` and `Float` parameters;
  - `Bool` parameters;
  - `List<Int | Int32 | UInt32 | Float32>` and `GpuArray` parameters;
  - numeric or boolean locals;
  - `if`, `while`, `for` over a range (constant step), `break` and `continue` in an inner loop;
  - `continue` at the level of the parallel loop, which finishes the iteration;
  - arithmetic, comparisons, `&&`, `||` and `!`;
  - `sqrt sin cos tan exp log pow abs floor ceil min max clamp`, and the conversions `Int(…)` and `Float(…)`.
- **Rejected**:

  | Code | Rejection |
  |---|---|
  | 1920 | shape, `break` or `return` at the parallel level |
  | 1921 | parameter type, including `List<Float>`: write `List<Float32>` |
  | 1922 | returned value |
  | 1923 | string |
  | 1924 | allocation (list, map, object) |
  | 1925 | call to another function, recursion |
  | 1926 | closure |
  | 1927 | `try`, `throw`, `defer`, actors, workers |
  | 1928 | input/output (`print`…) |
  | 1929 | write to a shared variable |
  | 1930 | unknown name, type or operator, read of a global |
  | 1931 | invalid `@gpu` argument |

- **Numbers**:
  - **CPU**: an `Int` keeps 64 bits and checked overflow there, as on the VM. Floats are computed in 32 bits there,
    as on the GPU.
  - **GPU**: integers are 32 bits there. An input outside these bounds moves the call to the CPU (a list, a
    parameter or the range).

## Run-time errors

The same codes as on the VM, on both tiers.

- **FLET2031**: an index outside a list. The emitted GLSL bounds-checks every access itself, Metal included.
- **FLET2002**: an integer division by zero.
- **FLET2003**: an integer overflow. On the CPU only: the GPU computes modulo 2^32.
- **FLET2030**: `mode: "required"` without a GPU.

## GpuArray: data that stays on the GPU

```flet
var pos = GpuArray(positions);      // List<Float32> → GpuArray
for (t in 0..1000) {
    step(pos, vel, 0.01);           // @gpu fun step(pos: GpuArray, vel: GpuArray, dt: Float32)
}
print(pos.get(0), pos.length);      // read back from the GPU if needed
var back = pos.toList();
pos.release();                      // releases the GPU memory
```

- A GpuArray has two copies, and only the one written last is up to date.
- The other copy is copied over only when needed: a call on the other tier, or `get`, `toList`, `set`.
- A function that receives a GpuArray has no body for the VM: a GpuArray can be indexed only inside a kernel.

## For a host

```csharp
GpuRuntime gpu = FrogGpu.Register(builder, new FrogGpuOptions
{
    OnGpuMemory = delta => FrogMemory.AccountAdd(gpuAccount, delta),           // a frog-memory account
    OnRun = (name, tier, items, time) => blackBox.Record(name, tier, time),   // the black box
});
```

- **The native library**: `FROG_GPU_LIBRARY` gives the path of `frog_gpu`. Otherwise, the ordinary .NET search
  applies.
- **The software GPU**: lavapipe and WARP are refused by default, because they are slower than the CPU fallback.
  `AllowSoftwareGpu` accepts them, for the tests.
- **Chunking**: frog-gpu splits every computation into submissions of about 100 ms. Windows resets a GPU that is
  stuck for about 2 s.

## How it is built

- **The handler.** The package declares `@gpu` with a handler. The core can now hand a function to a handler
  (`IFletFunctionLoweringHandler`). The `frog.gpu` handler does two things:
  - it translates the function into a typed IR, or returns the diagnostics;
  - it rewrites the body as `if (frogGpuRun("<options>", "<source>", args…)) { return }`, followed by the original
    body.
- **The native `gpu` module.** It re-parses the kernel source once, and draws two things from the same IR:
  - a .NET delegate, run by `Parallel.For`: it is the CPU fallback;
  - GLSL 450, which frog-gpu compiles to SPIR-V, and to MSL or HLSL outside Vulkan.
- **The tests.** `Tests/Froglet.Gpu.Tests` compares the VM, typed IL, the CPU and the GPU (lavapipe on the Linux VM).
