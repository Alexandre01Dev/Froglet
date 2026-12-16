# Print a conversion table with a stepped loop

`for (c in -20..41 step 20)` counts from -20 up to 41 excluded, by 20; convert with Float arithmetic, since `9 / 5` between Ints is 1.

Signatures:
```froglet
module std.math
export fun round(x: Float): Float
```

Output:
```text
-20 C = -4 F, back to -20 C
0 C = 32 F, back to 0 C
20 C = 68 F, back to 20 C
40 C = 104 F, back to 40 C
37 [37 C = 98.6 F, back to 37 C]
```

Not: `Float(celsius * (9 / 5)) + 32.0` — prints `-20 C = 12 F, back to -11.1 C` instead of `-20 C = -4 F, back to -20 C`.

Keywords: temperature conversion, Celsius, Fahrenheit, table, step, range, for loop, integer division
