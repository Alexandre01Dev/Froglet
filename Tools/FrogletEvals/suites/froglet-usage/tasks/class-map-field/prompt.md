# Count things in a map held by an object

Reading a missing key with `map[key]` is a run-time error, so `+=` on a new key fails. `map.get(key)` returns null for a missing key, and `?? 0` turns that into a starting count.

Output:
```text
{a: 2, b: 1} 2
```

Not: `this.counts[word] += 1` — fails at run time with `FLET2502: Map does not contain key 'a'.`

Keywords: map field, dictionary, counter, defaultdict, getOrDefault, word count, HashMap
