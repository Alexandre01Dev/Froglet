# CCMEL: improvements to make in Froglet, after the fixed point

Gaps found by other work (the Canon lot, 2026-12-10). Each one is a candidate for work in CCMEL's own sources
(Tools/FletSelfHost and Tools/Ccmel/src), not in the C# compiler, once stage2 = stage3 = stage4 holds.

## Next: UI markup and std.ui

Decided 2026-12-10, after the native FletVm work: CCMEL must compile components, since LilyFrame Studio will be
written in Froglet. Today a `.fletx` file is FLETSH05 (C#'s Lexer.Markup.cs is not ported) and `std.ui` is FLETSH04
(its built-in source module is not served). To port: the markup lexer, std.ui's source (StandardUiSource.cs), and
BytecodeCompiler.Ui.cs's rewrites (fx_c/fx_r, fx_a/fx_b, fx_k/fx_q since main 229181a2), each with a parity test.

## Language


Done in CCMEL (DECISIONS.md D12): `\u{...}` and `\0` escapes, `?:`, `1e3`, `<` / `>` on String, `import x as y`,
bit operators, a bare binding arm in a `match` on a nullable, `UInt8(x)`. Left:

- Hexadecimal literals (`0xFF`), so that bit masks read as such.
- A renamed `const` import.
- The native (C) and IL backends compile the helpers like any Froglet function, but none of their tests runs a
  program that uses the extensions yet.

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
- A global reassigned inside a `match` is refused: FLETC1503 here, FLETIL1307 on the IL tier ("Control-flow
  paths disagree about global slot"). Reported 2026-12-10.

## IL backend

- FLETIL1604 as soon as a `?` appears in a call argument or on the right of a field assignment.
- FLETIL1301 for a `const` whose value is an expression.
- An imported module's `const` cannot be read on the harness path (Canon lot 2).

## FletVm

- Start-up: ~2.5 s to read the 4 MB stage and the host surface before compiling anything.
- Done: the cycle collector's threshold follows the heap it walks (DECISIONS.md D11).
