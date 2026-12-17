# Float

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Float); Editors/Language/froglet-language.json (types: Float, its documentation).

Simple floating-point alias for Float64; accepts integer values.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun toFixed(digits: Int): String`: Returns the number written with the given count of digits after the point, rounded half away from zero. @param digits Digits after the point, from 0 to 20. Examples: `num-money-cents`, `num-percent`.

## Example

Example `num-money-cents` (Tools/FrogletEvals/suites/froglet-usage/tasks/num-money-cents): Add money amounts without Float errors. Its output is checked by `verify`.

```froglet
Int a = 10
Int b = 20
Int cents = a + b
print(cents == 30, (Float(cents) / 100).toFixed(2))
```

Output:

```text
true 0.30
```

Other examples that name it: `num-percent`, `print-float`, `print-large-small-float`, `num-fixed-decimals`, `num-int-to-float`, `num-int-float-mix`, `list-average`, `num-nan` and 39 more.
