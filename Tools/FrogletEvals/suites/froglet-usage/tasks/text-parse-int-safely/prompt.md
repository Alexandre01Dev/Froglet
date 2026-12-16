# Parse a number that may be invalid (toIntOrNull)

Return `null` as soon as a character is not a digit: `indexOf` answers `-1` for it, which would otherwise be added as a digit.

Output:
```text
12 -1 -1
```

Not: `value = value * 10 + digit` — prints `12 119 -1` where the example prints `12 -1 -1`.

Keywords: toIntOrNull, tryParse, int.TryParse, parse or null, safe parse, invalid number, NumberFormatException, validate digits
