# Count occurrences with a map

Read the current count with `get(key, 0)`: `counts[w] += 1` reads `counts[w]` first, which stops the program with `FLET2502` the first time a word is seen.

Output:
```text
{a: 3, b: 1, c: 1}
```

Not: `counts[w] += 1` — fails at run time with `FLET2502: Map does not contain key 'a'.`

Keywords: count, counter, frequency, word count, Counter, groupingBy eachCount, histogram, tally, defaultdict(int)
