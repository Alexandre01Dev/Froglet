# When can a cycle disappear?

Run these commands here with the self-hosted native `frog`, clang, Rust
and Go on `PATH`. Use a release build of each program, an idle machine and
the same inputs. A failure to compile or a difference in standard output
stops the comparison. The first program in a command is its reference.

```sh
export GOMAXPROCS=1
export GOMEMLIMIT=off
export FROG_FLETOBJ=0
frog bench local.flet --gc reference --gc static --vs local.rs --vs local.go --vs local.cpp --runs 24 --warmup 2 --memory --json
frog bench shared.flet single.flet --gc reference --gc auto --vs shared.rs --vs shared.go --vs shared.cpp --runs 24 --warmup 2 --memory --json
```

For Go, build once and compare the same executable with `GOGC=100` and
`GOGC=off`. For example:

```sh
go build -o /tmp/graph-go shared.go
GOGC=100 frog bench --exe /tmp/graph-go --runs 24 --warmup 2 --memory
GOGC=off frog bench --exe /tmp/graph-go --runs 24 --warmup 2 --memory
```

Use `off` only for these bounded tests. It defers recycling garbage to
process exit unless a memory limit or explicit collection intervenes.
Use `GODEBUG=gctrace=1` on a separate run of the Go binary to observe
automatic collections. Go can also move an allocation onto the stack.
Rust and C++ use automatic scope-based storage, with indices or pointers
into an array. They can free the whole batch together. They have no
tracing collector to switch on in these programs.

## Same Froglet source, different compilation policies

`frog build --native --gc reference local.flet -o reference` keeps the
ordinary object representation for these graphs. `--gc auto` (the default)
allows the emitter to substitute the values stored in a closed graph. A
field write updates the allocation identity, even through an alias. When
a function returns a vertex, the emitter may also prove that a particular
caller consumes it immediately through a chain of field reads and casts.
In a straight-line function returning an integer, the caller may also
save the result in local variables, read it multiple times and link it to
other local graphs. Each call to a proven factory creates a fresh set of
identities. The proof covers all uses before removing any of those calls.
Other callers may still retain the graph. The original factory stays
available to them. No strong link becomes weak.

`--gc static` asks for a conservative whole-module check of the ordinary
execution path. It accepts a small set of scalar instructions, direct
calls, printing and proved local graphs. It requires a single clang unit
without workers, kind checks, foreign calls or callbacks. An unproved
allocation, an unsupported instruction or a caller that keeps a returned
graph fails the build. Use `--gc auto` for general applications.

All three modes link the same runtime. `static` describes the proof,
not the executable's contents. Quotas and allocation failure injection
select the original bodies, where the collector can run. Observing memory
through `std.memory` or using handlers prevents graph elimination. Keep
these settings off for the speed test. Use `--keep-ir` to inspect the
ordinary and `.limited.` bodies separately. In a language defined with
`.fgram`, creation, assignment, field access and casts have to lower to the
same operations. See [the links example](../../../Examples/modular/links/README.md).

## Workloads

* `local` returns a two-way link, follows one edge and reads an integer.
  One million inputs follow the recurrence `s = s * 48271 % 2147483647`,
  starting at 17. Expected sum: `1074203578281370`. Optimizers may remove
  all the vertices. This measures the cost of the resulting computation.
* `shared` builds 16,384 rings of 64 vertices. Each node value also goes
  through a short-lived pair. Each ring undergoes 16 data-dependent
  redirections. Two roots survive removal of the original 64 roots; they
  alias in 260 batches. A read, a self-link and another read give the sum
  `35314902551300`. `auto` can eliminate the short-lived pairs and keep
  the private batch in one bounded stack region.
* `single.flet` is a standalone experiment on the same mutations and
  reads. The program supplies an indexed representation and lifetime
  operations explicitly. The compiler can eliminate its temporary pairs.
  This experiment changes both layout and reclamation, so its time
  difference from `shared.flet` cannot be attributed to the collector
  alone. Its slots are reusable after each batch; storage for the arrays
  lasts for the whole run.

## When a whole batch can share storage

The native `auto` policy can prove that a private list of nullable nodes
is filled in index order with one fresh node per slot. Each node then has
an identity equal to its index. The list itself needs no storage. Each
stored field gets a separate array, with at most 4 KiB of field data in total.
Links use signed 8-bit indices for up to 128 nodes and signed 16-bit
indices above that. The index `-1` represents null.
Nodes can have several links and form arbitrary cycles. Clearing the
list leaves the fields intact for any surviving local references.

The proof checks every operation, including the loop back edge. A new
batch starts only after the previous list was cleared and its local
references became inaccessible. A partial clear, permutation of list
entries, effectful call or reference escaping the loop defeats the proof.
The first implementation handles fixed positive capacities, structured
unit-step ranges and an integer result. Parameters must be integers.

For an immutable integer field initialized by `base + index` or
`index + base`, the compiler can retain only the original base and
reconstruct the value on each read. A guard checks the largest sum
before skipping the initialization, even for an unread field. The
captured base must be available on every path to every read. A later
write through any alias keeps the full field array.

The original function can run from the beginning with its original
inputs if an index is negative or out of bounds, a cast encounters null
or arithmetic overflows. This preserves the language's negative indexing
and diagnostics. The fast path has no externally visible effects before
this decision. Quotas and allocation failure injection select the
original function at entry. `--gc static` still rejects these regions:
the fallback can allocate even without an explicit diagnostic setting.

## Checking portability

From the repository root, run `python3 Tools/FrogCliSelfHost/tests/GraphTargets.py /path/to/frog`
with a native self-hosted compiler and clang with the AArch64 and x86 targets.
The test runs both workloads with and without graph elimination on the host.
It also compiles each optimized LLVM module to ARM64 and x64 object files for
Windows, Linux and macOS and checks the CPU and object format. Cross-compilation
does not link or run a target runtime. Use `--host-only` on each target machine
to check native execution without requiring the other LLVM backends.

## Why one outgoing link helps

In a directed graph with at most one outgoing link per node, removing an
edge can disconnect only nodes on the path from the previous target.
First release the prefix with no predecessor or root. The remaining
unreachable suffix, if any, must form a ring whose nodes each have
exactly one incoming edge and no outside root. A second predecessor or
a root proves continued reachability. Entering another cycle from the
path also encounters a second predecessor. This proves termination even
without a visited set. The worst case is linear in the length of the
path. It does not extend to an object with two outgoing links.

The experiment encodes an edge as one unit and a root as two so any
root stops the search. An assignment acquires the new edge first. During
construction every target has its own root, so no search is needed for
those overwrites. The native regression suite compares every release
against a separate traversal of the original edges on all 10,000
four-node graphs with optional single successors and root subsets.

For general directed graphs, [Arborescent GC (ISMM 2025)](https://doi.org/10.1145/3735950.3735953)
maintains a spanning forest with replacement parents. Its published
comparison uses Ribbit Scheme and mark-and-sweep. The one-link experiment
above uses a more restrictive invariant. Neither experiment establishes
a performance guarantee for a general-purpose collector.
