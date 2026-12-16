# Check a nullable string for null or empty

Test `text == null` first: after it, `text` is known not to be null on the right of `||`. `text?.length == 0` is false for null.

Output:
```text
true true false
```

Not: `text?.length == 0` — prints `false true false` where the example prints `true true false`.

Keywords: isNullOrEmpty, null or empty, String?, nullable string, IsNullOrEmpty, optional, null check
