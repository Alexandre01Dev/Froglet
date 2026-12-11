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
import canon.test.{expectEqual, expectOk, expectErr, expectNear, expectThrows, FAILURE_CODE};
import canon.text.{parseInt};

fun testParse() {
    expectEqual(expectOk(parseInt("42")), 42);
    expectErr(parseInt("forty-two"));
    expectNear(0.1 + 0.2, 0.3, 0.000001);
}

testParse();
print("testParse passed");
Error wrong = expectThrows(fun() { expectEqual(expectOk(parseInt("41")), 42, "the answer"); }, FAILURE_CODE);
print(wrong.message);
```

```output
testParse passed
the answer: expected 42, got 41
```
