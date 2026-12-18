# Bring every function of a module into scope

`include std.math` without an alias makes all its exports global (`PI`, `pow`, `sqrt`); `import std.math.*` does the same. The constant is `PI`, upper case.

Output:
```text
3.141592653589793 12.566370614359172
```

Not: `from std.math import *` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `pi * pow(radius, 2.0)` — refused with `FLET1202: Undefined name 'pi'.`; not `3.14 * pow(radius, 2.0)` — prints `3.14 12.56` instead of `3.141592653589793 12.566370614359172`

Keywords: wildcard import, import *, from module import *, using static, include all, global import
