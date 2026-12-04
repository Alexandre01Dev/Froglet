# Mutation testing of Froglet.Gpu

Tool: Stryker.NET 5.2.0 on `Froglet.Gpu` (every `.cs` file), with the tests of `Tests/Froglet.Gpu.Tests`, on the Linux
VM (lavapipe, `FROG_GPU_REQUIRE=1`, so every GPU test really runs on the GPU path). Configuration: per-test coverage,
concurrency 4.

```bash
cd Froglet.Gpu   # stryker-config.json is there
FROG_GPU_LIBRARY=<frog-gpu build>/libfrog_gpu.so FROG_GPU_REQUIRE=1 dotnet stryker --config-file stryker-config.json
```

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile are not
counted.

| Pass | Killed | Timeout | Survived | Not covered | Score |
|---|---|---|---|---|---|
| 1 (c39e5f1, before this work) | 613 | 3 | 368 | 314 | 47.5 % |
| 2 (rejections, every operator on three tiers, runtime) | 1064 | 15 | 176 | 62 | 81.8 % |
| 3 (examples, edges, tier choice, buffers) | 1163 | 3 | 99 | 50 | 88.7 % |
| 4 (module contract, GpuArray across tiers) | 1193 | 4 | 72 | 46 | **91.0 %** |

## Defects the new tests found (all fixed)

- `List<UInt32>` came back from a call read as signed (4294967294 as -2), and `List<Int32>` as unsigned: the CLR lets
  a `uint[]` pass a test for `int[]` and the reverse. `CopyBack` now switches on the exact element type.
- An `Int` constant between 2^31 and 2^32 was allowed on the GPU, where the GLSL saturates it.
- The subset accepted `Int32(…)`, `UInt32(…)` and `Float32(…)` and recommended them in its messages; Froglet only has
  `Int(…)` and `Float(…)`, so such a kernel never compiled on the VM.
- `Int(x)` of NaN or an infinity failed on the CPU tier with FLET2003; the VM says FLET2009. Now the same.
- A local with a non-ASCII letter (`déjà`) made the GLSL fail (GLSL names are ASCII).
- In `required` mode, a GPU failure escaped the native call instead of becoming FLET2030.
- Dead code no Froglet program can reach was removed (`gpu.`-qualified calls, `Unit`, `await`, `FloatRem`, …).

Found on the way, in Froglet itself and not fixed here: typed IL gives native methods no object runtime
(`IlDynamicOperations.InvokeNative`), so `GpuArray.toList()` fails there. `GpuExampleTests` accepts that one failure
with its exact message.

## About "not covered"

The `@gpu` handler and the translator run at compile time. Stryker's per-test coverage does not always attribute that
code to the test that compiled it: a mutant can be reported "not covered" although a test kills it. The one such
mutant left (`GpuKernelHandler.cs:34`) was applied by hand: two tests fail.

## The remaining mutants, one by one

Classes: **equivalent** (the behaviour cannot change), **unreachable** (no Froglet program gets there),
**needs a GPU failure** (a device loss or a refused pipeline, which .NET cannot provoke on a working device; the C
library's `fgpu_tdr` checks a real device loss), **not reachable in-process** (code that runs once per process, before
Stryker switches mutants on), **unobservable** (a handle or a debug label: memory only), **hardware only**, and the
boundaries that need billions of elements.

| Where | Status | Mutation | Class | Why it stays |
|---|---|---|---|---|
| FrogGpu.cs:25 | not run | String mutation: `""` | unreachable | The manifest is embedded in the assembly at build time; it cannot be missing. |
| FrogGpu.cs:37 | not run | Statement mutation: `;` | unreachable | The embedded manifest is valid (every test registers the package); this throw cannot run. |
| FrogGpu.cs:37 | not run | String mutation: `""` | unreachable | The embedded manifest is valid (every test registers the package); this throw cannot run. |
| FrogGpu.cs:38 | not run | String mutation: `""` | unreachable | Same: only reached with an invalid manifest. |
| GpuFletModule.cs:333 | survived | Linq method mutation (Min() to Max()): `Math.Max` | equivalent | The array was made from the list during the call: both have the same length. |
| GpuKernelHandler.cs:27 | not run | Statement mutation: `;` | unreachable | Froglet itself refuses @gpu above anything but a function (FLET1713, its own message) before the handler runs. |
| GpuKernelHandler.cs:27 | not run | String mutation: `""` | unreachable | Froglet itself refuses @gpu above anything but a function (FLET1713, its own message) before the handler runs. |
| GpuKernelHandler.cs:27 | not run | String mutation: `""` | unreachable | Froglet itself refuses @gpu above anything but a function (FLET1713, its own message) before the handler runs. |
| GpuKernelHandler.cs:34 | not run | String mutation: `""` | killed by hand | Reported without coverage: the handler runs at compile time, where Stryker's per-test coverage does not see it. Applied by hand, it makes AnnotationModeIsUsed(gpu) and (required) fail. |
| GpuKernelHandler.cs:42 | survived | Boolean mutation: `true` | equivalent | The diagnostic reported just before already fails the compilation; going on to the rewrite changes nothing. |
| GpuKernelHandler.cs:46 | not run | Statement mutation: `;` | unreachable | Froglet refuses a negative annotation literal first (FLET1714 "must be a literal of type Int"). |
| GpuKernelHandler.cs:46 | not run | String mutation: `""` | unreachable | Froglet refuses a negative annotation literal first (FLET1714 "must be a literal of type Int"). |
| GpuKernelHandler.cs:46 | not run | String mutation: `""` | unreachable | Froglet refuses a negative annotation literal first (FLET1714 "must be a literal of type Int"). |
| GpuKernelHandler.cs:47 | not run | Boolean mutation: `true` | equivalent | The diagnostic reported just before already fails the compilation; going on to the rewrite changes nothing. |
| GpuKernelHandler.cs:53 | survived | Boolean mutation: `true` | equivalent | The diagnostic reported just before already fails the compilation; going on to the rewrite changes nothing. |
| CpuKernel.cs:52 | survived | Conditional (false) mutation: `(false?maxDegree :Environment.ProcessorCount)` | equivalent | The number of parallel workers changes the speed only; every index runs once either way. |
| CpuKernel.cs:52 | survived | Equality mutation: `maxDegree < 0` | equivalent | The number of parallel workers changes the speed only; every index runs once either way. |
| CpuKernel.cs:53 | survived | Linq method mutation (Min() to Max()): `Math.Max` | equivalent | Chunking: the speed only (the last chunk is clamped). |
| CpuKernel.cs:54 | survived | Arithmetic mutation: `(count + chunks - 1) * chunks` | equivalent | Chunk size: `to` is clamped to `count`, so every index still runs once. |
| CpuKernel.cs:54 | survived | Arithmetic mutation: `count + chunks + 1` | equivalent | Chunk size: `to` is clamped to `count`, so every index still runs once. |
| CpuKernel.cs:62 | survived | Equality mutation: `from <= to` | equivalent | An empty chunk (from == to) runs no iteration. |
| CpuKernel.cs:66 | survived | Equality mutation: `aggregate.InnerExceptions.Count >= 0` | equivalent | An AggregateException always holds at least one. |
| CpuKernel.cs:108 | survived | String mutation: `""` | equivalent | "R" and the default format both give the shortest round-trip text of a float in .NET. |
| CpuKernel.cs:124 | survived | String mutation: `""` | equivalent | The name of an expression-tree node: a debugging label, never read. |
| CpuKernel.cs:172 | survived | Statement mutation: `;` | equivalent | The body lambda declares the same variables again in its own block; reusing the range lambda's ParameterExpressions is legal. |
| CpuKernel.cs:173 | survived | Statement mutation: `;` | equivalent | Same, for the list variables. |
| CpuKernel.cs:174 | survived | String mutation: `""` | equivalent | The name of an expression-tree node: a debugging label, never read. |
| CpuKernel.cs:175 | survived | String mutation: `""` | equivalent | The name of an expression-tree node: a debugging label, never read. |
| CpuKernel.cs:176 | survived | String mutation: `""` | equivalent | The name of an expression-tree node: a debugging label, never read. |
| CpuKernel.cs:177 | survived | String mutation: `""` | equivalent | Same: an expression-tree variable name. |
| CpuKernel.cs:180 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:181 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:195 | survived | Linq method mutation (Append() to Prepend()): `_locals.Values.Concat(_arrays.Values).Prepend` | equivalent | The order of a block's variable declarations does not matter. |
| CpuKernel.cs:203 | survived | Conditional (false) mutation: `(false?Expression.Empty() :Expression.Block(typeof(void), li` | equivalent | An empty void block and Expression.Empty() compile to the same nothing. |
| CpuKernel.cs:225 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:226 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:235 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:236 | survived | String mutation: `""` | equivalent | Same: an expression-tree label name. |
| CpuKernel.cs:238 | survived | String mutation: `""` | equivalent | Same: an expression-tree variable name. |
| CpuKernel.cs:243 | survived | Equality mutation: `step >= 0` | equivalent | A step of 0 is refused by the translator. |
| CpuKernel.cs:301 | survived | Conditional (false) mutation: `(false?Expression.Negate(Expr(u.Operand)) :Expression.Negate` | equivalent | NegateChecked on a float is the plain negation: floats never overflow. |
| CpuKernel.cs:318 | survived | Conditional (false) mutation: `(false?Expression.Convert(value, target) :Expression.Convert` | equivalent | ConvertChecked to a float never throws: every integer converts. |
| CpuKernel.cs:327 | survived | Conditional (false) mutation: `(false?Expression.Add(l, r) :Expression.AddChecked(l, r))` | equivalent | AddChecked on floats does not check. |
| CpuKernel.cs:328 | survived | Conditional (false) mutation: `(false?Expression.Subtract(l, r) :Expression.SubtractChecked` | equivalent | Same, for subtraction. |
| CpuKernel.cs:329 | survived | Conditional (false) mutation: `(false?Expression.Multiply(l, r) :Expression.MultiplyChecked` | equivalent | Same, for multiplication. |
| GlslEmitter.cs:260 | not run | String mutation: `""` | unreachable | A NaN constant: Froglet has no NaN literal, and the translator folds only negation, never a division. |
| GlslEmitter.cs:262 | survived | Equality mutation: `f >= 0` | equivalent | An infinite float is never 0. |
| GlslEmitter.cs:263 | survived | String mutation: `""` | equivalent | "R" and the default format give the same text. |
| GlslEmitter.cs:272 | survived | Equality mutation: `<= int.MinValue` | equivalent | At exactly int.MinValue both branches print int(0x80000000). |
| GlslEmitter.cs:273 | survived | Equality mutation: `v <= 0` | equivalent | Only values outside the 32-bit range get here: never 0. |
| KernelModel.cs:31 | survived | Conditional (false) mutation: `(false?"GpuArray" :IsList ? $"List<{Scalar}>" : Scalar.ToStr` | unreachable | A list or GpuArray type never reaches a message: a bare list name is refused before any type is printed. |
| KernelModel.cs:31 | not run | String mutation: `""` | unreachable | A list or GpuArray type never reaches a message: a bare list name is refused before any type is printed. |
| KernelModel.cs:31 | survived | Conditional (false) mutation: `(false?$"List<{Scalar}>" :Scalar.ToString())` | unreachable | A list or GpuArray type never reaches a message: a bare list name is refused before any type is printed. |
| KernelModel.cs:31 | not run | String mutation: `$""` | unreachable | A list or GpuArray type never reaches a message: a bare list name is refused before any type is printed. |
| KernelTranslator.cs:49 | survived | UnaryMinusExpression to UnaryPlusExpression mutation: `+1` | equivalent | Only read by assignments, and the prologue holds declarations only: the parallel depth is set before any. |
| KernelTranslator.cs:100 | not run | Statement mutation: `;` | unreachable | The parser gives every `fun` declaration a body. |
| KernelTranslator.cs:100 | not run | String mutation: `""` | unreachable | The parser gives every `fun` declaration a body. |
| KernelTranslator.cs:100 | not run | String mutation: `""` | unreachable | The parser gives every `fun` declaration a body. |
| KernelTranslator.cs:152 | survived | Statement mutation: `;` | equivalent | The last scope of the function: nothing is translated after it. |
| KernelTranslator.cs:279 | not run | Statement mutation: `;` | unreachable | A list name in an expression is refused first and translated as an Int, so a local is never a list. |
| KernelTranslator.cs:279 | not run | String mutation: `""` | unreachable | A list name in an expression is refused first and translated as an Int, so a local is never a list. |
| KernelTranslator.cs:279 | not run | String mutation: `""` | unreachable | A list name in an expression is refused first and translated as an Int, so a local is never a list. |
| KernelTranslator.cs:386 | not run | String mutation: `""` | unreachable | No form of `using` reached the handler in our attempts: Froglet's parser refuses it there first. |
| KernelTranslator.cs:538 | not run | String mutation: `""` | unreachable | A range `a..b` parses only in a `for` header, which the translator handles before. |
| KernelTranslator.cs:539 | not run | String mutation: `""` | unreachable | Same line: the code of that unreachable message. |
| KernelTranslator.cs:541 | not run | String mutation: `""` | unreachable | Froglet does not parse an assignment inside an expression. |
| KernelTranslator.cs:613 | not run | String mutation: `""` | unreachable | Same as above: an expression is never a list. |
| KernelTranslator.cs:617 | survived | Conditional (true) mutation: `(true?Math.Truncate(c.Value) :c.Value)` | equivalent | A float constant never reaches an integer target (refused before); Truncate of an integer is itself. |
| KernelTranslator.cs:617 | survived | Conditional (false) mutation: `(false?Math.Truncate(c.Value) :c.Value)` | equivalent | A float constant never reaches an integer target (refused before); Truncate of an integer is itself. |
| FgpuNative.cs:31 | survived | LogicalNotExpression to un-LogicalNotExpression mutation: `string.IsNullOrEmpty(explicitPath)` | not reachable in-process | Load runs once per process (Lazy): Stryker switches mutants inside one process, after it already ran. The tests always set FROG_GPU_LIBRARY. |
| FgpuNative.cs:31 | survived | String mutation: `(explicitPath!=null)` | not reachable in-process | Load runs once per process (Lazy): Stryker switches mutants inside one process, after it already ran. The tests always set FROG_GPU_LIBRARY. |
| FgpuNative.cs:31 | survived | String mutation: `(explicitPath!="")` | not reachable in-process | Load runs once per process (Lazy): Stryker switches mutants inside one process, after it already ran. The tests always set FROG_GPU_LIBRARY. |
| FgpuNative.cs:37 | survived | Equality mutation: `fgpu_abi_version() != AbiVersion` | not reachable in-process | Same: evaluated once per process. |
| FgpuNative.cs:41 | not run | Boolean mutation: `true` | not reachable in-process | Same, and the library is always present in the tests. |
| FgpuNative.cs:45 | not run | Boolean mutation: `true` | not reachable in-process | Same, and the library is always present in the tests. |
| GpuArray.cs:45 | survived | Boolean mutation: `false` | equivalent | Leaving it false only downloads again later: the same values. |
| GpuArray.cs:92 | survived | Statement mutation: `;` | equivalent | Release without a buffer: the rest of the method finds no owner and leaves the same state. |
| GpuRuntime.cs:84 | survived | String mutation: `"Stryker was here!"` | equivalent | Overwritten when a context opens; unread otherwise. |
| GpuRuntime.cs:113 | survived | Conditional (true) mutation: `(true?" (software)" :"")` | hardware only | Telling a hardware GPU from a software one needs a hardware GPU: the test VM has lavapipe only. |
| GpuRuntime.cs:113 | not run | String mutation: `"Stryker was here!"` | hardware only | Telling a hardware GPU from a software one needs a hardware GPU: the test VM has lavapipe only. |
| GpuRuntime.cs:137 | not run | String mutation: `""` | not reachable in-process | The library is always present in the tests. |
| GpuRuntime.cs:138 | not run | Statement mutation: `;` | equivalent | After a failed context creation, going on reads an empty info and keeps the context at 0: still no GPU. |
| GpuRuntime.cs:150 | survived | Statement mutation: `;` | equivalent | After a failed context creation, going on reads an empty info and keeps the context at 0: still no GPU. |
| GpuRuntime.cs:155 | survived | Null coalescing mutation (remove left): `""` | equivalent | Never null for a non-null pointer. |
| GpuRuntime.cs:155 | not run | String mutation: `"Stryker was here!"` | equivalent | Never null for a non-null pointer. |
| GpuRuntime.cs:169 | survived | String mutation: `""` | equivalent | A kernel source starts with a letter, so the workgroup digits and the source never run together. |
| GpuRuntime.cs:281 | not run | Equality mutation: `mode != GpuMode.Required` | needs a GPU failure | Reached only when the GPU fails after it was chosen (device lost, pipeline refused): no such failure can be provoked from .NET on a working device. fgpu_tdr checks a real device loss in C. |
| GpuRuntime.cs:282 | not run | Statement mutation: `;` | needs a GPU failure | Same. |
| GpuRuntime.cs:282 | not run | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:282 | not run | String mutation: `$""` | needs a GPU failure | Same. |
| GpuRuntime.cs:366 | survived | Equality mutation: `count >= uint.MaxValue` | needs 2^32 elements | The boundary is a range of 4,294,967,295 elements: too large to run in a test. |
| GpuRuntime.cs:374 | survived | Equality mutation: `frame.Lists[p.Index]!.Length >= int.MaxValue / 4` | needs a 2 GB list | A list of 536,870,912 elements. |
| GpuRuntime.cs:375 | not run | String mutation: `$""` | needs a 2 GB list | Same. |
| GpuRuntime.cs:387 | not run | String mutation: `$""` | needs a GPU failure | Only built when a frog-gpu call fails. |
| GpuRuntime.cs:388 | not run | Equality mutation: `status != FgpuNative.EDeviceLost` | needs a GPU failure | A real device loss. |
| GpuRuntime.cs:391 | not run | Statement mutation: `;` | needs a GPU failure | Same. |
| GpuRuntime.cs:393 | not run | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:397 | not run | Statement mutation: `;` | needs a GPU failure | Same. |
| GpuRuntime.cs:403 | survived | String mutation: `""` | needs a GPU failure | The label of a failed frog-gpu call's message. |
| GpuRuntime.cs:409 | survived | Logical mutation: `buffer != 0 \|\| _context != 0` | equivalent | Destroying buffer 0, or on context 0, is refused by frog-gpu with an error the caller ignores. |
| GpuRuntime.cs:419 | survived | Equality mutation: `bytes >= 0` | equivalent | frog-gpu accepts a write or read of 0 bytes and does nothing. |
| GpuRuntime.cs:420 | survived | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:424 | survived | Statement mutation: `;` | unobservable | A pinned handle left alive: memory only, no result changes. |
| GpuRuntime.cs:434 | survived | Equality mutation: `bytes >= 0` | equivalent | frog-gpu accepts a write or read of 0 bytes and does nothing. |
| GpuRuntime.cs:435 | survived | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:439 | survived | Statement mutation: `;` | unobservable | A pinned handle left alive: memory only, no result changes. |
| GpuRuntime.cs:449 | not run | String mutation: `""` | unreachable | Choose opened the context just before, under the same lock. |
| GpuRuntime.cs:451 | not run | String mutation: `""` | needs a GPU failure | Every GLSL the emitter writes compiles (names are ASCII since 0da20e2); a refused pipeline cannot be provoked. |
| GpuRuntime.cs:455 | survived | String mutation: `""` | unobservable | The pipeline's debug label: never shown to Froglet. |
| GpuRuntime.cs:471 | not run | Boolean mutation: `false` | needs a GPU failure | Same. |
| GpuRuntime.cs:472 | not run | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:520 | survived | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:526 | survived | String mutation: `""` | needs a GPU failure | Same. |
| GpuRuntime.cs:530 | survived | Statement mutation: `;` | unobservable | A pinned handle left alive: memory only, no result changes. |
| GpuRuntime.cs:548 | survived | Statement mutation: `;` | equivalent | Without it, an unwritten or resident list is also read back into its CPU copy: the same values. |
| GpuRuntime.cs:551 | survived | Statement mutation: `;` | equivalent | Without it, an unwritten or resident list is also read back into its CPU copy: the same values. |
| GpuRuntime.cs:584 | survived | Negate expression: `!(_self.IsAllocated)` | unobservable | The weak handle of the memory callback: freed or not, no result changes. |
| GpuRuntime.cs:585 | survived | Statement mutation: `;` | unobservable | Same. |
