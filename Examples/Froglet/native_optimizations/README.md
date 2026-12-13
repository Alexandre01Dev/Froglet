# Native C backend optimizations (2026-12-13)

One example program per optimization. Each prints the same output on the virtual machine and natively. The
comment at the top of each file says what to look for in the emitted C.

| Example | Optimization | Measured on the suite (native C, x hand-written C#) |
|---|---|---|
| `stack_map_keys.flet` | A map key built just before use stays on the stack; the map copies it only when it adds the entry | map-string 0.74x -> 0.46x, strings 1.14x -> 1.00x, cells born on strings 200 000 -> 0 |
| `field_loans.flet` | A local read from a field of `this` is lent, not counted, in a method that writes no counted field | ecs: counted field reads 42 -> 30 |
| `list_reuse.flet` | `List<T> x = [];` takes the previous list back, emptied, when nothing else holds it | record-list: 7.1 MB -> ~12 KB allocated, time unchanged |
| `integer_ranges.flet` | Interval analysis drops overflow tests that can never fire | fib: 2 of 3 checks gone, time unchanged (clang already dropped them) |

Measured and not adopted: ThinLTO (no gain on persistent-map, sorted-map, map-string) and a cheaper error
convention for calls (fib is already 0.94x C#; what is left is two `cmp [status]` per call).

## Run an example

From the repository root, with `frog` built (`dotnet build Tools/FrogCli -c Release`):

```powershell
frog run Examples/Froglet/native_optimizations/list_reuse.flet
```

```powershell
frog run --native Examples/Froglet/native_optimizations/list_reuse.flet
```

Without an installed `frog`, use the one just built:

```powershell
dotnet run --project Tools/FrogCli -c Release -- run --native Examples/Froglet/native_optimizations/list_reuse.flet
```

On Windows, clang needs the MSVC headers and libraries: run from an "x64 Native Tools Command Prompt", or call
`vcvars64.bat` first.

## See the emitted C

`frog run --native` caches the C it builds under `FROG_HOME`. Point it at an empty folder, run, and search the C:

```powershell
$env:FROG_HOME = "$env:TEMP\frog-opt-examples"
```

```powershell
frog run --native Examples/Froglet/native_optimizations/list_reuse.flet
```

```powershell
Select-String -Path "$env:FROG_HOME\cache\native\*\program.c" -Pattern "froglet_list_new_over"
```

What to search for, per example:

| Example | Pattern | Meaning |
|---|---|---|
| `stack_map_keys.flet` | `froglet_text_buffer_value` | the key's stack buffer |
| `field_loans.flet` | `froglet_assign(&v` next to `FROGLET_FIELD` in `insert` | should be absent: the field is lent |
| `list_reuse.flet` | `froglet_list_new_over` | the in-place reuse |
| `integer_ranges.flet` | `froglet_try_sub_i64` in `flet_fib_` | should be absent: the subtraction is unchecked |

## Measure

The benchmark suite, native C column only (the counted run also reports retains, releases and cells born per
kernel in the TSV written beside the report):

```powershell
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel map-string,strings,ecs,record-list,calls --columns c --runs 1 --warmups 2 --repeats 5 --report bench.md
```

The full profile of 2026-12-13 is in `Tools/FrogletBenchmarks/Reports/native-profile-2026-12-13.md`.

## Tests

The tests of these four steps live in `Tests/Froglet.Tests/CBackendTests.{StackKeys,FieldLoans,ListReuse,IntegerRanges}.cs`;
the filter matches their method names:

```powershell
dotnet test Tests/Froglet.Tests -c Release --filter "MapKey|StaysOnTheStack|ALocalGivenAField|EmptyListStoredOver|NotEmptiedByTheLiteral|OverflowTest|KeepsItsTestAtTheEdge|ALoopThatWidens"
```
