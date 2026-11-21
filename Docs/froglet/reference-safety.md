# Reference safety without lifetimes

Part F1 of `LILLYFRAME_PLAN.md` (architecture review of 2026-11-21) keeps `ref` non-storable and refuses aliasing
references at call sites, which gives most of Rust's safety for references without lifetime annotations. This page
records what the checker does, what it found before, and every decision taken on the way. The language rules
themselves are in `FROGLET_SPEC.md`, §6.1 "Reference safety without lifetimes".

Branch `lf/ref-safety`, 2026-11-21. Semantic checker only: `Froglet/Compilation/BytecodeCompiler.RefSafety.cs`
(access paths, call-site rule, escapes) and `BytecodeCompiler.RefAliases.cs` (alias lifetimes), plus five hook lines
in `BytecodeCompiler.cs` and `BytecodeCompiler.Closures.cs`. The VM, the IL tier and the C backend are unchanged.

## Audit: where a `ref` could end up before this branch

Measured on `lillyframe/main` at `4abfb94d`, VM behaviour (the IL tier runs the same bytecode; native C did not
accept real `ref` arguments or aliases yet, only the virtual index references of compound assignment).

| # | Case | Before | Now |
|---|---|---|---|
| 1 | `ref` field in a class (`class C { ref var x = 1; }`) | no syntax (`FLET1106`) | unchanged |
| 2 | `ref` record field (`record R(ref x: Int)`), `ref` in a type | no syntax (parse errors) | unchanged |
| 3 | top-level `ref var g = a` | `FLET1228` | unchanged |
| 4 | `items.add(ref v)` (ref to a non-ref parameter) | `FLET1233` | unchanged (`FLET1233`) |
| 5 | `[ref v]`, `{a: ref v}` | generic `FLET1233` | `FLET1211` |
| 6 | `var copy = ref v`, `var g = ref top`, `h.value = ref v`, `store[0] = ref v` | generic `FLET1233` | `FLET1211` + fix |
| 7 | `return ref v`, `fun(ref v: Int) => ref v` | generic `FLET1233` | `FLET1211` + fix |
| 8 | `return alias` / `var copy = alias` | copies the value (valid) | unchanged |
| 9 | closure or local function capturing a ref parameter or alias | `FLET1287` | unchanged |
| 10 | `ref var e = items[0]; items.clear(); e = 5` | run-time `FLET2501` | `FLET1241` |
| 11 | same, then `items.add` ×3 before `e = 5` | **silently writes the new element** (`[10, 20, 5]`) | `FLET1241` |
| 12 | alias `items[1]` used in a loop that calls `items.removeAt(0)` | **alias slides to another element** (`[4, 4]`) | `FLET1241` |
| 13 | `ref var e = m["a"]; m.remove("a"); e = 5` | **resurrects the removed key** (`{a: 5}`) | `FLET1241` |
| 14 | `ref var x = p.x; p = Point(); x = 42` | writes the old object, not `p` | `FLET1241` |
| 15 | `addBoth(ref x, ref x)` | both alias (`x` gets both writes) | `FLET1232` |
| 16 | `swap(ref l[i], ref l[i])`, `swap(ref l[i], ref l[j])` | accepted | `FLET1232` |
| 17 | `reset(ref list, ref list[0])`, `replace(ref p, ref p.x)` | accepted | `FLET1239` |
| 18 | `grow(list, ref list[0])` where `grow` clears `list` | run-time `FLET2501` | `FLET1239` |
| 19 | `p.bump(ref p.items[0])`, `this.bump(ref this.items[0])` | accepted | `FLET1239` |
| 20 | callee replaces a global object while holding a ref to its field (`f(ref g.x)`, `g = P()` inside) | writes the old object | not visible at the call: run-time contract below |
| 21 | `p.bump(ref p.x)`, `touch(p, ref p.x)`, `swap(ref v.x, ref v.y)` on a struct | valid | unchanged, valid |
| 22 | C# host binding `accumulateRefs(ref v, ref v)` | defined: one cell per distinct target | unchanged, exempt |

Rows 11–14 are the wrong answers the VM gave; with a native reference that points into a list's storage, rows 10–13
and 18 would be use-after-free.

## Rules and codes

| Code | Rule | Fix |
|---|---|---|
| `FLET1211` | `ref` written where the reference would be returned or stored: return, variable/global/field initializer, assignment, List or Map literal | mechanical: "Copy the value" (drop `ref`); for a non-`const` local also "Declare a ref alias" (`ref var copy = v`) |
| `FLET1232` | one call receives two references to the same storage, or to two elements whose indices are not distinct constants | none mechanical; help suggests passing one by value or through a local |
| `FLET1239` | one call receives a reference into a container together with the container: by ref, by value through an element or a nested field, or as the receiver | none mechanical; help suggests passing the index |
| `FLET1241` | a `ref var` alias read, written or passed after a strict prefix of its target was resized, assigned or passed by `ref`, on some path | none mechanical; help: use the alias before the change or declare it again after |

Existing codes kept as they were: `FLET1228` (alias outside a function, `const` alias), `FLET1233` (missing or
unexpected modifier), `FLET1287` (closure capture), `FLET1289` (`ref` into a read-only view).

## Decisions

1. **No `in` parameter.** Records are immutable and reference-counted, so they already pass without a copy; only a
   large `struct` would gain, and a backend can pass a never-written struct argument by address as an optimisation.
   A third parameter mode and a second aliasing class cost more simplicity than they return. `in` stays the
   `for … in` keyword. If it is added later: never stored or returned, may not alias a `ref` argument of the same
   call, two `in` arguments may alias each other.
2. **Codes.** The 12xx range had four free codes: `FLET1211` (retired "event already declared"), `FLET1232` (retired
   "compound member or index assignment is not implemented"), `FLET1239` (a retired editor lint) and `FLET1241`
   (never used). All four are reused. The VS Code test that guarded the retired meaning of `FLET1232` now asserts the
   new summary.
3. **C# host bindings are exempt from `FLET1232`/`FLET1239`.** `Examples/Froglet/generated_native_attributes.flet` and
   `NativeInterfaceTests.ManualBuilder_ReferenceParameterUsesCanonicalModelWithVmAndIlParity` pass the same target
   twice on purpose: the bridge creates one cell per distinct target and commits it once, which is C# `ref`
   semantics. The rules apply to Froglet functions, methods, constructors and function values.
4. **`ref` to a non-ref parameter stays `FLET1233`**, even when the callee would store the value (`items.add(ref v)`):
   the mistake is the modifier, and the existing tests assert that code.
5. **A by-value object with a reference to one of its own fields is accepted** (`touch(p, ref p.x)`,
   `p.bump(ref p.x)`): the caller keeps the object alive, and a field cannot be resized. Anything deeper (`p.inner.x`)
   or through an index (`p.items[0]`) is `FLET1239`, because the callee can replace or resize the intermediate.
6. **Only distinct constants are known to differ.** `list[i]` and `list[i + 1]` are refused even when the program
   guarantees they differ; integer constants of different signs may alias (`list[-1]` and `list[2]`); a field and an
   index on the same receiver are treated as possibly the same.
7. **Two different variables never alias statically.** `Point b = a; f(ref a.x, ref b.x)` is accepted: telling it
   apart needs flow-sensitive points-to analysis. It is memory-safe under the run-time contract below.
8. **`FLET1241` covers what one function shows**: a resizing member called on the container, an assignment to the
   container or to anything on the way to the element, a `ref` argument naming it. It does not flag passing the
   container by value to a call, a method of the object that owns it, or a closure that changes it; neither does it
   flag `m["b"] = 1` (an element write by its syntax) while an alias to `m["a"]` lives.
9. **Shadowing**: the alias pass resolves names lexically (blocks, `for` variables, `catch` parameters, `using`, match
   bindings). An `is` binding that reuses the alias's own name is not seen as shadowing it.
10. **Nothing existing was rejected.** All 2150 Froglet tests of `lillyframe/main` at `4abfb94d`, the examples
    (`ExampleFileTests`) and the guide snippets compile unchanged; no case-by-case exception was needed.
11. **Guide.** The guide is otherwise French; the new paragraph and its executable snippet (`ref-safety`) are in
    English, per the project's English-only rule. Translating the rest of the guide is separate work.
12. **A17 catalogue.** The generated diagnostic catalogue lives on `lf/A17-ai-diagnostics`, not merged into
    `lillyframe/main`, so no catalogue entry was written. The four codes are in `Editors/Language/froglet-language.json`,
    which generates the reference site (`Docs/index.html`) and the editor metadata; A17 needs one entry per code when it
    merges.

## Run-time contract for the backends

The checker cannot see a callee reaching the lent storage through a global, through a method of the object that owns
it, through a closure, or through a second variable holding the same object. Every backend therefore keeps:

- a reference to a collection element as a (collection, index or key) handle that keeps the collection alive and is
  checked on every access (the VM's `FletIndexReference`: an index past the end is `FLET2501`, never a stray write);
- a reference to an object field keeping the object alive while the reference exists (the VM holds the `FletObject`;
  the native objects branch holds a count);
- a raw pointer only into storage that cannot move while the reference lives: a local of a running frame, or a field
  of an object it holds a count on.

## Verification

`Tests/Froglet.Tests/ReferenceSafetyTests.cs`: 48 tests, a rejecting and an accepting case for every rule and code,
the mechanical `FLET1211` fixes applied and re-run, and the accepted programs executed on the VM. With
`-p:SkipNativeEngineBuild=true`: the Froglet project builds with no warning; on `lillyframe/main` at `4abfb94d` plus
this branch, all 2150 Froglet tests passed. After merging `lillyframe/main` at `e351b56d`, 2291 tests pass outside the
debugger classes and the failures are all pre-existing — they reproduce on a clean copy of `e351b56d` without this
branch: persistent-collection equality (`PersistentCollectionTests` ×3, `CollectionGenericsTests` ×2,
`CorpusTests` `collections-persistent` ×2, `MemoryModelTests.StructuralTraversal_…`), every `DebuggerTests` and
`DebugAdapterTests` case (one leaves a program running and hangs the test host), and the language server's
`The_very_first_analysis_of_a_session_is_already_under_budget` (95–101 ms against 50 ms on both trees). The other 172
language-server tests pass; the VS Code editor tests (149) and `Editors/Language` metadata checks pass.
