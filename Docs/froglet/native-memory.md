# The memory of native programs, against C, C++, Rust and C#

Measured on 2026-12-24 on an Apple M2 (8 threads, 16 GB, macOS 26.1), at commit `fdbfd8696`: what each value takes, what a program
holds at its peak and gives back, and what counting references costs. The column "was" is the same measure at `aa0d5ba2f`, the
day before, when nothing had been done for memory yet: the study of that day named what to change, and the last section says
what is left of it.

Compilers: clang 22.1.8 (Froglet's code and runtime), Apple clang 17.0.0 (C and C++), rustc 1.100.1, .NET SDK 10.0.405; `-O2`, and
`-C opt-level=3` for Rust.

## In short

- Numbers, records and objects take in Froglet what they take in C; a link, a text, a list or a closure takes 1.5 to 3.5 times
  that. All take as much as in Rust with `Rc` or less, but closures, objects of Bools, priority queues and sorted maps. A map
  of Ints takes less than half of what it takes in the three.
- There is no garbage collector that stops the program to look at everything. A value goes when the last thing that holds it
  lets go of it. Only values that can be on a cycle are looked at again, a few thousand at a time, to find the cycles.
- Making, using and dropping a million objects costs 0.6 to 1.3 times the instructions of `malloc` and `free` in C; cycles, which
  C is told how to free, 1.3 to 1.6 times. An object that exists already costs 2.8 times as much to put in one more list.
- Memory is flat in a steady state for each of the 33 shapes made and dropped again and again: cycles of every kind, errors,
  futures that failed, workers. Nothing is known to be kept for ever.
- Anything can be nested a million deep and dropped.
- Small blocks are still never given back to the system, nor used for another size.

## Run it again

```bash
python3 -I Docs/benchmarks/languages/memory.py --frog <frog>        # the tables of this page
python3 -I Docs/benchmarks/languages/memory.py --frog <frog> --only rounds --shapes catch-return,worker-texts
python3 -I Docs/benchmarks/languages/run.py --frog <frog>           # the 39 kernels: times and peaks
```

The programs are in `Docs/benchmarks/languages/memory/`: `shapes`, `work` (each in Froglet, C, C++ and Rust), `phases` (Froglet
and C), `rounds`, `rounds-of-workers` and `depth` (Froglet). `peak.c` starts a program and reads its peak: the footprint on a
Mac, which counts what the system compressed or swapped out, the resident set on Linux. Costs are counts of instructions, not
times: the machine was very busy (load average 100 to 370). Two runs of the same program differ by up to 3 %.

## What each value takes

Bytes for each of a million, the empty program's peak taken off. A list of a million things has room for 1,048,576.

| shape | C | C++ | Rust | C# | Froglet | was | in Froglet |
|---|---:|---:|---:|---:|---:|---:|---|
| `Int` in a list | 10 | 16 | 10 | 20 | 10 | 11 | 8, in place |
| `Bool` in a list | 1 | 2 | 1 | 5 | 1 | 1 | 1, in place |
| `Int?` in a list | 18 | 32 | 18 | | 18 | 19 | 16, in place |
| record of 2 Floats in a list | 18 | 33 | 18 | | 18 | 18 | 16, in place |
| object of 1 field | 26 | 33 | 42 | | 26 | 51 | 8 in the list, 8 of header, 8 a field |
| object of 3 fields | 42 | 48 | 59 | 60 | 42 | 83 | 8 + 8 + 24 |
| object of 4 Bools | 26 | 33 | 42 | | 51 | 99 | 8 + 8 + 32: a Bool takes 8 bytes in an object |
| link of a chain | 16 | 16 | 32 | 34 | 24 | 58 | 8 + 16 |
| node of a tree | 17 | 17 | 34 | 33 | 25 | 60 | 8 + 16 |
| record with a text | 42 | 64 | 59 | 59 | 42 | 83 | 8 + 8 + 24; the text is shared |
| enum with 1 or 2 Floats | 42 | 49 | 58 | 46 | 31 | 59 | 8 + 8, and 8 for each value it holds |
| text of 11 characters | 26 | 49 | 56 | 69 | 42 | 83 | 8 + 16 of header + 16 of room for 11 |
| text of 102 characters | 123 | 162 | 251 | | 139 | 178 | 8 + 16 + the units |
| list of 3 Ints | 50 | 82 | 91 | | 83 | 99 | 8 + 48 of header + 24 |
| empty list | 18 | 49 | 59 | | 58 | 67 | 8 + 48 |
| closure over an Int | 26 | 65 | 50 | | 90 | 98 | |
| `Map<Int, Int>` | 71 | 58 | 72 | 59 | 26 | 66 | the table, and nothing left by growth |
| `Map<String, Int>` | 83 | 74 | 154 | 119 | 58 | 131 | the table and the texts |
| `Set<Int>` | 35 | 59 | 38 | | 19 | 50 | |
| `Deque<Int>` | 10 | 8 | 10 | | 10 | 17 | |
| `PriorityQueue<Int>` | 18 | 33 | 18 | | 26 | 26 | 24 |
| `SortedMap<Int, Int>` | | 48 | 25 | | 30 | 30 | |
| `SlotMap<Int>` | | | | | 25 | 35 | |
| `PersistentList<Int>` | | | | | 9 | 10 | |
| `PersistentMap<Int, Int>` | | | | | 34 | 36 | |
| the empty program, KiB | 864 | 848 | 912 | 21,168 | 1,136 | 1,120 | |

- C++ holds its objects by `unique_ptr` and Rust by `Rc`. C has one `malloc` an object. The C# column was measured the day before,
  by a program that is not in the repository, and has only the shapes it had.
- A list of values of one kind that have a cell holds an address of 8 bytes for each. The other collections, and a list of
  values of several kinds, hold 16.
- A field takes 8 bytes when all the program puts in it has one kind, 16 otherwise.
- Macs give 16 bytes at least for a `malloc`, by steps of 16. Froglet's small blocks have a size every 8 bytes, up to 256.

How these cells are laid out: `Docs/froglet/native-codegen.md`, stage 5.

## Peaks, and what is given back

What is held at each step, in MiB: a million things (8 million Ints in the list and in the deque) are made, removed or cleared,
made again, dropped; then a million objects of 4 fields are made (`other`), and dropped.

| shape | full | removed | cleared | refilled | dropped | other | end | full, was |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Ints, C | 64.0 | | 64.0 | | 64.0 | 102.4 | 23.5 | |
| Ints, Froglet | 64.5 | | 64.5 | | 64.5 | 112.4 | 112.4 | 64.6 |
| objects of 2 fields, C | 26.0 | | 26.0 | 41.3 | 23.4 | 61.8 | 22.3 | |
| objects of 2 fields, Froglet | 34.0 | | 34.0 | 34.0 | 34.0 | 74.2 | 74.2 | 64.5 |
| texts, C | 25.9 | | 25.9 | | 25.9 | 64.3 | 38.8 | |
| texts, Froglet | 41.6 | | 41.6 | | 41.6 | 79.9 | 79.9 | 79.8 |
| `Map<Int, Int>`, Froglet | 26.2 | 24.2 | 24.2 | | 24.2 | 64.9 | 64.9 | 64.3 |
| `Deque<Int>`, Froglet | 64.5 | 64.5 | | | 64.5 | 110.4 | 110.4 | 126.6 |

- An emptied list, map or deque keeps its table: `clear()` and `remove` give nothing back. Refilling it takes no new memory.
- Dropping the list gives its table back to `malloc`. The Mac's `malloc` keeps it, in C as in Froglet.
- Small blocks (every object, text, record and small list) stay in the lists of their size. A million dropped objects of 24
  bytes are not used for objects of 40: a program holds, for each size, the most it ever had of it. In C, the same program
  falls back to 22 MiB, and to 1.3 with that cache of `malloc` off.

In a steady state the footprint is flat. Peaks in KiB, and the instructions of a round:

| shape | after 10,000 rounds | after 40,000 | instructions |
|---|---:|---:|---:|
| nothing | 1,312 | 1,296 | 0 |
| a queue of 1,000 objects, one in, one out | 1,632 | 1,632 | 649 |
| a cache of 1,000 lists by text, one in, one out | 1,808 | 1,824 | 1,541 |
| a text made of 20 pieces | 1,744 | 1,728 | 6,869 |
| a list of 20 objects sorted, filtered, mapped | 1,408 | 1,408 | 37,220 |
| 5 closures that change what they captured | 1,728 | 1,712 | 4,272 |
| an error thrown and caught | 1,360 | 1,344 | 2,948 |
| an async call awaited | 1,744 | 1,760 | 7,395 |
| `return` from a handler | 1,328 | 1,360 | 2,504 |
| `break` out of a handler | 1,328 | 1,344 | 2,435 |
| `continue` in a handler, twice a round | 1,360 | 1,344 | 4,706 |
| a failed future, awaited and caught | 1,776 | 1,760 | 11,614 |

A program that starts 200 workers one after the other peaks at 2,224 KiB, and one that starts 800 too; when each makes 5,000
texts, both stay under 4,100. The day before, a handler left by `return`, `break` or `continue` kept its error (177 bytes a
round), a failed future was held until the program ended (330), and a worker left 2.4 KB or more behind it.

### Cycles

Nineteen kinds of cycles are made and dropped 10,000 and 40,000 times, and all are flat: through an object, a ring of 201, a list,
a map, a set, a deque, a priority queue, a sorted map, a slot map, the persistent collections, `Any`, closures, captured lists,
listeners, records, enums, errors, futures, and pages of 100 rows that know their page.

The collector runs when 4,096 values that may be on a cycle wait, or when the program holds 8 MiB and twice what the last
collection left. The pages hold 11.9 MB at most, where they held 29.2 when only the count decided.

### How deep a structure can be dropped

A million levels of any structure nested in itself can be dropped: objects, records, enum values, lists, closures, futures, maps,
sets, deques, priority queues, sorted maps, slot maps, persistent lists and maps. The day before, a collection stopped between
116,000 and 259,000 levels. A chain of `unique_ptr`, `shared_ptr`, `Box` or `Rc` left to its destructor stops at 258,554.

## What counting references costs

Millions of instructions to make, use and drop about a million things (`work`). C frees by hand. "Counted" is `shared_ptr` and
`Rc`, with weak pointers for the links that go back; the other columns have one owner.

| work | C | C++ | C++, counted | Rust | Rust, counted | Froglet | was |
|---|---:|---:|---:|---:|---:|---:|---:|
| 32 trees of 32,767 nodes, counted by a walk | 459 | 521 | 551 | 475 | 527 | 517 | 997 |
| 100 chains of 10,000 links | 396 | 466 | 516 | 433 | 480 | 365 | 780 |
| a chain of 1,000 walked 1,000 times | 14 | 18 | 27 | 21 | 32 | 20 | 20 |
| 1,000 lists of 1,000 objects | 427 | 444 | 526 | 446 | 488 | 317 | 314 |
| 1,000 objects put in 1,000 other lists | 29 | 29 | 66 | 33 | 50 | 81 | 65 |
| 100 maps of 10,000 objects | 472 | 992 | 1,083 | 755 | 803 | 612 | 663 |
| 32 trees with links to the parent | 480 | 574 | 567 | 509 | 549 | 610 | 255, not freed |
| 10,000 rings of 100, linked both ways | 445 | 509 | 534 | | 519 | 717 | 968 |
| a million short texts | 1,319 | 334 | | 822 | | 336 | 317 |
| a queue of 1,000 objects, a million through it | 415 | 458 | 525 | 442 | 490 | 257 | 281 |

- A tree or a chain built from its ends is on no cycle, which the compiler sees: the collector never looks at it.
- A walk along a chain counts nothing: the compiler removes it.
- The trees with links to the parent and the rings are cycles. In C, C++ and Rust the program says how to free them; in Froglet the
  collector finds them, and that is the price.
- C's texts are slow because of `snprintf`. The `shared_ptr` of a program without threads does not count atomically here.

Peaks of the same programs, in MiB:

| work | C | C++ | C++, counted | Rust | Rust, counted | Froglet | was |
|---|---:|---:|---:|---:|---:|---:|---:|
| 32 trees of 32,767 nodes, counted by a walk | 1.4 | 1.4 | 2.9 | 1.4 | 1.9 | 1.8 | 3.2 |
| 100 chains of 10,000 links | 1.0 | 1.0 | 1.4 | 1.1 | 1.2 | 1.3 | 2.5 |
| a chain of 1,000 walked 1,000 times | 0.9 | 0.8 | 0.9 | 0.9 | 0.9 | 1.1 | 1.1 |
| 1,000 lists of 1,000 objects | 1.0 | 1.0 | 1.1 | 1.1 | 1.1 | 1.3 | 1.4 |
| 1,000 objects put in 1,000 other lists | 1.0 | 1.0 | 1.1 | 1.1 | 1.1 | 1.3 | 1.4 |
| 100 maps of 10,000 objects | 2.2 | 2.0 | 2.4 | 2.4 | 2.6 | 2.1 | 3.1 |
| 32 trees with links to the parent | 1.9 | 1.9 | 3.4 | 1.9 | 2.9 | 12.8 | 65.0 |
| 10,000 rings of 100, linked both ways | 0.9 | 0.8 | 0.8 | | 0.9 | 1.6 | 1.8 |
| a million short texts | 1.0 | 1.1 | | 1.1 | | 1.3 | 1.4 |
| a queue of 1,000 objects, a million through it | 0.9 | 0.9 | 0.9 | 0.9 | 1.0 | 1.4 | 1.4 |

## What is left to do

In the order of what these tables show:

1. **A Bool or a small number of one byte in an object**: 4 Bools take 32 bytes there, where C takes 4.
2. **Small blocks given back, or used for another size**: a program that made a million small objects keeps their room.
3. **Closures**: 90 bytes for one that holds an Int, where Rust takes 50.
4. **The cost of cycles**: 1.3 to 1.6 times the instructions of C.
5. The collections other than lists hold 16 bytes for an object or a text, where 8 would do.

## What was not measured

Linux and Windows; C# beyond the ten shapes above; threads that share a peak; a program that runs for hours.
