# Use only the standard-library names you list

`exclude std` removes the names the standard library puts everywhere; `import std.{print, str}` then brings back just those, and anything else (`max`, `min`...) is undefined.

Output:
```text
value 7!
```

Not: `max(n, 0)` after `exclude std` — refused with `FLET1204: Undefined function 'max'.`

Keywords: exclude, explicit imports, no prelude, restrict globals, namespace hygiene, import list
