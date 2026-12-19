# Workers, std.parallel and the `pool` syntax: examples to run

Every command runs from the repository root in Git Bash on Windows, with the `frog` built from this tree:

```bash
dotnet build Tools/FrogCli/FrogCli.csproj -m:4 -v q --nologo
```

The output under each command is what it printed here.

## (a) The syntax policy: which library syntax a project allows

A library can ship syntax. The project decides in `project.pad`: `syntax = [...]` turns a syntax on in every file,
and `syntax.deny = [...]` refuses it in every file, whatever a file or a library asks. The full example is
`Examples/Froglet/syntax-policy`:

```froglet
project {
    include std
    extensions = ["acme-tally", "acme-legacy"]
    syntax = [acme.tally]          // `tally Int apples = 3;` works in every file
    syntax.deny = [acme.legacy]    // writing `legacy` anywhere is FLET1759
}
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/syntax-policy/main.flet
```
```
apples 3
pears 5
```

`frog add` asks about the syntax of a `recommended` library. `--no-syntax` leaves it off, and `--syntax` writes
`syntax = [lib]` into `project.pad`. `import lib.* with syntax` turns it on for one file only. The run below uses a
throwaway folder as an offline registry:

```bash
FROG="$PWD/Tools/FrogCli/bin/Debug/net10.0/frog.exe"
SRC="$PWD/Examples/Froglet/syntax-policy/acme-tally/froglet-package.json"
DEMO="$(mktemp -d)" && mkdir "$DEMO/registry" && cd "$DEMO"
export FROG_REGISTRY="$DEMO/registry"
"$FROG" new acme.tally --kind lib > /dev/null && cd tally
sed 's/"optional"/"recommended"/' "$SRC" > froglet-package.json
"$FROG" publish --no-sign > /dev/null 2>&1 && cd ..
"$FROG" new acme.shop > /dev/null && cd shop
"$FROG" add acme.tally --no-syntax
"$FROG" add acme.tally --syntax
printf 'tally Int apples = 3;\nprint("apples ${apples}");\n' > tally.flet && "$FROG" run tally.flet
```
```
· Resolving dependencies…
· Downloading…
· Installing…
Added acme.tally ^0.1.0
  + acme.tally 0.1.0
  1 package in 98 ms
The syntax of acme.tally stays off; enable it later with syntax = [acme.tally] in project.pad.
· Resolving dependencies…
· Downloading…
· Installing…
Added acme.tally ^0.1.0
  1 package, all up to date
Enabled the syntax tally of acme.tally: wrote syntax = [acme.tally] into project.pad (remove it there to turn the syntax off).
apples 3
```

Without the `syntax` line, one file can still ask for it:

```bash
sed -i '/syntax = /d' project.pad
printf 'import acme.tally.* with syntax\ntally Int apples = 3;\nprint("apples ${apples}");\n' > one.flet
"$FROG" run one.flet
```
```
apples 3
```

## (b) std.parallel: loops spread over the cores

`map`, `forEach`, `range`, `sum` and `all`, each with a `...Blocking` form for code that does not await
(`Bundled/std.parallel/README.md` has the full table):

```froglet
include std.parallel as parallel;

List<Int> steps = parallel.mapBlocking(starts, collatzSteps);
var primes = parallel.sumBlocking(100000, fun(i: Int): Int { return if (isPrime(i)) 1 else 0; });
List<Int> both = parallel.allBlocking([fun(): Int { return collatzSteps(27); }, fun(): Int { return collatzSteps(97); }]);
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/parallel_map.flet
```
```
longest Collatz run below 2001 starts at 1161 with 181 steps
primes below 100000: 9592
range: [12, 15, 18, 21]
all: [111, 118]
failed: FLET2002
results: [Ok(2), Err(Error(FLET2002): Division by zero.), Ok(4)]
```

The options are `on:` (a pool), `limit:`, `chunk:`, `order:`, `timeout:`, `cancel:` and `sequential:`:

```froglet
const io = parallel.pool(2);
parallel.mapBlocking(xs, slowSquare, on: io, chunk: 2, sequential: false);
parallel.forEachBlocking(xs, slowSquare, limit: 2, sequential: false);
parallel.mapBlocking([8, 1, 4], slowSquare, order: parallel.Order.Completion, chunk: 1, sequential: false);
parallel.mapBlocking([50, 50, 50, 50], slowSquare, timeout: 10ms, chunk: 4, sequential: false);  // throws Timeout
parallel.allBlocking([fun(): Int { return 1; }], cancel: token, sequential: false);             // throws Cancelled
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/parallel_options.flet
```
```
map: [1, 4, 9, 16, 25, 36, 49, 64]
forEach: done
range: [4, 9, 16, 25]
sum: 500500
completion order: 3 results, total 81
timeout: Timeout
cancel: Cancelled
```

`FROGLET_THREADS=1` runs every call in sequence on the calling thread, and the output stays the same:

```bash
FROGLET_THREADS=1 Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/parallel_map.flet
```
```
longest Collatz run below 2001 starts at 1161 with 181 steps
primes below 100000: 9592
range: [12, 15, 18, 21]
all: [111, 118]
failed: FLET2002
results: [Ok(2), Err(Error(FLET2002): Division by zero.), Ok(4)]
```

The same in PowerShell:

```powershell
$env:FROGLET_THREADS = '1'; .\Tools\FrogCli\bin\Debug\net10.0\frog.exe run Examples/Froglet/workers/parallel_options.flet; Remove-Item Env:FROGLET_THREADS
```
```
map: [1, 4, 9, 16, 25, 36, 49, 64]
forEach: done
range: [4, 9, 16, 25]
sum: 500500
completion order: 3 results, total 81
timeout: Timeout
cancel: Cancelled
```

## (c) The `pool` syntax: `pool for`, `pool together`, `pool(...)`

std.parallel ships this syntax as `recommended`, so it is on in every project. In a function that is not async, the
statement blocks until it is done. In an async function it awaits instead, and as an expression it gives a Future.

```froglet
pool for (start in starts) { collatzSteps(start) }               // forEachBlocking
pool(2, chunk: 1) for (i in 0..4) { var shifted = i + offset }   // on a pool of 2, chunks of 1
pool together {                                                  // allBlocking: each statement is a task
    var low = countPrimes(0, 50000)
    var high = countPrimes(50000, 100000)
}
var squares = await pool(sequential: false) for (i in 1..6) { i * i };   // a Future of the values
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/pool_syntax.flet
```
```
primes below 100000: 9592
steps: [111, 118, 178, 261]
squares: [1, 4, 9, 16, 25]
together failed: Late
```

`syntax.deny = [std.parallel]` in `project.pad` turns the syntax off in every file of the project.
`Examples/Froglet/workers/pool-denied` is such a project. Writing `pool` there is FLET1759, and asking for the syntax
with `with syntax` is FLET1760. The functions still work:

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/pool-denied/main.flet
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/pool-denied/asks.flet
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/pool-denied/functions.flet
```
```
error FLET1759: Syntax 'pool' of 'std.parallel' is denied by line 4 of project.pad ('syntax.deny = [std.parallel]'): the project refuses it in every file. Write it in plain Froglet, or remove 'std.parallel' from syntax.deny.
  --> Examples\Froglet\workers\pool-denied\main.flet:3:5
  |
3 |     pool for (i in 0..4) {
  |     ^^^^
error: Compilation failed: 1 error
  → frog explain FLET1759 shows why, with an example and its fix.
error FLET1760: The syntax of 'std.parallel' is denied by line 4 of project.pad ('syntax.deny = [std.parallel]'): the project refuses it in every file, whatever a file asks. Drop 'with syntax' or remove 'std.parallel' from syntax.deny.
  --> Examples\Froglet\workers\pool-denied\asks.flet:2:1
  |
2 | include std.parallel as parallel with syntax;
  | ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
error: Compilation failed: 1 error
  → frog explain FLET1760 shows why, with an example and its fix.
[0, 1, 4, 9]
```

## (d) `Future.all` and `Future.any`

`Future.all` waits for every Future and gives the values in the order of the list. It fails with the first failure.
`Future.any` gives the first value that arrives, and fails only when every Future failed.

```froglet
var both = await Future.all([Worker.spawn(collatzSteps, 27).join(), Worker.spawn(collatzSteps, 97).join()]);
print("any:", await Future.any([answer("slow mirror", 50ms), answer("fast mirror", 5ms)]));
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/future_all_any.flet
```
```
all: [111, 118]
any: fast mirror
all failed: Lost
any after a failure: backup
```

## (e) Native (C backend)

`frog run --native` compiles the whole program with clang and runs it; it sets up Visual C++ and the Windows SDK by
itself, so no vcvars step is needed. Workers are threads there, each with its own runtime and heap, as on the VM.

`workers_demo.flet`: two workers, joined.

```froglet
fun square(n: Int): Int { return n * n; }
fun main() {
    var a = Worker.spawn(square, 12);
    var b = Worker.spawn(square, 30);
    print(a.joinBlocking() + b.joinBlocking());
}
main();
```

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run --native Examples/Froglet/workers/workers_demo.flet
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/workers_demo.flet
```
```
1044
```

`parallel_demo.flet`: std.parallel natively, `map` over a list of strings and `sum` over a range.

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run --native Examples/Froglet/workers/parallel_demo.flet
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/parallel_demo.flet
```
```
[19, 20, 20]
131434272
```

Both print the same on the VM. `move.flet`, `parallel_map.flet`, `parallel_options.flet` and
`pool_syntax.flet` also run natively. To exercise typed input, incomplete chunks, timeouts and cancellation,
run the following from the repository root.

```powershell
foreach ($example in 'parallel_map', 'parallel_options', 'pool_syntax') {
    dotnet Tools/FrogCli/bin/Debug/net10.0/frog.dll run --native "Examples/Froglet/workers/$example.flet"
}
```

Scaling, on a Ryzen 7 5700X3D (8 cores, 16 threads) with the session capped at 50% CPU, best of 3, the same result on
every run. `parallel.sumBlocking` over 2,000,000 elements of a 300-step pure function, chunked by the library
(`CBackendWorkerTests.TheParallelSumIsTimedNatively`, `FROGLET_PARALLEL_SCALING=1`):

| FROGLET_THREADS | wall ms | speedup |
|---:|---:|---:|
| 1 | 1630 | 1.00 |
| 2 | 849 | 1.92 |
| 4 | 437 | 3.73 |
| 8 | 223 | 7.30 |
| 16 | 148 | 11.00 |

The same sum takes 61 s on the VM with 16 threads. `scaling.flet`'s workers summing 2,000,000 elements, one worker
per chunk:

| workers | wall ms | speedup |
|---:|---:|---:|
| 1 | 1617 | 1.00 |
| 2 | 780 | 2.07 |
| 4 | 401 | 4.04 |
| 8 | 266 | 6.08 |
| 16 | 225 | 7.19 |

### `parallel.map` over a large list: each worker gets only its chunks

`map_strings.flet` weighs 500,000 strings with `parallel.mapBlocking` into a `List<Int>`. Each chunk a worker is
handed carries its own elements, so the input crosses to the workers once in all. Before, every worker received the
whole list, and the copies cost more than the work: the call got slower with every thread added. The check that the
input can cross no longer copies it when every element is a number, a Bool or a String; other elements are still
copied once to be checked, before any worker starts.

```bash
Tools/FrogCli/bin/Debug/net10.0/frog.exe run --native Examples/Froglet/workers/map_strings.flet
Tools/FrogCli/bin/Debug/net10.0/frog.exe run Examples/Froglet/workers/map_strings.flet
```
```
weighed 500000 words, total 290686871
first 968 last 562
```

The VM prints the same, in 113 s with `FROGLET_THREADS=1` and 24 s with 16. Native, same machine and cap as above,
best of 3, the same two lines on every run, timing the binary `frog run --native` caches:

| FROGLET_THREADS | before: whole list to every worker, ms | speedup | after: chunks carry their elements, ms | speedup |
|---:|---:|---:|---:|---:|
| 1 | 537 | 1.00 | 547 | 1.00 |
| 2 | 435 | 1.23 | 351 | 1.56 |
| 4 | 380 | 1.41 | 218 | 2.51 |
| 8 | 484 | 1.11 | 153 | 3.58 |
| 16 | 747 | 0.72 | 133 | 4.11 |

About 90 ms of the run is serial whatever the thread count (building the 500,000 strings, the list the call reads
them from, adding up the weights), which is what the speedup tends to under the 50% cap.

The same in PowerShell, from the repository root. The first line compiles the program into a cache of its own
(`FROG_HOME`), so that the second finds its binary; the loop times it with 1 to 16 threads:

```powershell
$env:FROG_HOME = "$env:TEMP\frog-map-strings"; .\Tools\FrogCli\bin\Debug\net10.0\frog.exe run --native Examples/Froglet/workers/map_strings.flet; Remove-Item Env:FROG_HOME
$exe = (Get-ChildItem "$env:TEMP\frog-map-strings\cache\native\*\program.exe").FullName
foreach ($t in 1, 2, 4, 8, 16) { $env:FROGLET_THREADS = "$t"; $ms = (Measure-Command { & $exe | Out-Null }).TotalMilliseconds; "{0,2} threads: {1:F0} ms" -f $t, $ms }; Remove-Item Env:FROGLET_THREADS
```
```
 1 threads: 592 ms
 2 threads: 359 ms
 4 threads: 222 ms
 8 threads: 154 ms
16 threads: 136 ms
```

Known native limits:

- Direct `std.parallel` calls compiled from source can snapshot lists of Int, Float and Bool. A typed assignment
  from a blocking gather or a typed await restores scalar storage. A stored Future shares its result across awaits.
  Lists of inline records and narrower number types still lack this conversion. A general conversion of a mutable
  typed list to a gradual List could break aliases and is still refused.
- A Deque, PriorityQueue, SortedSet, SortedMap or SlotMap does not cross to a worker natively.
- The Win32 examples were checked on Windows. The generated C for typed map and the options example
  was also compiled with Clang and run under address and undefined behavior sanitizers on Debian in WSL.
  macOS remains untested.
- A persistent collection whose type could be on a reference cycle now compiles, outside the cycle collector: a real
  cycle through one is never freed.
