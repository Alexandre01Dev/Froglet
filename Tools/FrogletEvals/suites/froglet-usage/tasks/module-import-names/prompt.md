# Import a few names from a module

`import std.math.{floor, ceil}` brings just those names, usable without a prefix. `floor` goes down for negative values, where `Int(...)` goes toward zero.

Output:
```text
2 -3 30
```

Not: `import std.math.{floor, ceil, pi}` — refused with `FLET1306: Module 'std.math' does not export 'pi'.`; not `Int(value / 10.0)` — prints `2 -2 30` instead of `2 -3 30`

Keywords: import names, from import, selective import, named import, import list, destructuring import
