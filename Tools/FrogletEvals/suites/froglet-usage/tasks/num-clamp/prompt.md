# Clamp a value between a minimum and a maximum

`clamp(value, minimum, maximum)`: the value comes first. With the bounds first, `clamp(0, 100, value)` fails when it runs as soon as the third argument is below the second.

Output:
```text
0
50
100
```

Not: `clamp(0, 100, value)` — fails when it runs: `FLET3002: clamp requires minimum <= maximum, neither of them NaN, but received 100 and -5.`

Keywords: clamp, coerceIn, limit, bound, constrain, Math.clamp, between min and max
