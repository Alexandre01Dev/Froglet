# Print a value that may be null

`print` refuses a `T?` (`FLET1216: Argument for native parameter 'values' expects 'Any', but received 'Int?'.`), and so does `+`: interpolate it, which shows `null`, or give a fallback with `??`.

Output:
```text
found: null
-1
```

Not: `"found: ${found ?? 0}"` — prints `found: 0` / `-1` instead.

Keywords: print null, toString, string interpolation, nullable print, str, display, null text
