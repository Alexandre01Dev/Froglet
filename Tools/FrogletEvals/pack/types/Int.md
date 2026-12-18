# Int

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Int); Editors/Language/froglet-language.json (types: Int, its documentation).

Simple signed integer alias for Int64.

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

Other examples that name it: `num-percent`, `list-fill-n`, `null-print`, `num-int-to-float`, `list-sum`, `map-create-literal`, `num-range-list`, `num-byte-overflow` and 212 more.
