# A reference for Tally

Run these commands in this folder:

```sh
frog doc tally.fgram
frog doc tally.fgram --check
frog doc tally.fgram --run-outputs
frog doc tally.fgram --json
frog doc tally.fgram --output book
frog run answer.tally
```

The last command prints `42`. The page shows how to write `total 2 + 5 times 8` and why multiplication comes first.
`arithmetic.fgram` calls the form `Show` and spells the words `show` and `*`. The include in `tally.fgram` changes
all three. Try changing `times` to `by` on the include line. The example in `File` will fail until you change it too.

Only `--run-outputs` runs the example in a bounded VM and compares the captured line with `42` before
writing the page. The other `doc` commands check this calculation statically.
See [Documenting a grammar](../../../Tools/FrogCliSelfHost/Docs/GrammarDoc.md) for a loop example and the limits.
