# Build a new map with transformed values

There is no `mapValues`: `map.map(...)` gives a List, so build the new map in a loop.

Output:
```text
{tea: 3 EUR, cake: 5 EUR}
```

Not: `prices.map((item, price) -> "${price} EUR")` — prints `[3 EUR, 5 EUR]` instead.

Keywords: mapValues, transform values, dict comprehension, Object.fromEntries, map entries, ToDictionary, new map
