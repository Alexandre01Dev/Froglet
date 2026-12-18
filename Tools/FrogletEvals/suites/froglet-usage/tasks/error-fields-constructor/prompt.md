# Declare an error with fields and no constructor

An `Error` subclass whose fields are declared type-first (`String user;`) gets a positional constructor taking them in order; its code is the class name. Named arguments are refused there.

Output:
```text
kat free QuotaError
```

Not: `QuotaError(user: "mo", plan: "pro")` — refused with `FLET1294: Named argument 'user' is not supported: implicit Error constructors take positional arguments only.`; not the two fields declared in the other order — prints `free kat QuotaError` instead of `kat free QuotaError`

Keywords: exception fields, error data, implicit constructor, data exception, positional constructor
