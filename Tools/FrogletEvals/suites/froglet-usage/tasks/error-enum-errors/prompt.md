# Describe the possible errors with an enum

An enum as the error type, `Result<Int, ConfigError>`, lists every failure with its data, and a `match` on the `Err` payload handles each case.

Output:
```text
width 800
height 9000 too big
missing depth
```

Not: `return Err("missing ${name}")` in a function returning `Result<Int, ConfigError>` — refused with `FLET1217: Function 'setting' returns 'Result<Int, ConfigError>', but this expression is 'Result<Any, String>'.`; not `Int value = values[name]` — fails at run time with `FLET2502: Map does not contain key 'depth'.`

Keywords: error enum, sealed error, error codes, typed errors, custom error type, Result error type
