# CCMEL: improvements to make in Froglet, after the fixed point

Gaps found by other work (the Canon lot, 2026-12-10). Each one is a candidate for work in CCMEL's own sources
(Tools/FletSelfHost and Tools/Ccmel/src), not in the C# compiler, once stage2 = stage3 = stage4 holds.

## Language

- No `\u{...}` or `\0` escape in strings.
- No `?:` (Elvis) operator.
- No `1e3` float literal (exponent).
- No `<` / `>` on String.
- No `import x as y`.
- No bitwise operators; no `match` on a nullable; no `UInt8(x)` conversion (Canon lot 2).

## Native backend (C)

- No `is` test nor cast to List / Map.
- No List / Map stored in an `Any`; no generic list.
- No ReadMap / ReadList view of a collection of another type; no iteration over a nullable map.
- No local of type `Error?`.
- A runtime error (index out of bounds) cannot be caught by `catch`.
- The program's `print` and frogsys use different C runtimes: text printed before `exit()` is lost (use writeOut).
- A recursive enum overflows the C compiler's stack; a user class named `Node` breaks the return-type check; a
  `List<Map>` indexed in the caller becomes `Any`; `m[k] = if ... else ...` is refused (Canon lot 2,
  Packages/canon/TODO.md).
- Three native Windows/MSVC fixes to frog are in dc5299c8 (feat/froglet-canon), to take when that branch lands.

## IL backend

- FLETIL1604 as soon as a `?` appears in a call argument or on the right of a field assignment.
- FLETIL1301 for a `const` whose value is an expression.
- An imported module's `const` cannot be read on the harness path (Canon lot 2).

## FletVm

- Start-up: ~2.5 s to read the 4 MB stage and the host surface before compiling anything.
- The native runtime's adaptive cycle-collector threshold should grow with the live heap, not stop at 64 times its
  default: bootstrap.sh sets FROGLET_GC_THRESHOLD=1000000 meanwhile (DECISIONS.md D10).
