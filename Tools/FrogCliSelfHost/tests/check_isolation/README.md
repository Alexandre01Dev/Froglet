# Two meanings of `combine`

`warm` and `cool` include the same rules from `colours.fgram`. Both ask for a
`Primary` left operand and matching colours. Each grammar defines `Primary`
locally. The same Froglet kernel also binds `combine` to a different operation
for each language.

| Input | `warm` | `cool` |
| --- | --- | --- |
| `combine 6 red 7 red` | `6 + 7` | FLINT1009 on `6 red` |
| `combine 6 blue 7 blue` | FLINT1009 on `6 blue` | `6 * 7` |

`main.flet` imports the two accepted files together. Its own `combine` subtracts.
From the repository root, run the regression with a self-hosted frog:

```sh
bash Tools/FrogCliSelfHost/tests/CheckIsolation.sh /path/to/frog /path/to/scratch
```

The test works in a fresh copy. It opens both grammars and all four sources
in one editor session. Changing `require File.left is Primary` to `Secondary`
in `warm.fgram` must reverse only the `warm` column, and only on save. For
the blue input both kernels now run on identical text. Restoring the rule
must bring back the original diagnostics and clear the error on `red.warm`.
