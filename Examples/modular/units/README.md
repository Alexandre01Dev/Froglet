# Adding distances and durations

Run `frog run main.units` in this folder. It prints:

```text
15
10
```

`show` takes a sum of distances or a sum of durations. `walk` only takes distances.
Both commands print the total. The grammar removes the units when it writes the
Froglet program, so it checks them first.

Try changing `5m` on the second line to `5s`. `frog check main.units` reports
`FLINT1009` at `5s`: the left side is a length and the right side is a time.
Changing all three terms to seconds gives a valid sum, but `walk` points at the
whole sum and asks for a distance. An empty file fails the `File.lines`
check (`FLINT1008`).
