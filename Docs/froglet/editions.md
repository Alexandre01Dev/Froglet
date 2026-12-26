# Editions and `frog migrate`

Froglet is dated by **editions**. A project states the edition it is written in; a form that a later edition changes
keeps compiling in the editions before it, for a stated time; `frog migrate` moves a project to the current edition with
rewrites that cannot change what it does, or refuses and changes nothing. One edition is current: the others are a way
out for code written before, not dialects to keep writing. The design, with its reasons, is
`Tools/FrogletEvals/DESIGN-EDITIONS.md`; this guide needs the frog written in Froglet (`Tools/FrogCliSelfHost`).

Edition `2026` accepts both `import game.math as math;` and `include game.math as math;`. Both give access to
`math.add` and leave `add` out of the local scope. No retirement date has been set for the second spelling.

## Stating the edition

```text
project game {
    include std
    edition = 2026              // with the rule set: edition = [2026, strict]
}
```

In the line format: `edition 2026`. The words `gradual` and `strict` of the same key are the rule set, as before; any
other word is the dated edition, bare or quoted.

| The project | Its edition |
|---|---|
| states `edition = 2026` | 2026 |
| states no dated edition | the base edition, 2026, even after a newer one becomes current: its meaning never moves under it |
| a file outside any project | the current edition |

- The edition applies to the project's own files. A dependency is compiled in its own edition, and the standard library
  is always in the current one.
- `edition = 2030` (no such edition) is `FLET1509`, which lists the editions; two dated editions are `FLET1510`.
- The C# frog knows only `gradual` and `strict`, and refuses a dated edition (`FLET1509`): do not state one in a project
  the C# frog still reads. Today it changes nothing.

## How long an older edition is accepted

An older edition compiles as it always did for twelve months after the edition that follows it becomes current. Its
last day is in the table and in every message about it:

- while it is accepted, the project's `edition` line gets one warning, `FLET1509` (`frog check --warnings` shows it),
  with the date, the current edition and `frog migrate`;
- after that, the edition is retired: `frog check`, `run`, `build` and `test` refuse the project with `FLET1509`, naming
  `frog migrate`, which still moves it. `frog migrate` keeps every change of every edition, so no project is ever
  stranded.

The compiler does not read the clock: an edition becomes retired by a release, so a given frog answers the same on every
day.

## What an edition change looks like

A change retires one form: from its edition on, writing the form is `FLET1759`, as if the project denied it with
`syntax.deny`, and the message names the edition and the form to write:

```text
error FLET1759: '0..3' (shortcuts.range) is not part of edition test-next, stated at line 3 of project.pad
('edition = test-next'). Write 'range(0, 3)'; frog migrate moves a project from an older edition.
```

In a project already in that edition, this is text the compiler refuses, so `frog check` applies the certain repair as
it applies any other (rule R2): code written from last year's habits still lands on this year's Froglet. `frog fix` and
`frog check` never change the `edition` line: only `frog migrate` moves a project.

## `frog migrate`

```text
frog migrate [folder] [--to <edition>] [--check] [--list]
```

- `--list` prints the editions (current, accepted until a date, retired) and the changes.
- Even within edition 2026, `frog migrate` changes `include game.math as math;` to `import game.math as math;`.
  It changes only the keyword, keeping the alias, comments and spacing. `include game.math;`, quoted paths such as
  `include "game/math.flet" as math;` and selections such as `import game.math.{add};` stay as written.
  When the edition stays the same, `project.pad` stays as written too, including a manifest with no edition line.
- Without options, it moves the project of the folder (or the one above it) to the current edition:
  1. the project's own `.flet` and `.fletx` files must compile in its own edition;
  2. compiled in the new edition, each place a change refuses is rewritten with the compiler's hint, only when that hint
     is certain (the new text means the same in both editions, for every program); one place whose rewrite is to check
     refuses the whole migration and is printed;
  3. `project.pad` gets the new edition, and the project must compile as it now stands.

  Each changed line is printed (`changed main.flet:7 shortcuts.range (edition test-next)`, then `- old` and `+ new`),
  then the `project.pad` change and one summary line; exit 0. A refusal prints why, puts every file back as it was and
  exits 1.
- `--check` does the same, prints `would change`, writes nothing, and exits 1 when there is something to move.
- `--to <edition>` moves to an edition other than the current one, forward only.

The C# frog's `frog migrate` also rewrites a manifest of the old line format as a project block; that part is not in the
frog written in Froglet yet.

## Trying it: the test editions

`FROGLET_EDITIONS_TEST=1` swaps the table for three test editions: `test-old` (retired), `2026` (accepted until
2027-12-31) and `test-next` (current), where `test-next` retires the range of a `for` head (`0..n` becomes
`range(0, n)`, certain) and the slice (`xs[:]` on a List becomes `xs.clone()`, certain; `xs[1:3]` would become
`xs.skip(1).take(2)`, to check). Both forms already have a method that does the same (the shortcut ruling of
2026-12-18), so the language does not change. `Examples/Froglet/editions/` runs it; its README shows the output.
