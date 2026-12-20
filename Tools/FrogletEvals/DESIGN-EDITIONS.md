# Editions and migration (step P3.8)

Step P3.8 of `DESIGN-AI-FIRST.md`: a project states its edition; a form that changes keeps compiling under its edition
for a stated time; `frog migrate` moves the project to the current edition with certainty, or refuses; `frog fix` stays
as R2 says; one edition is current, the others are a way out, not dialects. The author's yes: 2026-12-19. No form of the
language has changed yet (the traps T1 to T10 wait for his rulings), so this step delivers the machinery and a test-only
change that proves it. Code: `Tools/FletSelfHost/ProjectSystem/FletEditions.flet` (the table),
`ProjectSystem/FletSyntaxSettings.flet` (reading it), `Extensions/FletSyntaxPolicy.flet` (what the compiler does),
`Tools/FrogCliSelfHost/src/Cli/Migrate.flet` (the command). Guide: `Docs/froglet/editions.md`.

## 1. Stating the edition

An edition is a dated name: `2026` is the first and today the only one. `project.pad` states it with the key that
already holds the rule set:

```text
project game {
    edition = 2026            // or edition = [2026, strict]; line format: edition 2026
}
```

- `gradual` and `strict` stay what they were: a rule set, not a date. Any other word of `edition` is the dated edition,
  bare or quoted. A second dated edition is `FLET1510`; a name the table does not have is `FLET1509`, naming the
  editions. Both codes already meant "the `edition` line is wrong"; no code is added.
- A project that states none is in the **base edition**, 2026, and stays there when a new edition becomes current: its
  meaning never changes under it. A file outside any project is in the **current** edition: that is what a model writing
  a loose file has to learn.
- The edition applies to the project's own files (those `syntax.deny` applies to). A dependency keeps the edition of its
  own `project.pad`, and the standard library is always written in the current one, so no edition ever refuses code the
  project did not write.
- The frozen C# frog reads only `gradual` and `strict`: it refuses a dated edition (`FLET1509`). As long as it grades or
  builds a project, the project should not state one; today stating `2026` changes nothing.

Why the existing key: every model expects `edition = 2026` (Cargo's `edition = "2021"`), and a second key next to
`edition` would be a trap of its own. The cost is a key with two kinds of word; the reader tells them apart by value.

## 2. What the compiler does with it

The table (`FletEditions.flet`) lists the editions, oldest first, each `current`, `accepted` until a date, or `retired`,
and the changes. A change names the edition that makes it and a **form** with a deny name (`shortcuts.range`): the form
compiles in every edition before that one and is refused from it on, exactly as `syntax.deny` refuses it.

- In the project's own files, a form the project's edition (or an earlier one) retired is `FLET1759`:
  `'0..3' (shortcuts.range) is not part of edition test-next, stated at line 2 of project.pad ('edition = test-next').
  Write 'range(0, 3)'; frog migrate moves a project from an older edition.` Its hint writes the line, certain or to
  check, as the denied shortcut's hint does.
- A project in an older edition that is still accepted compiles as it always did, with one warning `FLET1509` on its
  `edition` line (shown by `--warnings`): the date it is accepted until, the current edition, and `frog migrate`.
- A project in a retired edition is refused: `FLET1509`, naming `frog migrate`. `run`, `build`, `test` and `check` stop
  there; nothing else is reported.

`syntax.deny` and editions both refuse through `FLET1759` and are independent: a project may deny a form before any
edition retires it, and no edition turns a denied form back on.

## 3. The stated time

An older edition is accepted for **twelve months after the edition that follows it becomes current**; the date is
written in its row (`acceptedUntil`) in the same commit that makes the next edition current, and it is printed by every
warning, by `frog migrate --list` and in the guide. The compiler does not read the clock: after the date, a commit moves
the row to `retired`. A given `frog` therefore gives the same answer on every day, and a build never breaks on a date.
The precedent is the manifest's line format, read "until 2027-03-31" with `FLET1523`.

A retired edition is refused when compiling but never forgotten by `frog migrate`: every change stays in the table, so a
project from any edition, however old, moves in one command. Twelve months mirrors R2's rule for unused repairs.

## 4. Declaring a change

A change is a row of `editionChanges()`, `FletEditionChange(edition, form, instead, why)`, plus what the compiler needs:

1. The form has a deny name and a check in the bytecode compiler (`BytecodeCompiler.deniedShortcut`; today
   `shortcuts.repeat`, `.slice`, `.range`, `.bare-condition`). A new form gets one the way the core shortcuts got theirs.
2. Its hint (`Diagnostics/Hints.flet`, `deniedShortcutHint`) gives the line written in the form the new edition wants,
   and says whether it is **certain**: the new text means the same as the old one, in both editions, for every program
   that reaches the rule. A rewrite that needs a judgment (`xs[1:3]` to `xs.skip(1).take(2)`: a lazy stage where the
   slice copied) is to check.
3. A row may only be added with the author's ruling for the change (R1, decision 9), a test of the refusal, of the
   migration and of its refusal, and the guide's list of changes.

This covers kind A and the C traps that become two names (T2: `0..n` refused, `0..<n` written). A change of **meaning**
(T10: a Float printed with `.0`) does not fit: in the new edition the old text still compiles, so nothing is refused and
nothing can be rewritten. It needs a detector in the compiler that, while `frog migrate` compiles the project in the new
edition, reports each place whose meaning changes with a rewrite that keeps the old meaning, and a refusal where the
types do not say. That detector is not built: until it is, a change of meaning cannot be made through an edition.

## 5. `frog migrate`

`frog migrate [folder] [--to <edition>] [--check] [--list]`, from the project of the folder (or the one above it):

1. It reads the edition the project states (the base edition if none) and the target (`--to`, else the current one).
   Same edition: nothing to do, exit 0. A target before the project's edition: refused, exit 1.
2. The project's own `.flet` and `.fletx` files (not hidden folders, build outputs, sub-projects with their own
   `project.pad`, or files that say they are generated) are compiled, each as an entry, in the project's own edition. Any
   error refuses the migration: a project that does not compile has nothing certain to move.
3. They are compiled in the target edition. Each edition refusal (`FLET1759`) in them is a place: if one place's hint is
   not certain, the migration is refused and every such place printed (`refused main.flet:7 shortcuts.slice: no certain
   rewrite (to check: ...)`). Otherwise each place's line is rewritten, written, and the files compiled again, until no
   place is left (one rewrite per line and round, 32 rounds at most). An error of another kind in the target edition
   also refuses.
4. `project.pad` gets the target edition (the stated word replaced, or an `edition` entry added at the end of the
   project block), and the project is compiled once more as it now stands.
5. Any refusal puts every file back as it was read, `project.pad` included, and says `not migrated: <why>. No file was
   changed.` (exit 1). A migration prints each line it changed (`changed main.flet:3 shortcuts.range (edition test-next)`,
   then `- old` and `+ new`), the `project.pad` change, and `migrated <root> from edition A to B: N lines in M files, and
   project.pad.` (exit 0).

`--check` does all of it, prints `would change` instead of `changed`, puts the files back, and exits 1 when there was
something to move (0 when the project is already in the target). `--list` prints the editions with their states and
dates, and the changes. The C# frog's `frog migrate` (the manifest's line format, owner names) is a different part of
the same command and is not ported here.

## 6. With `frog fix` (R2) and `frog check`

R2 is unchanged. `frog fix` and the repairs `frog check` applies never touch the `edition` line and never move a project:
only `frog migrate` does, on request. They act on text the compiler refuses, and in a project already in the new
edition an old form is refused text: its certain hint is a repair like any other (category `shortcuts`), so a model that
learned last year's Froglet still lands on code that compiles, in the edition the project states. In a project in the
older edition nothing is refused, so nothing is rewritten. `run`, `build` and `test` write nothing.

## 7. The test editions

`FROGLET_EDITIONS_TEST=1` replaces the table with `test-old` (retired, accepted until 2026-06-30), `2026` (accepted until
2027-12-31) and `test-next` (current), where `test-next` retires `shortcuts.range` (rewrite certain) and
`shortcuts.slice` (certain for `xs[:]` on a List, to check otherwise). The two forms already pair with a method under the
ruling of 2026-12-18, so the language is unchanged; only the tests (`Tools/FrogCliSelfHost/tests/Migrate.sh`) and the
example (`Examples/Froglet/editions/`) set the variable.

## 8. Not done

- No real change and no second real edition: each waits for a ruling (T2 and T10 are the candidates).
- The detector for a change of meaning (section 4).
- `frog new` does not write `edition = 2026` yet: while 2026 is the only edition it would only make the C# frog refuse
  new projects. It must write the current edition from the day a second one exists.
- `frog migrate --recursive`, and the C# command's manifest-format and owner-name parts, in the Froglet-written frog.
- The language server and the C# frog know nothing of dated editions.
