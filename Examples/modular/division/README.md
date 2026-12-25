# One expression, three meanings

Run these commands from this folder. The three input files contain exactly `5 / 2`.

| Command | Output | Implementation |
|---|---|---|
| `frog run integer/example.calc` | `2` | Divide two integers. |
| `frog run decimal/example.calc` | `2.5` | Multiply the numerator by `1.0` before dividing. |
| `frog run symbolic/example.calc` | `Fraction(5, 2)` | Construct a record in [fraction.flet](fraction.flet). |

[project.pad](project.pad) chooses a grammar by folder. All three include
[ratio.fgram](ratio.fgram), which calls `math.divide`. Each grammar defines
that operation locally. No grammar overrides `core.divide`.

This example accepts one division of two unsigned whole numbers. The symbolic
version rejects a zero denominator and keeps the original operands. It does
not reduce fractions or implement symbolic algebra.
