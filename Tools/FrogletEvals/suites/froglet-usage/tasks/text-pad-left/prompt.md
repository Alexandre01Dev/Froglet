# Pad a string on the left to a width (padStart)

`text.padStart(width, fill)` does it (text-repeat-method). By hand: build the padding with `resize` and `join()`. A negative count is a runtime error, so bound it with `max(0, …)` for text already wider than the width.

Output:
```text
[   42]
007 12345
```

Not: `pad.resize(width - text.length, fill)` — fails when it runs: `FLET3002: resize expects a length from 0 to 2147483591.`

Keywords: padStart, padLeft, rjust, left pad, PadLeft, align right, fill, width
