# Divide negative integers rounding down (floor division)

Integer `/` truncates toward zero: `-7 / 2` is `-3`, not Python's `-4`. `math.floor` on that result is too late: the fraction is already gone.

Output:
```text
-3 -4 3
```

Not: `Int(math.floor(a / b))` — prints `-3 -3 3` where the example prints `-3 -4 3`.

Keywords: floorDiv, floor division, //, negative division, truncate, Math.floorDiv, div_euclid, rounding
