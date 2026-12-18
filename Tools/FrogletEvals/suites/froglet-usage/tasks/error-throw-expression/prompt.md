# Fail when a value is missing

`throw` is an expression, so `value ?? throw Error(...)` gives the value or fails right there. A fallback like `?? 0` lets a missing setting through silently.

Output:
```text
8080
CONFIG no port set
```

Not: `require(p != null)` — refused with `FLET1204: Undefined function 'require'.`; not `settings.get("port") ?? 0` — prints `0` instead of `CONFIG no port set`

Keywords: ?: throw, elvis throw, require, orElseThrow, null check, guard let, expect
