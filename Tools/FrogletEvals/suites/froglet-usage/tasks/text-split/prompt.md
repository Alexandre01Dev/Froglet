# Split a string on a separator

There is no `split`: `"a,b".split(",")` is refused with `FLET1213: Undefined native method 'split'.` Cut with `indexOf` and `substring` in a loop, and add the last part after the loop.

Output:
```text
[a, b, , c] 1
```

Not: `while (at >= 0) { … } return parts` — prints `[a, b, ] 0` where the example prints `[a, b, , c] 1`.

Keywords: split, explode, tokenize, separator, delimiter, str.split, String.split, csv
