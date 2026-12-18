# Build a map from a list of keys and a list of values

`keys.zip(values).collect()` pairs them into a map, stopping at the shorter list; an index loop over the keys fails when the values run out.

Output:
```text
{ada: 36, kat: 30}
```

Not: `for (i in 0..names.length) { ageOf[names[i]] = ages[i] }` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: zip, dict(zip()), associate, toMap, zip to map, pairs, two lists, fromEntries
