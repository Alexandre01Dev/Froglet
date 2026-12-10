# canon.test

Assertions, snapshots and a runner. A failed assertion throws an `Error` with code `CANON_TEST` and a message that
shows both values, so it works under `frog test` (files ending in `_test.flet`, functions named `test…`) and in a
`Suite`, which runs the same tests as a program on every tier (VM, IL, native).

- `expect`, `expectTrue`, `expectFalse`, `expectEqual` / `expectNotEqual` (deep: lists and maps by their elements),
  `expectNear`, `expectNull`, `expectNotNull`, `expectContains`, `expectOk`, `expectErr`, `expectThrows`, `fail`.
- `Snapshots(folder).check(name, text)`: records the text the first time, compares it afterwards;
  `CANON_UPDATE_SNAPSHOTS=1` records again.
- `Suite(name).test(name, body).runAndExit()`.

```froglet
import canon.test.{expectEqual, expectOk};
import canon.text.{parseInt};

fun testParse() {
    expectEqual(expectOk(parseInt("42")), 42);
}
```
