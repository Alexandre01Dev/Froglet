# What each backend does with the probes

Written by `table.sh` (README.md). Reference: the C# virtual machine (`frog run --vm`), whose output is
`probes/<name>.expected`. Columns: `il` the C# IL tier, `c` the C# C backend, `llvm` the Froglet-written
compiler with FletLlvm, `fletvm` the Froglet-written compiler with FletVm, `jvm` the Froglet-written compiler
with FletJvm and java.

| probe | il | c | llvm | fletvm | jvm |
|---|---|---|---|---|---|
| async-await-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-chain | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-detach-order | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-duration | same | same | same | same | same |
| async-future-all | same | differs | same | same | refused at compile time (FLETJVM1001) |
| async-future-any | same | refused at compile time (FLETC1501) | same | same | refused at compile time (FLETJVM1001) |
| async-future-from | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-loop-await | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-print-future | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-resolved-failed | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-then | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-try-catch | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-uncaught-in-detached | same | same | same | same | refused at compile time (FLETJVM1001) |
| async-unobserved-error | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-abstract | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-basic | same | same | same | same | same |
| class-cast-fail | same | differs | same | same | refused at compile time (FLETJVM1001) |
| class-cast-null | same | differs | same | same | refused at compile time (FLETJVM1001) |
| class-default-arguments | same | same | same | same | same |
| class-equals-hash | same | differs | same | same | refused at compile time (FLETJVM1001) |
| class-error-subclass | differs | same | same | same | refused at compile time (FLETJVM1001) |
| class-function-field | same | same | differs | same | refused at compile time (FLETJVM1001) |
| class-inheritance | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-interface | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-named-constructor | same | same | same | same | same |
| class-print-default | same | refused at compile time (FLETC1511) | differs | same | refused at compile time (FLETJVM1001) |
| class-private-readonly | same | same | same | same | same |
| class-reference-semantics | same | same | same | same | same |
| class-static | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-super-call | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-to-string | same | same | same | same | refused at compile time (FLETJVM1001) |
| class-type-test | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-arrow-and-typed | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-capture-after-change | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-capture-this | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-counter | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-higher-order | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-local-function | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-loop-capture | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-map-of-functions | same | crashes | same | same | refused at compile time (FLETJVM1001) |
| closure-print-function | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-recursion | same | same | same | same | same |
| closure-shared-capture | same | same | same | same | refused at compile time (FLETJVM1001) |
| closure-untyped-lambda-argument | same | same | differs | same | refused at compile time (FLETJVM1001) |
| deque-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| deque-pop-empty | same | differs | same | same | refused at compile time (FLETJVM1001) |
| enum-guard | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-in-list-contains | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-match | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-match-literal | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-nested-pattern | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-payload-equality | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-payload-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-plain | same | same | same | same | refused at compile time (FLETJVM1001) |
| enum-recursive | same | crashes | same | same | refused at compile time (FLETJVM1001) |
| enum-type-of | same | refused at compile time (FLETC1502) | same | same | refused at compile time (FLETJVM1001) |
| error-assert | same | same | same | same | same |
| error-catch-runtime-codes | same | same | same | same | refused at compile time (FLETJVM1001) |
| error-finally-order | same | same | same | same | same |
| error-finally-return | same | same | same | same | same |
| error-in-closure | same | same | same | same | refused at compile time (FLETJVM1001) |
| error-in-loop-continue | same | same | same | same | same |
| error-nested-try | same | same | same | same | same |
| error-print-object | same | refused at compile time (FLETC1511) | same | same | refused at compile time (FLETJVM1001) |
| error-rethrow | same | same | same | same | same |
| error-throw-catch | same | same | same | same | same |
| error-uncaught-custom | crashes | same | same | same | refused at compile time (FLETJVM1001) |
| error-uncaught | same | same | same | same | same |
| float-compare | same | same | same | same | same |
| float-format-interpolation | same | same | same | same | same |
| float-format-print | same | same | same | same | same |
| float-infinity | differs | same | same | same | same |
| float-math-functions | same | same | same | same | same |
| float-modulo-by-zero | differs | same | same | same | same |
| float-modulo | same | same | same | same | same |
| float-nan | same | same | same | same | same |
| float-overflow | same | same | same | same | same |
| float-round-floor-ceil | same | same | same | same | same |
| float-sum-average | same | same | same | same | same |
| float-tofixed | same | same | same | same | refused at compile time (FLETJVM1001) |
| float-to-int | same | same | same | same | refused at compile time (FLETJVM1001) |
| float-to-int-huge | same | differs | same | same | refused at compile time (FLETJVM1001) |
| fn-deep-recursion | same | same | same | same | same |
| fn-named-args | same | same | same | same | same |
| fn-overload | same | same | same | same | same |
| generic-enum | same | crashes | same | same | refused at compile time (FLETJVM1001) |
| generic-function | same | same | same | same | refused at compile time (FLETJVM1001) |
| generic-higher-order | same | refused at compile time (FLETC1510) | same | same | refused at compile time (FLETJVM1001) |
| generic-nullable-result | same | refused at compile time (FLETC1510) | same | same | refused at compile time (FLETJVM1001) |
| generic-record | same | same | same | same | refused at compile time (FLETJVM1001) |
| int-abs-min-max-clamp | same | same | same | same | refused at compile time (FLETJVM1001) |
| int-add-overflow | differs | same | same | same | same |
| int-comparisons | same | same | same | same | same |
| int-compound-assign | same | same | same | same | same |
| int-division-by-zero | differs | same | same | same | same |
| int-division-by-zero-uncaught | same | same | same | same | same |
| int-division-truncation | same | same | same | same | same |
| int-float-mix | same | same | same | same | refused at compile time (FLETJVM1001) |
| int-literal-forms | same | same | same | same | same |
| int-min-div-minus-one | differs | same | same | same | same |
| int-modulo-by-zero | differs | same | same | same | same |
| int-modulo-negative | same | same | same | same | same |
| int-mul-overflow | differs | same | same | same | same |
| int-neg-overflow | differs | same | same | same | same |
| int-overflow-uncaught | same | same | same | same | same |
| int-ranges | same | same | same | same | refused at compile time (FLETJVM1001) |
| int-range-step-zero | same | same | same | same | refused at compile time (FLETJVM1001) |
| int-sub-overflow | differs | same | same | same | same |
| int-to-float | same | same | same | same | same |
| int-to-text | same | same | same | same | same |
| list-basic | same | same | same | same | same |
| list-clone-alias | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-equality | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-find | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-fold-any-all | same | same | same | same | same |
| list-index-of-contains | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-index-out-of-range | same | differs | same | same | same |
| list-index-out-of-range-uncaught | same | same | same | same | same |
| list-join-numbers | same | refused at compile time (FLETC1510) | same | same | refused at compile time (FLETJVM1001) |
| list-loop-break-continue | same | same | same | same | same |
| list-map-filter | same | same | same | same | same |
| list-min-of-empty | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-modify-while-iterating | same | differs | same | same | same |
| list-negative-index | same | same | same | same | same |
| list-nested-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-of-bools-print | same | same | same | same | same |
| list-of-floats-print | same | same | same | same | same |
| list-of-functions | same | crashes | same | same | refused at compile time (FLETJVM1001) |
| list-of-nullables-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-pop-empty | same | differs | same | same | refused at compile time (FLETJVM1001) |
| list-range-loop | same | same | same | same | same |
| list-remove-at-out-of-range | same | differs | same | same | refused at compile time (FLETJVM1001) |
| list-remove | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-set-out-of-range | same | differs | same | same | same |
| list-slice | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-sort | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-sort-stable | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-sort-strings | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-sum-min-max | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-take-skip-flatmap | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-to-set | same | same | same | same | refused at compile time (FLETJVM1001) |
| list-while | same | same | same | same | same |
| list-zip-enumerate | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-class-keys | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-empty-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-enum-keys | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-float-keys | same | refused at compile time (FLETC1501) | same | same | refused at compile time (FLETJVM1001) |
| map-get-missing | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-index-missing | same | differs | same | same | refused at compile time (FLETJVM1001) |
| map-index-missing-int-key | same | differs | same | same | refused at compile time (FLETJVM1001) |
| map-index-missing-uncaught | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-int-keys | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-iterate | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-iterate-single | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-map-entries | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-modify-while-iterating | same | differs | same | same | refused at compile time (FLETJVM1001) |
| map-nested | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-of-lists | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-record-keys | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-remove-reinsert-order | same | same | same | same | refused at compile time (FLETJVM1001) |
| map-values-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| match-bool-float | same | same | same | same | same |
| match-int-string | same | same | same | same | same |
| match-statement-block | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-cast-any | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-check | same | differs | same | same | refused at compile time (FLETJVM1001) |
| null-coalesce | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-equality | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-field | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-interpolation | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-match | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-optional-loop | same | same | same | same | refused at compile time (FLETJVM1001) |
| null-safe-call | same | differs | same | same | refused at compile time (FLETJVM1001) |
| null-type-of | same | same | same | same | refused at compile time (FLETJVM1001) |
| num-type-of | same | same | same | same | refused at compile time (FLETJVM1001) |
| persistent-list-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| print-empty-line | same | same | same | same | same |
| print-float-edge | same | same | same | same | same |
| print-large-collections | same | same | same | same | same |
| print-negative-zero-int-float | same | same | same | same | same |
| print-separator | same | same | same | same | same |
| print-strings-in-collections | same | same | same | same | refused at compile time (FLETJVM1001) |
| print-str-of-all | same | same | same | same | refused at compile time (FLETJVM1001) |
| print-type-of-all | same | refused at compile time (FLETC1502) | same | same | refused at compile time (FLETJVM1001) |
| print-unicode | same | same | same | same | same |
| print-values | same | same | same | same | refused at compile time (FLETJVM1001) |
| priority-queue-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| priority-queue-pop-empty | same | differs | same | same | refused at compile time (FLETJVM1001) |
| priority-queue-ties | same | same | same | same | refused at compile time (FLETJVM1001) |
| record-basic | same | same | same | same | same |
| record-in-set | same | same | same | same | refused at compile time (FLETJVM1001) |
| record-nested-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| record-pattern | same | same | same | same | same |
| record-with | same | same | same | same | same |
| result-defer | same | same | same | same | refused at compile time (FLETJVM1001) |
| result-enum-error | same | same | same | same | refused at compile time (FLETJVM1001) |
| result-ok-err | same | same | same | same | refused at compile time (FLETJVM1001) |
| result-print | same | same | same | same | refused at compile time (FLETJVM1001) |
| result-question-mark | same | same | same | same | refused at compile time (FLETJVM1001) |
| set-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| set-iterate-filter | same | same | same | same | refused at compile time (FLETJVM1001) |
| set-modify-while-iterating | same | differs | same | same | refused at compile time (FLETJVM1001) |
| set-of-strings | same | same | same | same | refused at compile time (FLETJVM1001) |
| sorted-collections-empty | same | differs | same | same | refused at compile time (FLETJVM1001) |
| sorted-map-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| sorted-set-basic | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-actors-call | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-math-functions | same | same | same | same | same |
| std-parallel-all | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |
| std-parallel-map-blocking | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |
| std-parallel-map | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |
| std-parallel-sum | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |
| std-pool-for | refused at compile time (FLETIL1407) | same | same | refused at compile time (FLETVM02) | refused at compile time (FLETJVM1001) |
| std-streams-generate | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-streams-map-collect | same | differs | same | same | refused at compile time (FLETJVM1001) |
| std-sync-channel | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-sync-channel-producer | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-sync-channel-trysend | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-sync-semaphore | same | same | same | same | refused at compile time (FLETJVM1001) |
| std-workers-bands | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-bool-format | same | same | same | same | same |
| text-case | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-char-at | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-char-index-out-of-range | differs | refused at compile time (FLETC1503) | differs | same | refused at compile time (FLETJVM1001) |
| text-compare | same | same | same | same | same |
| text-concat | same | same | same | same | same |
| text-equality-in-collections | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-escapes | same | same | same | same | same |
| text-index-of | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-interpolation | same | same | same | same | same |
| text-join | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-length-unicode | same | same | same | same | same |
| text-multiline | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-replace | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-reverse | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-sort | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-starts-ends-contains | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-substring | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-substring-from | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-substring-out-of-range | same | differs | same | same | refused at compile time (FLETJVM1001) |
| text-substring-unicode | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-trim | same | same | same | same | refused at compile time (FLETJVM1001) |
| text-utf8-bytes | same | same | same | same | refused at compile time (FLETJVM1001) |

## Summary per backend

| backend | same | differs | refused at compile time | crashes | not built |
|---|---|---|---|---|---|
| il | 227 | 11 | 5 | 1 | 0 |
| c | 209 | 21 | 10 | 4 | 0 |
| llvm | 240 | 4 | 0 | 0 | 0 |
| fletvm | 239 | 0 | 5 | 0 | 0 |
| jvm | 76 | 0 | 168 | 0 | 0 |

## Gaps (every cell that is not `same`), with the first differing line (< expected, > got)

### il

- `class-error-subclass`: differs: `< error SAVE cannot save /y: busy < [exit 0] ` — C# IL tier (frozen): a subclass of Error that sets `this.code` fails with FLET3004
- `error-uncaught-custom`: crashes: `status 134: Unhandled exception. System.InvalidOperationException: Expected Error, found Object.` — C# IL tier (frozen): an uncaught Error subclass ends the process with a .NET InvalidOperationException
- `float-infinity`: differs: `< caught FLET2002 Division by zero. > caught FLET2002 Froglet division by zero. ` — C# IL tier (frozen): "Froglet division by zero." where the VM says "Division by zero."
- `float-modulo-by-zero`: differs: `< caught FLET2002 Division by zero. > caught FLET2002 Froglet division by zero. ` — C# IL tier (frozen): "Froglet division by zero." where the VM says "Division by zero."
- `int-add-overflow`: differs: `< caught FLET2003 Integer arithmetic overflow. > caught FLET2003 Arithmetic operation resulted in an overflow. ` — C# IL tier (frozen): the message is .NET's ("Arithmetic operation resulted in an overflow.")
- `int-division-by-zero`: differs: `< caught FLET2002 Division by zero. > caught FLET2002 Attempted to divide by zero. ` — C# IL tier (frozen): the message is .NET's ("Attempted to divide by zero.")
- `int-min-div-minus-one`: differs: `< div caught FLET2003 Integer arithmetic overflow. < mod caught FLET2003 Integer arithmetic overflow. ` — C# IL tier (frozen): .NET's message
- `int-modulo-by-zero`: differs: `< caught FLET2002 Division by zero. > caught FLET2002 Attempted to divide by zero. ` — C# IL tier (frozen): the message is .NET's
- `int-mul-overflow`: differs: `< caught FLET2003 Integer arithmetic overflow. > caught FLET2003 Arithmetic operation resulted in an overflow. ` — C# IL tier (frozen): the message is .NET's
- `int-neg-overflow`: differs: `< caught FLET2003 Integer arithmetic overflow. > caught FLET2003 Arithmetic operation resulted in an overflow. ` — C# IL tier (frozen): the message is .NET's
- `int-sub-overflow`: differs: `< caught FLET2003 Integer arithmetic overflow. > caught FLET2003 Arithmetic operation resulted in an overflow. ` — C# IL tier (frozen): the message is .NET's
- `std-parallel-all`: refused: `FLETIL1407` — C# IL tier (frozen): FLETIL1407, the IL tier does not compile std.parallel and pool programs; they run on the VM
- `std-parallel-map-blocking`: refused: `FLETIL1407` — C# IL tier (frozen): FLETIL1407, the IL tier does not compile std.parallel and pool programs; they run on the VM
- `std-parallel-map`: refused: `FLETIL1407` — C# IL tier (frozen): FLETIL1407, the IL tier does not compile std.parallel and pool programs; they run on the VM
- `std-parallel-sum`: refused: `FLETIL1407` — C# IL tier (frozen): FLETIL1407, the IL tier does not compile std.parallel and pool programs; they run on the VM
- `std-pool-for`: refused: `FLETIL1407` — C# IL tier (frozen): FLETIL1407, the IL tier does not compile std.parallel and pool programs; they run on the VM
- `text-char-index-out-of-range`: differs: `< caught FLET2503 Type 'String' does not support indexing. < [exit 0] ` — the C# engine is arguably the one that is wrong: `frog check` accepts indexing a String, which no tier supports, and the VM fails at run time with FLET2503

### c

- `async-future-all`: differs: `< [3, 6, 4] < [exit 0] `
- `async-future-any`: refused: `FLETC1501`
- `class-cast-fail`: differs: `< caught FLET2012 Cannot cast a 'Cat' to 'Dog'. < [exit 0] `
- `class-cast-null`: differs: `< caught FLET2012 Cannot cast null to 'Dog'. < caught FLET2012 Cannot cast an 'Int' to 'String'. `
- `class-equals-hash`: differs: `< 2 > 3 `
- `class-print-default`: refused: `FLETC1511`
- `closure-map-of-functions`: crashes: `status 139: `
- `deque-pop-empty`: differs: `< caught FLET2507 popFront() requires a non-empty Deque. < [exit 0] `
- `enum-recursive`: crashes: `the compiler stopped with status 134`
- `enum-type-of`: refused: `FLETC1502`
- `error-print-object`: refused: `FLETC1511`
- `float-to-int-huge`: differs: `< caught FLET2009 Cannot convert 9.999999999999999E+29 to Int: it is outside the Int range -9223372036854775808..9223372036854775807. < [exit 0] `
- `generic-enum`: crashes: `the compiler stopped with status 134`
- `generic-higher-order`: refused: `FLETC1510`
- `generic-nullable-result`: refused: `FLETC1510`
- `list-index-out-of-range`: differs: `< caught FLET2501 List index must be an Int within bounds. < caught FLET2501 List index must be an Int within bounds. `
- `list-join-numbers`: refused: `FLETC1510`
- `list-modify-while-iterating`: differs: `< caught FLET2504 A collection cannot be modified while it is being iterated. < [exit 0] `
- `list-of-functions`: crashes: `status 139: `
- `list-pop-empty`: differs: `< caught FLET2507 pop() requires a non-empty List. < caught FLET2507 last requires a non-empty List. `
- `list-remove-at-out-of-range`: differs: `< caught FLET3002 removeAt index must be within the List bounds. < [1, 2, 3] `
- `list-set-out-of-range`: differs: `< caught FLET2501 List index must be an Int within bounds. < [1, 2, 3] `
- `map-float-keys`: refused: `FLETC1501`
- `map-index-missing`: differs: `< caught FLET2502 Map does not contain key 'z'. < [exit 0] `
- `map-index-missing-int-key`: differs: `< caught FLET2502 Map does not contain key '7'. < [exit 0] `
- `map-modify-while-iterating`: differs: `< caught FLET2504 A collection cannot be modified while it is being iterated. < [exit 0] `
- `null-check`: differs: `< Hello, KAT < Hello, stranger `
- `null-safe-call`: differs: `< ABC < [exit 0] `
- `print-type-of-all`: refused: `FLETC1502`
- `priority-queue-pop-empty`: differs: `< caught FLET2507 pop() requires a non-empty PriorityQueue. < [exit 0] `
- `set-modify-while-iterating`: differs: `< caught FLET2504 A collection cannot be modified while it is being iterated. < caught FLET2504 A collection cannot be modified while it is being iterated. `
- `sorted-collections-empty`: differs: `< caught FLET2507 first requires a non-empty SortedSet. < caught FLET2507 last requires a non-empty SortedMap. `
- `std-streams-map-collect`: differs: `< [20, 40] < [exit 0] `
- `text-char-index-out-of-range`: refused: `FLETC1503` — the C# engine is arguably the one that is wrong: `frog check` accepts indexing a String, which no tier supports, and the VM fails at run time with FLET2503
- `text-substring-out-of-range`: differs: `< caught FLET3002 substring length must remain within the String bounds. < caught FLET3002 substring start must be within the String bounds. `

### llvm

- `class-function-field`: differs: `< [exit 2] < [error FLET2403] ` — the C# engine is the one that is wrong: `frog check` accepts an untyped lambda stored in a `fun(String): String` field, then the C# VM stops with FLET2403; a backend that runs it is not copying that bug
- `class-print-default`: differs: `< <Box #1> < <Box #2> ` — deliberate: the native runtime stops with FLET9032 rather than print an identity number it does not keep (froglet-rt.h, FROGLET_MESSAGE_UNAVAILABLE); the number counts every list, object and future the VM made, so it cannot be told at compile time which display needs it
- `closure-untyped-lambda-argument`: differs: `< [exit 2] < [error FLET2005] ` — the C# engine is the one that is wrong: `frog check` accepts an untyped lambda passed to a `fun(Int): Int` parameter, then the C# VM stops with FLET2005; a backend that runs it is not copying that bug
- `text-char-index-out-of-range`: differs: `< caught FLET2503 Type 'String' does not support indexing. > caught FLET2501 String index out of bounds. ` — the C# engine is arguably the one that is wrong: `frog check` accepts indexing a String, which no tier supports, and the VM fails at run time with FLET2503

### fletvm

- `std-parallel-all`: refused: `FLETVM02` — deliberate: FletVm refuses workers (std.WorkerChannel), a host facility a sandboxed module does not get (FletVmParityTests lists the same refusal), before the program prints anything
- `std-parallel-map-blocking`: refused: `FLETVM02` — deliberate: FletVm refuses workers (std.WorkerChannel), a host facility a sandboxed module does not get (FletVmParityTests lists the same refusal), before the program prints anything
- `std-parallel-map`: refused: `FLETVM02` — deliberate: FletVm refuses workers (std.WorkerChannel), a host facility a sandboxed module does not get (FletVmParityTests lists the same refusal), before the program prints anything
- `std-parallel-sum`: refused: `FLETVM02` — deliberate: FletVm refuses workers (std.WorkerChannel), a host facility a sandboxed module does not get (FletVmParityTests lists the same refusal), before the program prints anything
- `std-pool-for`: refused: `FLETVM02` — deliberate: FletVm refuses workers (std.WorkerChannel), a host facility a sandboxed module does not get (FletVmParityTests lists the same refusal), before the program prints anything

### jvm

- `async-await-basic`: refused: `FLETJVM1001`
- `async-chain`: refused: `FLETJVM1001`
- `async-detach-order`: refused: `FLETJVM1001`
- `async-future-all`: refused: `FLETJVM1001`
- `async-future-any`: refused: `FLETJVM1001`
- `async-future-from`: refused: `FLETJVM1001`
- `async-loop-await`: refused: `FLETJVM1001`
- `async-print-future`: refused: `FLETJVM1001`
- `async-resolved-failed`: refused: `FLETJVM1001`
- `async-then`: refused: `FLETJVM1001`
- `async-try-catch`: refused: `FLETJVM1001`
- `async-uncaught-in-detached`: refused: `FLETJVM1001`
- `async-unobserved-error`: refused: `FLETJVM1001`
- `class-abstract`: refused: `FLETJVM1001`
- `class-cast-fail`: refused: `FLETJVM1001`
- `class-cast-null`: refused: `FLETJVM1001`
- `class-equals-hash`: refused: `FLETJVM1001`
- `class-error-subclass`: refused: `FLETJVM1001`
- `class-function-field`: refused: `FLETJVM1001` — the C# engine is the one that is wrong: `frog check` accepts an untyped lambda stored in a `fun(String): String` field, then the C# VM stops with FLET2403; a backend that runs it is not copying that bug
- `class-inheritance`: refused: `FLETJVM1001`
- `class-interface`: refused: `FLETJVM1001`
- `class-print-default`: refused: `FLETJVM1001`
- `class-static`: refused: `FLETJVM1001`
- `class-super-call`: refused: `FLETJVM1001`
- `class-to-string`: refused: `FLETJVM1001`
- `class-type-test`: refused: `FLETJVM1001`
- `closure-arrow-and-typed`: refused: `FLETJVM1001`
- `closure-capture-after-change`: refused: `FLETJVM1001`
- `closure-capture-this`: refused: `FLETJVM1001`
- `closure-counter`: refused: `FLETJVM1001`
- `closure-higher-order`: refused: `FLETJVM1001`
- `closure-local-function`: refused: `FLETJVM1001`
- `closure-loop-capture`: refused: `FLETJVM1001`
- `closure-map-of-functions`: refused: `FLETJVM1001`
- `closure-print-function`: refused: `FLETJVM1001`
- `closure-shared-capture`: refused: `FLETJVM1001`
- `closure-untyped-lambda-argument`: refused: `FLETJVM1001` — the C# engine is the one that is wrong: `frog check` accepts an untyped lambda passed to a `fun(Int): Int` parameter, then the C# VM stops with FLET2005; a backend that runs it is not copying that bug
- `deque-basic`: refused: `FLETJVM1001`
- `deque-pop-empty`: refused: `FLETJVM1001`
- `enum-guard`: refused: `FLETJVM1001`
- `enum-in-list-contains`: refused: `FLETJVM1001`
- `enum-match`: refused: `FLETJVM1001`
- `enum-match-literal`: refused: `FLETJVM1001`
- `enum-nested-pattern`: refused: `FLETJVM1001`
- `enum-payload-equality`: refused: `FLETJVM1001`
- `enum-payload-print`: refused: `FLETJVM1001`
- `enum-plain`: refused: `FLETJVM1001`
- `enum-recursive`: refused: `FLETJVM1001`
- `enum-type-of`: refused: `FLETJVM1001`
- `error-catch-runtime-codes`: refused: `FLETJVM1001`
- `error-in-closure`: refused: `FLETJVM1001`
- `error-print-object`: refused: `FLETJVM1001`
- `error-uncaught-custom`: refused: `FLETJVM1001`
- `float-tofixed`: refused: `FLETJVM1001`
- `float-to-int`: refused: `FLETJVM1001`
- `float-to-int-huge`: refused: `FLETJVM1001`
- `generic-enum`: refused: `FLETJVM1001`
- `generic-function`: refused: `FLETJVM1001`
- `generic-higher-order`: refused: `FLETJVM1001`
- `generic-nullable-result`: refused: `FLETJVM1001`
- `generic-record`: refused: `FLETJVM1001`
- `int-abs-min-max-clamp`: refused: `FLETJVM1001`
- `int-float-mix`: refused: `FLETJVM1001`
- `int-ranges`: refused: `FLETJVM1001`
- `int-range-step-zero`: refused: `FLETJVM1001`
- `list-clone-alias`: refused: `FLETJVM1001`
- `list-equality`: refused: `FLETJVM1001`
- `list-find`: refused: `FLETJVM1001`
- `list-index-of-contains`: refused: `FLETJVM1001`
- `list-join-numbers`: refused: `FLETJVM1001`
- `list-min-of-empty`: refused: `FLETJVM1001`
- `list-nested-print`: refused: `FLETJVM1001`
- `list-of-functions`: refused: `FLETJVM1001`
- `list-of-nullables-print`: refused: `FLETJVM1001`
- `list-pop-empty`: refused: `FLETJVM1001`
- `list-remove-at-out-of-range`: refused: `FLETJVM1001`
- `list-remove`: refused: `FLETJVM1001`
- `list-slice`: refused: `FLETJVM1001`
- `list-sort`: refused: `FLETJVM1001`
- `list-sort-stable`: refused: `FLETJVM1001`
- `list-sort-strings`: refused: `FLETJVM1001`
- `list-sum-min-max`: refused: `FLETJVM1001`
- `list-take-skip-flatmap`: refused: `FLETJVM1001`
- `list-to-set`: refused: `FLETJVM1001`
- `list-zip-enumerate`: refused: `FLETJVM1001`
- `map-basic`: refused: `FLETJVM1001`
- `map-class-keys`: refused: `FLETJVM1001`
- `map-empty-print`: refused: `FLETJVM1001`
- `map-enum-keys`: refused: `FLETJVM1001`
- `map-float-keys`: refused: `FLETJVM1001`
- `map-get-missing`: refused: `FLETJVM1001`
- `map-index-missing`: refused: `FLETJVM1001`
- `map-index-missing-int-key`: refused: `FLETJVM1001`
- `map-index-missing-uncaught`: refused: `FLETJVM1001`
- `map-int-keys`: refused: `FLETJVM1001`
- `map-iterate`: refused: `FLETJVM1001`
- `map-iterate-single`: refused: `FLETJVM1001`
- `map-map-entries`: refused: `FLETJVM1001`
- `map-modify-while-iterating`: refused: `FLETJVM1001`
- `map-nested`: refused: `FLETJVM1001`
- `map-of-lists`: refused: `FLETJVM1001`
- `map-record-keys`: refused: `FLETJVM1001`
- `map-remove-reinsert-order`: refused: `FLETJVM1001`
- `map-values-print`: refused: `FLETJVM1001`
- `match-statement-block`: refused: `FLETJVM1001`
- `null-cast-any`: refused: `FLETJVM1001`
- `null-check`: refused: `FLETJVM1001`
- `null-coalesce`: refused: `FLETJVM1001`
- `null-equality`: refused: `FLETJVM1001`
- `null-field`: refused: `FLETJVM1001`
- `null-interpolation`: refused: `FLETJVM1001`
- `null-match`: refused: `FLETJVM1001`
- `null-optional-loop`: refused: `FLETJVM1001`
- `null-safe-call`: refused: `FLETJVM1001`
- `null-type-of`: refused: `FLETJVM1001`
- `num-type-of`: refused: `FLETJVM1001`
- `persistent-list-basic`: refused: `FLETJVM1001`
- `print-strings-in-collections`: refused: `FLETJVM1001`
- `print-str-of-all`: refused: `FLETJVM1001`
- `print-type-of-all`: refused: `FLETJVM1001`
- `print-values`: refused: `FLETJVM1001`
- `priority-queue-basic`: refused: `FLETJVM1001`
- `priority-queue-pop-empty`: refused: `FLETJVM1001`
- `priority-queue-ties`: refused: `FLETJVM1001`
- `record-in-set`: refused: `FLETJVM1001`
- `record-nested-print`: refused: `FLETJVM1001`
- `result-defer`: refused: `FLETJVM1001`
- `result-enum-error`: refused: `FLETJVM1001`
- `result-ok-err`: refused: `FLETJVM1001`
- `result-print`: refused: `FLETJVM1001`
- `result-question-mark`: refused: `FLETJVM1001`
- `set-basic`: refused: `FLETJVM1001`
- `set-iterate-filter`: refused: `FLETJVM1001`
- `set-modify-while-iterating`: refused: `FLETJVM1001`
- `set-of-strings`: refused: `FLETJVM1001`
- `sorted-collections-empty`: refused: `FLETJVM1001`
- `sorted-map-basic`: refused: `FLETJVM1001`
- `sorted-set-basic`: refused: `FLETJVM1001`
- `std-actors-call`: refused: `FLETJVM1001`
- `std-parallel-all`: refused: `FLETJVM1001`
- `std-parallel-map-blocking`: refused: `FLETJVM1001`
- `std-parallel-map`: refused: `FLETJVM1001`
- `std-parallel-sum`: refused: `FLETJVM1001`
- `std-pool-for`: refused: `FLETJVM1001`
- `std-streams-generate`: refused: `FLETJVM1001`
- `std-streams-map-collect`: refused: `FLETJVM1001`
- `std-sync-channel`: refused: `FLETJVM1001`
- `std-sync-channel-producer`: refused: `FLETJVM1001`
- `std-sync-channel-trysend`: refused: `FLETJVM1001`
- `std-sync-semaphore`: refused: `FLETJVM1001`
- `std-workers-bands`: refused: `FLETJVM1001`
- `text-case`: refused: `FLETJVM1001`
- `text-char-at`: refused: `FLETJVM1001`
- `text-char-index-out-of-range`: refused: `FLETJVM1001` — the C# engine is arguably the one that is wrong: `frog check` accepts indexing a String, which no tier supports, and the VM fails at run time with FLET2503
- `text-equality-in-collections`: refused: `FLETJVM1001`
- `text-index-of`: refused: `FLETJVM1001`
- `text-join`: refused: `FLETJVM1001`
- `text-multiline`: refused: `FLETJVM1001`
- `text-replace`: refused: `FLETJVM1001`
- `text-reverse`: refused: `FLETJVM1001`
- `text-sort`: refused: `FLETJVM1001`
- `text-starts-ends-contains`: refused: `FLETJVM1001`
- `text-substring`: refused: `FLETJVM1001`
- `text-substring-from`: refused: `FLETJVM1001`
- `text-substring-out-of-range`: refused: `FLETJVM1001`
- `text-substring-unicode`: refused: `FLETJVM1001`
- `text-trim`: refused: `FLETJVM1001`
- `text-utf8-bytes`: refused: `FLETJVM1001`

244 probes, 5 backends, 229 gaps
