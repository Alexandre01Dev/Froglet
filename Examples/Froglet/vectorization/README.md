# Vectorized loops

Two programs show what `frog run --native` turns into SIMD code, and how to check it yourself.

| File | What it shows |
|---|---|
| `int_kernels.flet` | Int loops (`while` over an index, `for (x in xs)`) with no overflow check per element, proven safe at the loop entry; the overflow is still reported when the proof fails |
| `float_sum.flet` | `sum()` of Floats in eight fixed lanes, against a hand-written loop; the order shows in the last bits |

Commands are for PowerShell, from the repository root. They need a `frog` built from this repository
(the range proof and the lanes landed on 13 December 2026), so build it once and give it a short name:

```powershell
dotnet build Tools/FrogCli/FrogCli.csproj -c Release -p:SkipNativeEngineBuild=true -m:4
```

```powershell
Set-Alias frog .\Tools\FrogCli\bin\Release\net10.0\frog.exe
```

## Run on the virtual machine, then natively

```powershell
frog run Examples\Froglet\vectorization\int_kernels.flet
```

```powershell
frog run --native Examples\Froglet\vectorization\int_kernels.flet
```

Both print `47999055`, `144997165`, then `FLET2003`: the same results and the same error.

```powershell
frog run --native Examples\Froglet\vectorization\float_sum.flet
```

On a recent x64 machine, `sum()` of a million Floats takes about 0.13 ms and the hand loop about 0.75 ms;
both print `2999997`. Ten times `0.1` gives `1` with `sum()` and `0.9999999999999999` with the loop.

## See the C and what clang vectorized

`frog run --native` keeps the C it writes under `FROG_HOME`. Point it at a folder of your own:

```powershell
$env:FROG_HOME = "$env:TEMP\frog-vectorization"
```

```powershell
frog run --native Examples\Froglet\vectorization\int_kernels.flet
```

```powershell
$c = Get-ChildItem "$env:FROG_HOME\cache\native\*\program.c" | Sort-Object LastWriteTime | Select-Object -Last 1; Set-Location $c.DirectoryName
```

The guards of the versioned loops are the calls to `froglet_counted_range_i64` (smallest and largest
element) and `froglet_counted_sum_fits` (a sum cannot overflow):

```powershell
Select-String -Path program.c -Pattern "froglet_counted_range_i64|froglet_counted_sum_fits"
```

Ask clang which loops it vectorized. On Windows clang needs the MSVC headers, which `vcvars64.bat` sets
(adjust the path to your Visual Studio edition):

```powershell
cmd /c '"C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul && clang -O2 -march=native -ffp-contract=off -Rpass=loop-vectorize -c program.c -o NUL'
```

Each `remark: vectorized loop (vectorization width: 4, interleaved count: 4)` on a `program.c` line is a
loop of the example running four Ints at a time, four times over. `-Rpass-missed=loop-vectorize` lists
the loops clang left alone, and why.

## The numeric bench against Julia

`Tools/FrogletBenchmarks/Numeric` holds the same eight kernels in Froglet and in Julia, with the same
checksums. Each line prints the kernel, the median in ms and a checksum.

```powershell
frog run --native Tools\FrogletBenchmarks\Numeric\numeric.flet
```

```powershell
& "$env:LOCALAPPDATA\Programs\Julia-1.13.5\bin\julia.exe" --startup-file=no -O3 Tools\FrogletBenchmarks\Numeric\julia\numeric.jl plain
```

```powershell
& "$env:LOCALAPPDATA\Programs\Julia-1.13.5\bin\julia.exe" --startup-file=no -O3 Tools\FrogletBenchmarks\Numeric\julia\numeric.jl tuned
```

Julia 1.13.5 was installed with winget, which does not put it on the PATH, hence the full path.
`plain` is ordinary Julia; `tuned` adds `@inbounds @simd`, which lets Julia reorder Float additions.

## Why it is safe

- A loop is copied twice behind one guard. The fast copy has no bounds, overflow or fuel check per
  element; the checked copy runs whenever the guard cannot prove the fast one gives the same result.
- Float additions are never reordered in a loop you write: `-ffp-contract=off` keeps every Float equal to
  the virtual machine's. Only `sum()` adds in lanes, because its order is part of the language
  (`Docs/froglet/iterators.md`, terminals).
