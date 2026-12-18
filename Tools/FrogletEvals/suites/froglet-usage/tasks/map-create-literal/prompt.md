# Create a map literal whose key comes from a variable

A bare name before `:` in a map literal is a String key, not a variable: `{id: 36}` has the key `"id"`. Parenthesize the key to use the variable's value.

Output:
```text
{ada: 36, kat: 30} 2
```

Not: `{id: 36, kat: 30}` — prints `{id: 36, kat: 30} 2` instead.

Keywords: map literal, dictionary, dict, object literal, mapOf, computed key, variable key, HashMap
