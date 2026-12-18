# Use enum values in lists, maps and sets

Enum values work as list items, map keys and set elements, payloads included. Reading a missing key with `map[key]` is a run-time error, so count with `get(key) ?? 0`.

Output:
```text
{Apple: 2, Plum: 1}
1 true
```

Not: `counts[f] += 1` — fails at run time with `FLET2502: Map does not contain key 'Apple'.`

Keywords: enum map, EnumMap, enum set, dictionary, counting, group by enum, frequency
