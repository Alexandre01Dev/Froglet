# Editions and `frog migrate`

A project states its edition in `project.pad` (`edition = 2026`); a form a later edition retires keeps compiling in the
older edition, for a stated time; `frog migrate` moves the project to the current edition with rewrites that keep what
it does, or refuses and changes nothing (Docs/froglet/editions.md, Tools/FrogletEvals/DESIGN-EDITIONS.md).

Today `2026` is the only edition. `frog migrate` can already convert module aliases to `import … as …`.
To demonstrate retired forms this example runs on the **test editions**:
`FROGLET_EDITIONS_TEST=1` swaps in `test-old` (retired), `2026` (accepted until 2027-12-31) and `test-next` (current),
where `test-next` retires the range of a `for` head and the slice, two forms that already pair with a method.

- `project.pad` states no edition, so the project is in the base edition, 2026.
- `main.flet` uses both forms, twice on its last line; `expected.txt` is what it prints, before and after the migration.
- `tocheck/` is a project of its own whose slice `xs[1:3]` has no certain rewrite: `frog migrate` refuses it.

The commands run on Linux, with a native frog built by
`OUT=<folder> FROG=<a native frog> bash Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`). `frog migrate`
writes into the project, so they run on a copy. From the repository root:

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD FROGLET_EDITIONS_TEST=1
rm -rf /tmp/editions-demo && cp -R Examples/Froglet/editions /tmp/editions-demo && cd /tmp/editions-demo
$FROG migrate --list; echo "exit $?"
```

<!-- output: list -->
```
Editions, oldest first:
  test-old  retired (was accepted until 2026-06-30)
  2026  accepted until 2027-12-31
  test-next  current
A project that states no edition is in edition 2026; a file outside any project in the current one.
Changes:
  test-next  shortcuts.range: write range(a, b) (test change: a bare range, read as inclusive in Kotlin, written as range(a, b))
  test-next  shortcuts.slice: write clone(), take(n), skip(n) (test change: a slice written as its method)
exit 0
```

The project, in edition 2026, still compiles; the warning gives the date and the way out:

```bash
$FROG check --no-fix --warnings main.flet; echo "exit $?"
```

<!-- output: check -->
```
warning FLET1509: This project states no edition, so it is in edition 2026, which is accepted until 2027-12-31; the current edition is test-next. 'frog migrate' moves the project ('frog migrate --list' says what changes).
  --> project.pad:1:1
  |
1 | // A project in the base edition: it states none, so it is in edition 2026 (Docs/froglet/editions.md).
  | ^

OK main.flet (0 functions, 104 instructions)
exit 0
```

```bash
$FROG migrate; echo "exit $?"
```

<!-- output: migrate -->
```
migrate /tmp/editions-demo: edition 2026 -> test-next, 1 file
  test-next shortcuts.range: write range(a, b)
  test-next shortcuts.slice: write clone(), take(n), skip(n)
changed main.flet:4 shortcuts.slice (edition test-next)
  - List<Int> sorted = scores[:];
  + List<Int> sorted = scores.clone();
changed main.flet:7 shortcuts.range (edition test-next)
  - for (i in 0..sorted.length) {
  + for (i in range(0, sorted.length)) {
changed main.flet:11 shortcuts.range, shortcuts.slice (edition test-next)
  - for (i in 0..2) { print(scores[:].length + i); }
  + for (i in range(0, 2)) { print(scores.clone().length + i); }
changed project.pad: edition 2026 -> test-next
  - (no edition stated)
  + edition = test-next
migrated /tmp/editions-demo from edition 2026 to test-next: 3 lines in 1 file, and project.pad.
exit 0
```

The program prints the same:

```bash
$FROG run main.flet; echo "exit $?"
```

<!-- output: run -->
```
[1, 2, 3] 6
3
4
exit 0
```

A project with a rewrite to check is refused, and every file stays as it was:

```bash
cd tocheck && $FROG migrate; echo "exit $?"
```

<!-- output: refused -->
```
migrate /tmp/editions-demo/tocheck: edition 2026 -> test-next, 1 file
  test-next shortcuts.range: write range(a, b)
  test-next shortcuts.slice: write clone(), take(n), skip(n)
refused main.flet:4 shortcuts.slice: no certain rewrite (to check: 'print(xs.skip(1).take(2));')
  'xs[1:3]' (shortcuts.slice) is not part of edition test-next, the edition frog migrate moves the project to. Write 'xs.skip(1).take(2)'; frog migrate moves a project from an older edition.
not migrated: 1 place cannot be moved with certainty; rewrite each by hand in a form both editions accept. No file was changed.
exit 1
```

`frog migrate --check` does the same without writing anything (exit 1 when there is something to move). Without
`FROGLET_EDITIONS_TEST`, `frog migrate --list` shows the one real edition, and `frog migrate` says there is nothing to
migrate. `Tools/FrogCliSelfHost/tests/Migrate.sh` runs these commands and compares their output with the blocks above.
