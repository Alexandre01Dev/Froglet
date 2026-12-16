# Use a standard module under a short name

`include std.math as math` brings the module's functions under `math.`; `import math` (Python) is refused. `math.round` rounds a half away from zero, and `Int(...)` truncates.

Output:
```text
5 2.35 -1
```

Not: `import math` — refused with `FLET1301: An import must contain a module path and a symbol.`; not `Int(value * 100.0) / 100.0` — prints `5 2.34 -1` instead of `5 2.35 -1`

Keywords: import, include, module alias, import as, namespace, std.math, using
