# Swap two elements of a list

There is no destructuring swap (`xs[0], xs[2] = xs[2], xs[0]` does not parse): go through a temporary.

Output:
```text
[c, b, a]
```

Not: `xs[0] = xs[2]` then `xs[2] = xs[0]` — prints `[c, b, c]` instead.

Keywords: swap, exchange, Collections.swap, tuple swap, temp variable, destructuring
