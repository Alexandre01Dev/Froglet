# What each backend accepts, measured

`probes/` holds small Froglet programs, one feature each (`<area>-<name>.flet`), each printing lines that show the
behaviour. Beside each one, `<name>.expected` is what the C# virtual machine (`frog run --vm`, the reference) prints,
followed by `[exit <status>]` and, when the run failed, `[error <code>]`. `table.sh` runs every probe on every backend
this machine can run a program through, and writes `TABLE.md`: one row per probe, one column per backend, then a
summary per backend and the list of gaps with the first differing line.

Columns:

| column | how a probe runs |
|---|---|
| `il` | C# IL tier: `frog run --il` |
| `c` | C# C backend: `frog build --native`, clang (`FROGLET_CC`) |
| `llvm` | Froglet-written compiler (Tools/FletSelfHost) and FletLlvm: the Froglet-written `frog build --native`, hosted on the C# IL tier as one process per chunk, clang |
| `fletvm` | Froglet-written compiler (`build --bytecode`), then FletVm (Tools/FletVm, built natively by the C# C backend) on the `.fletbc` |
| `jvm` | Froglet-written compiler (`build --bytecode`), then FletJvm (Tools/FletJvm, hosted on the C# VM) to class files, then `java` |

A cell is `same`, `differs`, `refused at compile time (<code>)` (FletVm's FLETVM codes come when it loads the module, before the program prints anything), `crashes` (a signal, or 20 s without ending), or
`not built`. `known.tsv` (probe, backend or `*`, note) adds a note to a gap in the list.

## Commands (Linux, from the repository root)

```
dotnet build Tools/FrogCli -c Debug -v q -nologo
B=Tools/FletSelfHost/tests/backends
F=Tools/FrogCli/bin/Debug/net10.0/frog
W=/tmp/backends                      # any folder; remove it afterwards
$B/table.sh $F $W chunks             # how many chunks of 60 probes: 5
$B/table.sh $F $W cs all             # C# IL tier and C# C backend, every chunk (about 6 minutes)
for k in 0 1 2 3 4; do
    $B/table.sh $F $W build $k       # each 2 to 5 minutes: one hosted process compiles 60 probes twice
    $B/table.sh $F $W run $k         # each 2 to 4 minutes: native programs, FletVm, FletJvm and java
done
$B/table.sh $F $W table              # writes TABLE.md; last line "N probes, B backends, G gaps"
```

Every stage stays under ten minutes; `table.sh $F $W` alone runs them all in turn. `PROBES="int-add-overflow
list-slice" $B/table.sh $F $W build 0` (then `run 0`, `table`) redoes only those probes, for a fix. After a probe is
added or changed, `$B/table.sh $F $W expected` writes the `.expected` files again from the C# virtual machine.

## Excerpt

From TABLE.md as written on the agents machine on 2026-12-17 (rows picked, then the summary and the last line):

| probe | il | c | llvm | fletvm | jvm |
|---|---|---|---|---|---|
| class-print-default | same | refused at compile time (FLETC1511) | differs | same | refused at compile time (FLETJVM1001) |
| error-catch-runtime-codes | same | same | same | same | refused at compile time (FLETJVM1001) |
| float-to-int-huge | same | differs | same | same | refused at compile time (FLETJVM1001) |
| list-of-functions | same | crashes | same | same | refused at compile time (FLETJVM1001) |
| map-modify-while-iterating | same | differs | same | same | refused at compile time (FLETJVM1001) |
| std-parallel-map | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |

## Summary per backend

| backend | same | differs | refused at compile time | crashes | not built |
|---|---|---|---|---|---|
| il | 227 | 11 | 5 | 1 | 0 |
| c | 209 | 21 | 10 | 4 | 0 |
| llvm | 240 | 4 | 0 | 0 | 0 |
| fletvm | 239 | 0 | 5 | 0 | 0 |
| jvm | 76 | 0 | 168 | 0 | 0 |

244 probes, 5 backends, 229 gaps
