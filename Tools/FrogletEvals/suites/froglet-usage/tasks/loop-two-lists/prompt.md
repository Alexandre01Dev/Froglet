# Loop over two lists together

`for (a, b in xs.zip(ys))` pairs the elements and stops at the shorter list; an index loop over the longer one fails past the end of the other.

Output:
```text
Ada 7
Kat 9
```

Not: `for (i in 0..names.length) { print(names[i], scores[i]) }` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: zip, parallel iteration, two lists, pairs, zip(), Enumerable.Zip, lockstep, together
