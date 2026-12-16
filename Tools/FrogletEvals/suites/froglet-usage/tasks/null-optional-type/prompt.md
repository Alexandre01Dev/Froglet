# Use Optional instead of a nullable type

`Optional<T>` is the same value as `T?` with `hasValue`, `value` and `orElse`; `value` on an empty one fails, so read it with `orElse` or after `hasValue`.

Output:
```text
true 42 false
0
```

Not: `none.value` on an empty Optional — fails at run time with `FLET2005: Expected a value of type 'Int', found 'Null'.`

Keywords: Optional, hasValue, orElse, isPresent, get, Option, Maybe, unwrap_or
