# Chain lookups that may each be missing

`map.get(key)?.get(other) ?? fallback` stops at the first null; indexing `map[key][other]` fails with `FLET2502` at the first missing key.

Output:
```text
Lyon
unknown
```

Not: `users["mo"]["city"]` — fails at run time with `FLET2502: Map does not contain key 'mo'.`

Keywords: safe call, ?., optional chaining, nested lookup, null propagation, chain, get, dig
