# Format a number with thousands separators

Put a comma before a digit when the number of digits left after it is a multiple of 3, counting from the right, not from the left.

Output:
```text
1,234,567 999 1,000
```

Not: `i % 3 == 0` — prints `123,456,7 999 100,0` where the example prints `1,234,567 999 1,000`.

Keywords: thousands separator, group digits, format number, comma, NumberFormat, {:,}, toLocaleString
