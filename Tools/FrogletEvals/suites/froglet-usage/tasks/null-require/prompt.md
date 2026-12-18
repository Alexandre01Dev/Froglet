# Turn a nullable value into a non-null one, or fail

`value ?? throw Error(code, message)` gives a non-null value or raises a named error; there is no `!!` (it does not parse), and `value as String` fails with a generic cast error.

Output:
```text
Ada
MISSING name is required
```

Not: `name as String` (the nearest thing to `!!`) — prints `FLET2012 Cannot cast null to 'String'.` instead of the named error.

Keywords: !!, requireNotNull, non-null assertion, unwrap, expect, ?? throw, force unwrap, checkNotNull
