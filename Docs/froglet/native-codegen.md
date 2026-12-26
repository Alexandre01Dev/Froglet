# Native code generation: typed paths in FletLlvm's full emitter

`frog build --native` compiles a program's bytecode to LLVM IR with `Tools/FletLlvm/Ir/FullEmitter.flet` (the
full emitter), then clang links it with the C runtime (`Froglet/Native`, `Tools/FletLlvm/runtime/fletllvm-full-rt.c`).
Every value is a 16-byte `FrogletValue` (a 64-bit payload, a kind byte, an auxiliary byte). Until 2026-12-19 every
local lived in a cell array, every operand in a stack slot, and every operation was a runtime call followed by a
status test. The emitter now writes typed code where it can, and keeps the runtime's call as the path for every
other case, so a program behaves exactly as before: the virtual machine's rules for overflow, division by zero,
NaN, equality and truthiness are kept by construction, not by trusting declared types.

## Locals (stage 1)

- A local that is never captured, never referenced (`CreateLocalReference`) and never given a fresh cell is a
  plain local: an `alloca` of its own (`%l<k>`), which LLVM promotes to SSA registers. The others keep their place
  in `%locals`, numbered among themselves (`cellLocalsOf`).
- A function of more than 1500 instructions (`largeFunction`) keeps every local in `%locals`: LLVM's register
  allocator grows faster than linearly with the values live across a function's blocks, and the frog's largest
  function, with 124 locals in registers, took its unit from 13 s to some 250 s of clang.
- A parameter the body never assigns is borrowed: read once from the arguments (`%a<k>`), with no retain and no
  release. The caller keeps its count for the whole call; the closure trampoline and the runtime's hooks retain
  their arguments, so a C callback can hand values to such a function too.
- Retain and release work on values, not addresses, so no local's address reaches the runtime. A retain is inline
  (`@fl_retain`: the counted kinds, the count at the start of the cell). A release tests for a scalar inline and
  calls `fletllvm_release_parts` for anything else (`@fl_release_v`): releases are many in a unit, and inlining
  the whole of `froglet_release` at each one tripled the frog's compile time.

## A virtual operand stack (stage 2)

Inside a basic block the emitter keeps the operand stack in the code it writes (`VEntry`): an entry is owned in its
slot, owned in its slot with its value known, borrowed from a plain local or a parameter (no count of its own), or a
scalar known as an SSA value. At a block boundary (a jump or catch target, what follows a conditional jump) every
entry is in its slot and owned, as the code before this had it.

- Locals load as borrowed values and store as moves; a borrowed value is retained only when it must outlive its
  local (it is stored, returned, or the local is assigned while the value is still on the stack).
- Null, Bool, Int and Float constants are literals in the code; a unit's cache key carries their values.
- `+ - * / %`: two Ints are computed inline with LLVM's overflow intrinsics; an overflow, a zero divisor or the
  most negative value divided by -1 takes the slow path, which is the runtime's operation and reports the error.
  Two Floats are computed inline, but for a zero divisor and the remainder. Any other pair goes to the runtime.
- `< <= > >=` of two Ints or two Floats are a compare (ordered: NaN is none of them); `==` and `!=` are inline
  when either side is null or both are a Bool or both an Int. Conditional jumps, `!` and truthiness test a Bool's
  bit, an Int's or a Float's value inline, and ask the runtime for a String.
- An operation that only reads an operand (calls, field and index reads, iteration) gets a borrowed operand lent:
  copied into its slot without a count, and the slot cleared right after the call, before the status test.

## Fields (stage 3)

A field read or write of an object whose class is exactly the field's class (by the number in its header, stage 5) is a load or a store at the field's offset, with the retain and release it needs; a
subclass, a value that is not an object, or a class registered elsewhere takes the runtime's path. The offsets the
emitter relies on are checked by `_Static_assert`s in `fletllvm-full-rt.c`.

## Direct calls and returns (stage 4)

- At a direct self-call with one borrowed integer argument and an integer result, an initial comparison
  against a constant can settle the result. If the matching branch returns just the argument or a literal
  integer, the caller uses that value. It evaluates the argument once and keeps the ordinary call and error
  checks on the other branch. Captures, addressable locals, conversions and dynamic return checks prevent
  this shortcut. The analysis uses the same facts in a whole module and in each compilation worker.

- A recursive function such as `return if (p == null) 0 else p.weight + sum(p.left) + sum(p.right);`
  can use the literal result directly for a null child. The caller keeps the root alive. When the only calls
  are to the same reader and no field can be changed during the traversal, each call borrows its child
  without adjusting its reference count. Shared children are still visited once per edge. Integer overflow
  and errors from non-null calls follow the ordinary error paths.

- An integer function starting with `if (n < k) { return n; }` and returning
  `f(n - a) + f(n - b)` can use a loop. The comparison can also be `<=`, the
  first return can be an integer constant, and the final operator can also
  be `-` or `*`. Both lags must be between one and eight, with at least one
  equal to one. This makes every intermediate index necessary. Each result
  is computed once, with at most eight previous results in registers. The
  emitter proves the index arithmetic fits, keeps operand order, and reports
  arithmetic overflow at the original operator. It requires two direct
  self-calls, no captures, no other work and no dynamic conversion.

- Every function has two entries. Its code is the direct entry, `@flcall_<symbol>(ptr %mod, ptr %env, ptr %status,
  i64, i64, ...)`, which takes each argument as two words (the payload, then the kind and auxiliary byte) and returns
  the result the same way, as `{ i64, i64 }`, in registers. The common entry `@<symbol>(ptr %mod, ptr %env, ptr
  %args, i32 %argc, ptr %ret, ptr %status)`, which the module's tables, closures, methods and the runtime's hooks
  call, reads the arguments where its caller put them and calls the direct entry.
- A `CallFlet` whose argument count is the callee's parameter count calls the direct entry with the operands' values
  as they are: a borrowed or scalar operand is never stored, an owned one stays in its slot for the call and is
  released after it. The result is owned in the first operand's slot. A unit's cache key carries the callee's
  parameter count, which decides this. Any other `CallFlet` goes through the common entry as before.
- Arguments stay borrowed, as before: the caller holds them for the whole call. A failed call returns null.
- A `Return` releases the entries below it on the operand stack and jumps to the exit, which releases the locals.
  Only a failure, and falling off the end of the code, go through the epilogue that releases every stack slot and
  temporary. This relies on an invariant of the whole emitter: at an instruction boundary, a stack slot above the
  operand stack holds null or a scalar. A build of the emitter that traps at every `Return` where a slot or a
  temporary holds a counted value ran every probe without a trap.

## Reads in place (stage 4)

The runtime functions the kernels call most are written inline for their common case, with the runtime's function as
the slow path, so errors and every other case behave as before:

- `GetIndex` of a List of values by an Int within its bounds, and `GetIterationItem` of such a List at a position
  within its bounds with the version the loop started with: the element read in place and retained. A negative index,
  a list of bytes, a map, a string, and every error take the runtime's path.
- `GetRecordField` of a record whose definition has more fields than the index: the field read in place.
- `CheckType` against a type that only tests a value's kind (`Int`, `Bool`, `String`, `List<...>`, `Map<...>`,
  `Set<...>`, `Any`, `Number`, and the Float types): a value of that kind passes inline, and one known to pass costs
  nothing. Null, an Int a Float type converts, every other type and every failure take the runtime's path. The
  classification mirrors `fletllvm_classify_type`; a unit's key carries it for each `CheckType`.

The offsets and kinds these paths read are checked by `_Static_assert`s in `fletllvm-full-rt.c`.

## References that are never values (stage 4)

A compound assignment to an element or a field (`xs[i] += 1`, `this.n *= 2`) and a plain assignment to one compile to
a reference: `CreateIndexReference` or `CreateObjectFieldReference`, then (for a compound assignment) `Duplicate` and
`LoadReference`, the right-hand side, and `StoreReference` or `StoreReferenceDiscard`. The runtime makes a reference
object for each, and frees it right after.

- `virtualReferences` finds the references whose only use is that store: in the same basic block, outside any `try`,
  with no jump, return or throw between, and no other instruction consuming the reference. A call in the right-hand
  side is fine: the parts are held for it as the runtime's reference would hold them. Such a reference is not made.
  Its parts (the container and the index, or the object) move to two allocas of the function, `%rt<site>` and
  `%rk<site>`, and a reference entry (state 4) stands for it on the virtual stack.
- `LoadReference` of that entry reads what `GetIndex` or `GetObjectField` of the parts would, in place for a List of
  values by an Int within its bounds or an object of the field's own class, through `fletllvm_get_index` or
  `fletllvm_get_field` otherwise.
- `StoreReference` writes what `SetIndex` or `SetObjectField` would: in place for those same cases (moving a list's
  version on, as `fletllvm_set_index` does, so a loop over it still fails with `FLET2504`), through the runtime's
  function otherwise. The parts are released there; the epilogue releases them too, for a failure in between.
- Making a reference has no check of its own, so not making it changes no error: an index out of bounds or a missing
  key still fails at the load or the store, with the same code.

## More inline paths (stage 4)

- `Equal` and `NotEqual` of two Floats compare them inline as `froglet_eq_f64` does: NaN equals NaN, and the two
  zeroes are equal.
- `GetIterationCount` of a List with the version the loop started with reads its count in place.
- `GetNativeProperty` `length` or `isEmpty` of a List reads its count in place; a unit's key carries whether the name
  is one of them.
- `CallNativeMethod` `add` (or `push`) with one argument on a List of values with room for it stores the argument at
  its end in place and moves its count and version on, as `fletllvm_list_append_val` does; an owned argument's count
  moves into the list. A full list (which must grow), a list of bytes, a Set and every other receiver take
  `fletllvm_call_native_method`. A unit's key carries whether the name is one of them.
- `CheckType` against any other type (a class, a record, an enum, an optional or generic type) remembers, in a
  global of its site, the last class or definition that passed it: an object, a record or an enum value with that
  class or definition passes again without a call. This is the answer `fletllvm_matches_type_const` caches too,
  which depends only on the class or definition, and those never change once registered. Null, scalars and every
  other value take `fletllvm_check_type`, which also fills the global when a cell passes.

## What is known of the whole program (stage 5)

The stages above look at one function. `Ir/Kinds.flet` runs the whole program over facts, a small number for what a
value can be: its kind, whether it can be null, and which class, record, enum, list or closure it is. Every place that
holds values (a local that something can reach, a field, a global, the elements of a list, a function's result) has a
fact too, and places that share values are joined. The analysis only follows what it sees: a value that goes to code it
does not know (a callback of the runtime, an extern function, another thread) makes its places hold anything.

- A value whose kind is known goes by one word, a Float in a floating-point register. A record, an enum or a struct whose
  parts are few and plain is held by its parts, in registers, and as a result (`Facts.recordParts`, `enumParts`,
  `structParts`). An enum's tag is one more than its variant, 0 for null, so that a match is a table.
- A list of Ints, Floats, Bools or records of these holds them one after the other without their kinds, and a Map, a
  Set, a Deque, a PriorityQueue, a sorted, persistent or slot map holds its keys and values the same way. The form is a
  number (`Kinds.typed`), the same in the emitter and in `runtime/fletllvm-collections.h`.
- A field of an object, and a part of a record or an enum value in a cell, takes 8 bytes when all the program puts in it has
  one kind, and 16 bytes with its tag otherwise (`Kinds.layouts`). What may be absent is then a null
  address, so an Int or a Float that may be null keeps its tag. An enum value keeps its variant in the byte of its address
  that no system uses. The module gives the runtime the same table (`fletllvm_mod_places`, `FrogletPlace` in
  `Froglet/Native/froglet-rt.h`), for what goes through every cell: the counts, the cycle collector, equality, hashing,
  printing and parcels between threads. Writing a value of another kind there, which only a mistake of the analysis could
  do, ends the program with a message.
- The header of an object, a record or an enum value takes 8 bytes: its count, the cycle collector's state, and the number of
  its type in `froglet_definitions` (`FROGLET_SHORT_CELLS` in `Froglet/Native/froglet-rt.h`). The classes come first, a class
  followed by those that extend it, then the records, then the variants of the enums (`FullEmitter.classOrder`,
  `fletllvm_number_types`): `is` compares the number with one range, and reads nothing else. A program has at most 65,504
  types. The runtime files compiled without that option keep the header of 16 bytes, for the C# compiler.
- With the same option a String's header takes 16 bytes and its units come right after it, so one of 16 units or fewer
  takes 32 bytes. Without it the header takes 40 and points to the units, which a constant of the C# compiler has elsewhere.
- `Ir/Constructors.flet` finds the fields that every constructor sets before anything can read them: their first null is
  not a value of the program, and they take 8 bytes without being called absent.
- A List whose elements all have a cell and one kind (Strings, objects, records, enum values, lists, maps, functions) holds
  their addresses, 8 bytes each, null as no address (`Kinds.addressForm`, `FROGLET_BY_ADDRESS` in `froglet-rt.h`). An enum
  value keeps its variant in its address there too. A list the runtime made with whole values is turned into one in place,
  when nothing else holds it (`fletllvm_list_as`). The other collections hold such elements as whole values, 16 bytes.
- The cycle collector only looks at values whose type can be part of a cycle (`Kinds.markPlain`): a cycle needs something
  that changes after it is made. A record and an enum value never do, nor does a field that only a constructor sets while
  nothing else has the object (`Constructors.settles`). A chain or a tree built from its ends costs the collector nothing.
- A method call whose receiver can only be of a few classes compares its class and calls each method directly.
- An Int that is never below 0 (`Kinds.isNatural`) needs no path for an index counted from the end.
- A fresh local list filled by one `add` per iteration of `0..N` can start with
  room for `N` elements (4 to 4096) when its only other use is iteration.
  The logical count starts at zero. Constructors, appends, version changes
  and error paths still run in order, even when a constructor fails partway.
- A list moves its version only where a loop or a sort looks at it (`Kinds.cellWatched`), and a loop looks at it only when
  what it runs may change a collection (`Frames.still`).

Before that, `Ir/Globals.flet` rewrites the code for what the top-level code tells of its global variables:

- One that nothing can read before the top-level code gives it its value is never null. The code is followed in order from
  its start; a call or a closure may run what it names, and once an object is made, any method.
- One that is given a constant there and nothing else ever is that constant wherever it is loaded.
- One that only the top-level code uses, in a loop, is a local of that code. A loop written outside any function then
  costs what it costs in a function.

`FROG_CHECK_KINDS=1` has the program check each value whose kind is taken for granted when it is loaded.

## What stays in a function's frame (stage 6)

`Ir/Frames.flet` finds the objects, function values, captured variables, small lists, slices and Strings that never
leave the function that makes them, and the locals that need no count. They then take no heap:

- An object or a function value is an `alloca`, which LLVM splits into registers.
- A String gets 96 bytes of room there (`textRoom`). A longer one goes to the heap, so it is counted all the same. One made
  only to be added to is added to where it is (`Frames.grown`).
- A thing stays only when nothing can still hold what the same instruction made before. What is not sure is in the heap.

A map or a set that takes a key built in a frame copies it (`froglet_map_keep_key`), and so does a reference by key.

## The runtime's functions in the program (stage 7)

`runtime/fletllvm-inline.c` holds the short functions of the collections and of Strings (`fletllvm-collections.h`,
`fletllvm-texts.h`). The toolchain compiles it once to bitcode and gives it to clang at -O2
(`-mlink-builtin-bitcode`), which writes them in the code that calls them; the rest of the work is in the runtime's
functions named with `_any`. When clang cannot, or on Windows, the program calls the runtime's own copies.

A program that names no worker function is linked with a runtime built without `FROGLET_RT_WORKERS`: its state is then
plain variables, not a thread's own.

The frog that builds the next one may be older: it writes its own code and links it with the runtime files of the tree. Such
a frog does not say `FROGLET_SHORT_CELLS`; the runtime then keeps the long header, and `fletllvm-older.h` the functions whose
parameters have changed since.

A program holds what it names of the runtime, and no more: each native function, each method and property of the runtime's
values, and what makes each kind of collection is a function of its own (`FLETLLVM_NATIVE`, `FLETLLVM_METHOD_NAMES`), which
the code calls by its name; the linker drops the others. What the runtime does with a Deque, a PriorityQueue, a sorted, a
persistent or a slot collection is in a table that the function which makes an empty one fills in (`fletllvm_family_of`), and
futures and JSON have a hook of the same kind. Such a hook must not be `static`: clang would call the one function it is ever
given, and every program would hold it. The functions that find a native or a method by its number are for older frogs; for
today's code they serve the names that have no number.

What a program knows of itself is data: `emitModuleInit` writes its constants, functions, classes, enums and records as one
block of bytes (`TableWriter`), with the addresses of its functions beside it, and `fletllvm_mod_load` reads it when the
program starts. Where the code fails, it calls a function that takes the values as words and always fails
(`fletllvm_fail_element` and the others): what displays any value is only in a program that displays one.

The linker leaves out what the program does not reach: `-dead_strip` on macOS, `--gc-sections` on Linux, where each function
and each table has a section of its own; on Windows it does so unasked. The names local to an object go too, but in a `--dev`
build. Only Windows keeps the tables that say how to unwind a function: nothing unwinds through one, a failure being a status
that is returned (`linkFlags`, `runtimeFlags`, `Facts.unwinds`).

In a program of one unit, and for a function that only its unit calls, the direct entry is `internal`: clang writes it in
its callers and drops it.

## Errors

`Error("CODE", "text")` of two constants is one cell, made once. A throw keeps the very Error it was given
(`fletllvm_thrown`) and the handler receives it (`fletllvm_catch`).

A bare `throw;`, and the end of a `finally` that an error went through, throw the error of the handler they are in. The
bytecode only says "the one caught last". `Ir/Handlers.flet` gives each such handler a local that holds its error, before
anything is worked out: a handler left by `return`, `break` or `continue` leaves nothing behind, and what runs in a handler
does not change what it throws again. The runtime's stack of caught errors is only for code whose handlers the pass cannot
tell apart, which the compiler does not write.

## Measures


See `HANDOVER-typed-codegen.md` for the parity runs, the fixed point and the times measured on the author's PC.

On 24 December 2026, on an Apple M2 (macOS 26.1, clang 22.1.8), the geometric mean of the 39 kernels of
`Tools/FrogletBenchmarks` was 0.758 of the time of the hand-written C, in cycles, where the frozen C# frog's programs took
0.784 in the same run. The generator of 22 December took 7.5 over the 36 kernels it could run.
