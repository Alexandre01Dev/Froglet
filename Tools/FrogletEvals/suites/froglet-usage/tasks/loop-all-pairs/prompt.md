# Loop over every pair of elements once

Start the inner loop at `i + 1` so each pair appears once and no element pairs with itself.

Output:
```text
Ada vs Kat
Ada vs Mo
Kat vs Mo
```

Not: `for (j in 0..team.length)` — prints nine lines, from `Ada vs Ada` to `Mo vs Mo`: every pair twice and every player against themselves.

Keywords: pairs, combinations, nested loop, every pair, itertools.combinations, i < j, handshake, round robin
