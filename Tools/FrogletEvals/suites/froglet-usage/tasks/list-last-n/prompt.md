# Take the last n elements of a list

`xs[-3:]` is the last three elements, or the whole list when it is shorter. Computing the start as `xs.length - 3` goes negative on a short list, and a negative start counts from the end.

Output:
```text
[3, 4, 5] [1, 2]
```

Not: `xs[xs.length - 3:]` — prints `[3, 4, 5] [2]` instead.

Keywords: takeLast, last n, tail, suffix, xs[-n:], negative slice, end of list
