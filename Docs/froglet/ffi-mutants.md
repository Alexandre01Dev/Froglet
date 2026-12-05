# Mutation testing of extern blocks, handles and constants

Tool: Stryker.NET 5.2.0 on `Froglet`, on the Linux VM. The run mutates only the code added for extern blocks, handles,
constants, `CLong`/`CULong` and the UTF-8 functions:

- whole files: `FletExternGlueSynthesis.cs`, `BytecodeCompiler.ExternBlocks.cs`, `C/FletCUtf8.cs` and
  `Syntax/ExternBlockSyntax.cs`;
- the changed line ranges of the parser, the compiler, the C emitter, the standard library and the collections.

It runs the tests in `ExternBlockTests`, `ForeignLibraryTests`, `ExternFunctionTests` and `StandardFletModuleTests`.
`ForeignLibraryTests` runs each program on the VM, the typed IL tier and the native tier under ASan/UBSan. The
configuration uses per-test coverage and a concurrency of 4.

```bash
# from a worktree of the branch, with the .so links for sqlite3/curl on LD_LIBRARY_PATH and LIBRARY_PATH
cd Froglet
~/src/frog-work/bin/work slot --heavy --mem-gb 12 -- \
  dotnet ~/.nuget/packages/dotnet-stryker/5.2.0/tools/net10.0/any/Stryker.CLI.dll --config-file stryker-config.json
```

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`. Mutants that do not compile are not
counted.

| Pass | Killed | Timeout | Survived | Not covered | Score |
|---|---|---|---|---|---|
| 1 (117f4f8) | 295 | 3 | 93 | 24 | 71.8 % |
| 2 (57af7cf: messages, glue spans, every extern shape, exports) | 368 | 1 | 37 | 1 | 90.7 % |
| 3 (1f8a7dc: fixture runs of `as`, `free` and a void ref handle; the two files with survivors only) | 363 | 1 | 33 | 1 | **91.5 %** |

In passes 1 and 2, the line ranges (`File.cs{a..b}`) on the large files (BytecodeCompiler.cs, CFunctionEmitter.cs,
SourceModuleGraph.cs, StandardFletModule.cs and the others) gave no tested mutant. Each one was either ignored or did
not compile. The mutants that were tested come from the whole files: FletExternGlueSynthesis.cs,
BytecodeCompiler.ExternBlocks.cs and FletCUtf8.cs (8 mutants, all killed), plus 1 in the parser. Pass 3 mutates only
the two files that still had survivors, with only the ExternBlockTests and ForeignLibraryTests suites: 398 mutants
tested and 243 that did not compile. The C emitter's `resize`/`truncate` and the standard library's `toUtf8`/`fromUtf8`
are covered by the three-tier tests in ForeignLibraryTests, but no mutation pass measured them.

## Defect the new tests found (fixed)

- A `close` symbol that is not a C name (`handle H close é_close`) was FLET1853 twice on the same text: once from the
  handle and once from the release extern the glue writes for it. Now only the glue's check reports it.

## The survivors, each explained

Each entry says why the mutant does not change what a program can observe. The exception is ExternBlocks line 66,
which no test could make observable but which is not proven equivalent.

**Indentation and comment text of the glue.** These are the string mutants that empty `"    "` or `"            "`
(FletExternGlueSynthesis lines 195, 215, 306, 307, 340, 345 and 347). Froglet does not read indentation. The mutant
at line 159 empties the header comment after `Header`. `GlueStart` searches only for `Header`, so the text after it
is never read.

**`return` before a void call in a void function** (lines 307 and 340, conditional mutated to always true). Froglet
accepts `return f()` when `f` returns Void, in a function that returns Void, and runs it the same way. The test
`EveryShapeOfAHandleExternCompiles` compiles both shapes.

**Redundant guards.**
- `OwnerSpan`'s first test (line 384) duplicates the check `MapGlueSpan` makes before every call (line 55). Each of
  them can therefore be weakened alone.
- Inside the glue, no position equals `glueStart`: that offset is the start of the header comment, where no
  declaration and no owner marker begins. A `marker == glueStart` (line 388) or a `position == glueStart` therefore
  never happens, and neither does `start == 0` (lines 48 and 55), because the glue always follows the program's text.
- `Owner` always ends its line with `\n`, so `lineEnd` (line 392) is never negative or zero.
- `source.Length + 1` in place of `- 1` (line 387) changes the search start only when `position` is past the end,
  which a diagnostic never is.

**Owner markers that name the same span twice.** The raw extern and the function the program calls (line 281) are
both owned by the declaration's identifier. Without the second marker, an error in the wrapper maps to the first
marker, which is the same span. The helper functions (line 203) can fail only if the program declares an
`__ffi_`-named function. Without their marker, they would map to the handle's close symbol instead of the handle.

**A raw parameter typed `Pointer?` where `Pointer` was written** (line 264). The wrapper passes it
`__ffi_live_H(h)`, which is never null: it throws FLET3107 first. The raw extern therefore never sees the null that
the wider type would allow.

**`export` on the function the program calls** (line 282). Exports are taken from the program's own declaration
(the `export` before the extern, which the module graph reads). The glue's `export` repeats that. Dropping it, or
emptying it, changes nothing; adding it to a private extern is killed (`AnExportedHandleIsVisible…`).

**The newline after the raw extern** (line 277). The next text is an owner-marker comment, and a comment at the end
of a line parses the same.

**The result type of the wrapper** (line 298). Without `: T`, Froglet infers the wrapper's result type from its
`return`. That is the raw extern's type, or the wrapped handle, which is the declared type.

**`_currentFunction ?? _currentValidationFunction`** (ExternBlocks line 66). `_currentValidationFunction` is set
only by the validation of real-time callbacks (`ValidateRealTimeCallbacks`), which runs after compilation, when
`_currentFunction` is null. There, a private-field read only infers a type and reports nothing. No test shows a
difference, and we did not build a real-time callback that reaches handle glue. This one is unobservable as far as
we know, not proven equivalent.

**Equivalent logic.**
- `TryGetNumericType(...) && numeric is not null` with `||` (line 191): the out value is null exactly when the call
  fails.
- The type name given when a constant does not resolve (line 260) is never read.

**Not covered: line 252** (`return false` when a name is not an extern constant, mutated to `true`). This path runs
only for a name that is neither a variable nor an extern constant, such as a Froglet `const` or a function used as a
value. The filtered suites had no such name. `ConstantsAreTheirLiteralsAtEveryUse` now reads both. Under the mutant,
nothing would be loaded, so the printed line would differ. This test was added after pass 3, so no pass has measured
it yet.
