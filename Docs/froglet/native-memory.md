# The memory of native programs, against C, C++, Rust and C#

Measured on 2026-12-23 and 24 on an Apple M2 (8 threads, 16 GB, macOS 26.1), at commit `aa0d5ba2f`: what each value takes, what
a program holds at its peak and gives back, what it never gives back, and what counting references costs. Nothing in the
compiler or the runtime was changed for it. The last section orders what is worth doing by what it was measured to bring.

Compilers: clang 22.1.8 (Froglet's code and runtime), Apple clang 17.0.0 (C and C++), rustc 1.100.1, .NET SDK 10.0.405; `-O2`, and
`-C opt-level=3` for Rust.

## In short

- A list of Ints, of Bools or of records of numbers takes what it takes in C. An object, a text or a closure takes 1.4 to 4
  times what it takes in C, and 1 to 2.4 times what it takes in Rust with `Rc`.
- Making and dropping objects costs less than `malloc` and `free` in C (314 million instructions against 426 for a million
  objects in lists), except where the cycle collector looks at them: it takes 40 % of a program that builds chains or trees.
- Memory is flat in a steady state, for 26 shapes of 30 made and dropped 10,000 and 40,000 times, cycles of every kind
  included. **Four things are never given back**: an error whose handler is left by `return`, `break` or `continue`; a failed
  future; the small cells of a worker that ended (on a Mac); 768 bytes for each worker started.
- **A big cycle waits too long.** The collector counts candidates, not bytes: 800 pages of 1,000 rows that know their page,
  dropped one after the other, hold 92 MB where 7 would do.
- Small blocks are never given back to the system, nor used for another size.

## Run it again

```bash
python3 -I Docs/benchmarks/languages/memory.py --frog <frog>        # the tables of this page
python3 -I Docs/benchmarks/languages/memory.py --frog <frog> --only rounds --shapes catch-return,worker-texts
python3 -I Docs/benchmarks/languages/run.py --frog <frog>           # the 39 kernels: times, and now peaks
```

The programs are in `Docs/benchmarks/languages/memory/`: `shapes`, `work` (each in Froglet, C, C++ and Rust), `phases` (Froglet
and C), `rounds`, `rounds-of-workers` and `depth` (Froglet). `peak.c` starts a program and reads its peak: the footprint on a
Mac, which counts what the system compressed or swapped out, the resident set on Linux. Costs are counts of instructions, not
times: the machine was very busy (load average 130 to 500). Two runs of the same program differ by up to 3 %.

## What each value takes

Bytes for each of a million, the empty program's peak taken off. A list of a million things has room for 1,048,576.

| shape | C | C++ | Rust | C# | Froglet | in Froglet |
|---|---:|---:|---:|---:|---:|---|
| `Int` in a list | 10 | 16 | 10 | 20 | 11 | 8, in place |
| `Bool` in a list | 1 | 2 | 1 | 5 | 1 | 1, in place |
| `Int?` in a list | 18 | 33 | 18 | | 19 | 16, in place |
| record of 2 Floats in a list | 18 | 33 | 18 | | 18 | 16, in place |
| object of 1 field | 26 | 32 | 42 | | 51 | 16 in the list, 16 of header, 16 a field |
| object of 3 fields | 42 | 48 | 59 | 60 | 83 | 16 + 16 + 48 |
| object of 4 Bools | 26 | 32 | 42 | | 99 | 16 + 16 + 64: a Bool takes 16 bytes in an object |
| link of a chain | 16 | 16 | 32 | 34 | 58 | 16 + 32, and 10 for the collector (below) |
| node of a tree | 17 | 17 | 34 | 33 | 60 | the same |
| record with a text | 42 | 65 | 59 | 59 | 83 | 16 + 16 + 48; the text is shared |
| enum with 1 or 2 Floats | 42 | 48 | 59 | 46 | 59 | 16 + 16 + 16 for each value it holds |
| text of 11 characters | 26 | 49 | 56 | 69 | 83 | 16 + 32 of header + 32 of room for 11 |
| text of 102 characters | 123 | 162 | 251 | | 178 | 16 + 160; 144 would hold it |
| list of 3 Ints | 50 | 82 | 91 | | 99 | 16 + 48 of header + 32 |
| empty list | 18 | 49 | 58 | | 67 | 16 + 48 |
| closure over an Int | 26 | 66 | 50 | | 98 | 16 + 32 + 8 + 24 for the variable, and the collector |
| `Map<Int, Int>` | 68 | 58 | 72 | 59 | 66 | 24 an entry, 8 of index, and the tables left by growth |
| `Map<String, Int>` | 83 | 75 | 155 | 119 | 131 | 24 + 8 + 48 to 64 of text, and the tables left by growth |
| `Set<Int>` | 35 | 59 | 38 | | 50 | 16 + 8, and the tables left by growth |
| `Deque<Int>` | 10 | 8 | 10 | | 17 | 8, and the tables left by growth |
| `PriorityQueue<Int>` | 18 | 33 | 18 | | 26 | 24 |
| `SortedMap<Int, Int>` | | 48 | 25 | | 30 | |
| `SlotMap<Int>` | | | | | 35 | |
| `PersistentList<Int>` | | | | | 10 | |
| `PersistentMap<Int, Int>` | | | | | 36 | |
| the empty program, KiB | 880 | 880 | 912 | 21,168 | 1,120 | |

- C++ holds its objects by `unique_ptr` and Rust by `Rc`. C has one `malloc` an object. The C# column comes from a program that
  is not in the repository, and has only the shapes it had.
- A list holds a reference as a whole value of 16 bytes (the reference, and its kind). The other languages take 8.
- A field of an object, of a record or of an enum value takes 16 bytes, whatever its type.
- Macs give 16 bytes at least for a `malloc`, by steps of 16. Froglet's small blocks have the same steps, up to 256 bytes.

### The 58 bytes of a link

`head = Link(i, head)` makes a cell of 48 bytes. The other 10 are not in the cells (figures of the
chain written at the top of a program).

- The constructor keeps its argument, then the caller lets go of it: the count of the old head goes from 1 to 2, and back to 1.
  A count that falls without reaching zero may have cut a cycle loose, so the cell becomes a candidate of the collector: 16
  bytes in its buffer until the next collection. A million links make a million candidates.
- The collector runs 8 times, walks the chain, and frees nothing. It takes 725 of the program's 1,044 million instructions. With
  no collection at all (`FROGLET_GC_THRESHOLD=100000000`) the same program runs 319 million, and takes 65 bytes a link: the
  buffer is then 16 MB.
- A dead cell that is still a candidate keeps its memory until the next collection. When the chain is dropped, 217,988 of its
  links (10.5 MB) stay for that.

A closure over an Int does the same, though an Int cannot hold a cycle: 8 collections for nothing, 1,162 million instructions
against 802 without them.

### The tables left by growth

A map of a million Ints holds 34 MB in its last table, and its footprint is 67 MB: every table it left behind while it grew is
still there. Two caches keep them: the runtime's own (`froglet_large_give`: 8 blocks and 32 MiB at most), and the one of the
Mac's `malloc`. A table that doubles can use none of them again. MiB at the peak:

| shape | as it is | runtime's cache off | the system's off | both off |
|---|---:|---:|---:|---:|
| `Map<Int, Int>` | 64.4 | 64.4 | 64.3 | 32.3 |
| `Map<String, Int>` | 125.8 | 125.5 | 115.8 | 85.7 |
| `Set<Int>` | 48.8 | 48.8 | 48.7 | 24.7 |

C, C++ and Rust pay for the second cache too, when their large blocks are freed.

## Peaks, and what is given back

What is held at each step, in MiB: a million things (8 million Ints in the list and in the deque) are made, removed or cleared,
made again, dropped; then a million objects of 4 fields are made (`other`), and dropped.

| shape | full | removed | cleared | refilled | dropped | other | end |
|---|---:|---:|---:|---:|---:|---:|---:|
| Ints, C | 64.0 | | 64.0 | | 64.0 | 104.5 | 23.6 |
| Ints, Froglet | 64.6 | | 64.6 | | 64.6 | 156.2 | 156.2 |
| objects of 2 fields, C | 26.0 | | 26.0 | 41.3 | 23.4 | 63.8 | 22.4 |
| objects of 2 fields, Froglet | 64.5 | | 64.5 | 64.5 | 64.5 | 146.9 | 146.9 |
| texts, C | 26.0 | | 26.0 | | 26.0 | 66.4 | 38.9 |
| texts, Froglet | 79.8 | | 79.8 | | 79.8 | 160.2 | 160.2 |
| `Map<Int, Int>`, Froglet | 64.3 | 64.3 | 64.3 | | 64.4 | 142.8 | 142.8 |
| `Deque<Int>`, Froglet | 126.6 | 126.6 | | | 126.6 | 203.1 | 203.1 |

- An emptied list, map or deque keeps its table: `clear()` and `remove` give nothing back. Refilling it takes no new memory.
- Dropping the list gives its table back to `malloc`. The Mac's `malloc` keeps it, in C as in Froglet. With that cache off
  (`MallocLargeCache=0`) the dropped list of Ints goes from 62.5 to 1.5 MiB, and the dropped map from 64.3 to 32.3: the runtime
  keeps up to 32 MiB for itself.
- Small blocks (16 KiB and less: every object, text, record and small list) stay in the lists of their size. A million
  dropped objects of 48 bytes are not used for objects of 80 bytes: a program holds, for each size, the most it ever had of it.
  In C, with the cache off, the same program falls back to 1.3 MiB.

In a steady state the footprint is flat. Peaks in KiB, and the instructions of a round:

| shape | after 10,000 rounds | after 40,000 | instructions |
|---|---:|---:|---:|
| nothing | 1,232 | 1,248 | |
| a queue of 1,000 objects, one in, one out | 1,584 | 1,632 | 706 |
| a cache of 1,000 lists by text, one in, one out | 1,712 | 1,728 | 1,460 |
| a text made of 20 pieces | 1,600 | 1,600 | 9,257 |
| a list of 20 objects sorted, filtered, mapped | 1,344 | 1,328 | 35,578 |
| 5 closures that change what they captured | 1,664 | 1,664 | 4,148 |
| an error thrown and caught | 1,232 | 1,280 | 3,204 |
| an async call awaited | 1,664 | 1,680 | 6,344 |

### How deep a structure can be dropped

Objects, records, enum values, lists, closures and futures are released by a queue: a million levels are fine. Maps, sets and
the other collections are released by a function that calls itself. One nested directly in another, again and again, ends the
program by a signal (8 MiB of stack), with no message:

| nested in itself | levels that pass |
|---|---:|
| object, record, enum value, list, closure, future; a map of objects of maps | more than 1,000,000 |
| `Deque`, `PriorityQueue`, `SlotMap` | 258,554 |
| `Map`, `Set` | 174,653 |
| `PersistentList` | 129,777 |
| `SortedMap`, `PersistentMap` | 116,118 |

A chain of `unique_ptr`, `shared_ptr`, `Box` or `Rc` left to its destructor stops at 258,554 levels too.

## What is not given back

`rounds` makes a shape and drops it 10,000 and 40,000 times, then collects. Eighteen kinds of cycles come back whole: through
an object, a ring of 201, a list, a map, a set, a deque, a priority queue, a sorted map, a slot map, the persistent collections, `Any`,
closures, captured lists, listeners, records, enums, errors and futures. About 100 more shapes, written for this study and not kept,
were flat too. These grow:

| shape | peak after 10,000, KiB | after 40,000 | bytes a round |
|---|---:|---:|---:|
| `return` from a handler | 3,056 | 8,240 | 177 |
| `break` out of a handler | 3,040 | 8,208 | 176 |
| `continue` in a handler, twice a round | 4,784 | 15,104 | 352 |
| a failed future, awaited and caught | 4,864 | 14,544 | 330 |

| shape | after 200 workers, KiB | after 800 | bytes a worker |
|---|---:|---:|---:|
| a worker that adds two numbers | 2,480 | 3,920 | 2,458 |
| a worker that makes 5,000 texts | 9,024 | 26,528 | 29,873 |

**1. A handler left by `return`, `break` or `continue` keeps its error.** The smallest program:

```
class Bad extends Error { init(m: String) { this.code = "BAD"; this.message = m; } }
fun one(): Int { try { throw Bad("m"); } catch (e: Bad) { return 1; } }
for (i in 0..40000) { one(); }
```

Its peak is 4,320 KiB for 40,000 rounds, 15,792 for 160,000.

`fletllvm_catch` puts the error on the stack of caught errors, for a bare `throw;` to find. Only the end of the handler
(`LeaveCatch`) and a rethrow take it off. It happens in every program that has a bare `throw;`, a `catch` of a class of
its own, or a `finally` an error goes through; in any other program nothing is put there. A handler that runs to its end is
flat. Another effect of the same thing: when a handler calls a function that returned from its own handler, a bare `throw;`
after the call throws the function's error, not the handler's. The virtual machine of the C# frog does so too.

**2. A failed future lives until the program ends**, even when the failure was awaited and caught:

```
async fun fails(): Int { await sleep(0ms); throw Error("E", "m"); }
async fun main() { for (i in 0..40000) { try { Int n = await fails(); } catch (e: Error) { } } }
main().detach();
```

Its peak is 6,688 KiB for 40,000 rounds, 23,760 for 160,000.

`froglet_future_settle_with` adds it to `froglet_failed_futures`, which is read, to report failures nobody looked at, and
emptied when the program has nothing left to do. A server never gets there. An error caught inside the async function is flat.

**3. The cells of a worker's pool are lost when its thread ends, on a Mac.** The pool (up to 256 dead cells of each size) is in
thread-local variables. The world of a worker is closed by a destructor of the thread, and a Mac has already reset the
thread's variables by then: the pool is found empty, and its cells are in no list any more. `FROGLET_POOL_CAPACITY=0` makes it flat.
Linux and Windows were not tried.

**4. A thread keeps the handle of every worker it started** (`froglet_spawned`: 448 bytes, and 320 for its start), joined or
not, until it ends itself.

### Cycles that wait

The collector runs when 4,096 candidates wait, whatever hangs from each. A page of 1,000 rows that know their page is one or two
candidates and 113 KB. `page-cycle` (100 rows, some 14 KB) shows where it stops:

| pages made and dropped | 1,000 | 2,000 | 4,000 | 16,000 |
|---|---:|---:|---:|---:|
| footprint, 100 rows a page, MB | 14.9 | 28.4 | 29.2 | 29.2 |

It is flat, at 2,048 pages. With 1,000 rows a page, 100, 200, 400 and 800 pages take 12.7, 24.0, 46.5 and 91.7 MB. The tree with parent
links of the next table takes 65 MiB in Froglet and 2 in C, for the same reason: 32 trees were dropped, and none collected.

## What counting references costs

Millions of instructions to make, use and drop about a million things (`work`). C frees by hand. "Counted" is `shared_ptr` and
`Rc`, with weak pointers for the links that go back; the other columns have one owner.

| work | C | C++ | C++, counted | Rust | Rust, counted | Froglet | without the collector |
|---|---:|---:|---:|---:|---:|---:|---:|
| 32 trees of 32,767 nodes, counted by a walk | 455 | 518 | 549 | 473 | 524 | 997 | 600 |
| 100 chains of 10,000 links | 397 | 466 | 516 | 434 | 478 | 780 | 465 |
| a chain of 1,000 walked 1,000 times | 14 | 17 | 27 | 20 | 30 | 20 | 21 |
| 1,000 lists of 1,000 objects | 426 | 443 | 525 | 444 | 485 | 314 | 315 |
| 1,000 objects put in 1,000 other lists | 30 | 30 | 64 | 32 | 48 | 65 | 68 |
| 100 maps of 10,000 objects | 469 | 987 | 1,083 | 752 | 803 | 663 | 662 |
| 32 trees with links to the parent | 479 | 574 | 570 | 508 | 550 | 255 | 255 |
| 10,000 rings of 100, linked both ways | 442 | 508 | 530 | | 517 | 968 | 383 |
| a million short texts | 1,319 | 335 | | 813 | | 317 | 316 |
| a queue of 1,000 objects, a million through it | 418 | 460 | 528 | 444 | 494 | 281 | 282 |

- The last column has `FROGLET_GC_THRESHOLD=100000000`: nothing is collected, and what is a cycle is not freed.
- A reference put in a list and dropped with it costs some 35 instructions more than in C, as `shared_ptr` does. A walk along a
  chain counts nothing: the compiler removes it.
- The trees with links to the parent are cheap because none of them is freed (above). Collected as they should be, they
  cost 835.
- C's texts are slow because of `snprintf`. The `shared_ptr` of a program without threads does not count atomically here.

Peaks of the same programs, in MiB:

| work | C | C++ | C++, counted | Rust | Rust, counted | Froglet |
|---|---:|---:|---:|---:|---:|---:|
| trees | 1.4 | 1.4 | 2.9 | 1.5 | 2.0 | 3.2 |
| chains | 1.1 | 1.1 | 1.4 | 1.1 | 1.2 | 2.5 |
| walk | 0.9 | 0.9 | 1.0 | 0.9 | 0.9 | 1.1 |
| objects | 1.0 | 1.0 | 1.1 | 1.1 | 1.1 | 1.4 |
| shared objects | 1.0 | 1.1 | 1.1 | 1.1 | 1.1 | 1.4 |
| maps | 2.2 | 2.0 | 2.4 | 2.4 | 2.6 | 3.1 |
| trees with parents | 1.9 | 1.9 | 3.4 | 1.9 | 2.9 | 65.0 |
| rings | 0.9 | 0.9 | 0.9 | | 0.9 | 1.8 |
| texts | 1.0 | 1.1 | | 1.1 | | 1.4 |
| queue | 0.9 | 0.9 | 1.0 | 0.9 | 1.0 | 1.4 |

## The kernels of the suite

`run.py` now gives the peak of each program beside its time. Seven of its 39 kernels were run to try it (one round for four, two for
three); a run of all of them is still to do. MiB:

| kernel | Froglet | C | C++ | Rust |
|---|---:|---:|---:|---:|
| integer | 1.5 | 1.2 | | 1.4 |
| allocation | 1.5 | 1.2 | | 1.4 |
| list | 7.4 | 7.8 | | 8.0 |
| particles | 1.6 | 1.2 | | 1.5 |
| map-int | 1.7 | 1.2 | 1.4 | 1.7 |
| sort | 2.0 | 1.7 | 2.1 | 1.9 |
| strings | 1.5 | 1.2 | | 1.4 |

Most of these kernels hold little: what shows is the runtime itself, some 0.3 MiB.

## What is worth doing, in this order

First what grows without end, whatever the gain:

1. Take the error off the stack of caught errors on every way out of a handler (177 bytes a round).
2. Take a failed future out of `froglet_failed_futures` once somebody has observed it (330 bytes a round).
3. Close the world of a worker at the end of `froglet_worker_main`, before its thread ends. Tried on a copy of the runtime: 800
   workers of 5,000 texts go from 26.3 to 4.3 MB, 1,600 from 48.9 to 5.0.
4. Let go of a worker's handle when it is joined (768 bytes a worker: what still grows once the third is done).

Then what was tried on copies of the runtime, or of the code of one program, and measured:

5. **Run the collector on bytes too**: when the world holds twice what the last collection left, and 4 MiB at least. The trees
   with parents go from 68.2 to 9.6 MB, 800 pages of 1,000 rows from 91.7 to 7.0. Those programs pay for the collections they did not
   have (258 to 835 million instructions, 481 to 926). The others did not move, but closures: 1,162 to 1,260 million, 98 to
   103 MB.
6. **A constructor that takes over the argument its caller gives up**: no count up, no count down, no candidate. The 100 chains go from 785
   to 318 million instructions, below C's 397, and from 2.6 to 1.6 MB; the 32 trees from 1,006 to 782. Done by hand in the LLVM code
   of `work.flet`; the way out through an error was not written.
7. **Large blocks asked from the system and given back to it**, and no cache for a table left by growth: half of the peak of a
   map or a set (64.4 to 32.3 MiB, 48.8 to 24.7), a third of a map of texts. The caches have their use for blocks taken again
   and again: with both off, 100 maps of 10,000 objects take 691 million instructions instead of 664, and 198 to 219 million cycles
   instead of 175 to 179.

Then what was only worked out, from the sizes of the cells:

8. Fields of 8 bytes: 24 bytes less of 83 for an object of 3 fields, 32 of 99 for one of 4 Bools, 16 of 58 for a link.
9. References of 8 bytes in a list: 8 bytes less for each element that is not a number (51 to 43 for an object of 1 field).
10. Texts that take the room they need: 16 bytes less of 83, and of 178, when they come from a template.
11. A closure that captures only numbers, texts and Bools is on no cycle: not a candidate. At most 360 of the 1,162 million
    instructions of the closures.
12. Release the collections by the queue, as objects are: for the depth, not for the memory.

## What was not measured

Linux and Windows; C# beyond the ten shapes above; the peaks of the other 32 kernels; threads that share a peak; a program that
runs for hours.
