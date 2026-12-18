# Copy an object instead of sharing it

Assigning or passing an object shares it: both names see every change. To get an independent object, build a new one from the fields.

Output:
```text
7 2 1 9
```

Not: `fun copy(): Vec { return this }` — prints `7 9 7 9` instead of `7 2 1 9`

Keywords: copy, clone, reference semantics, shallow copy, aliasing, object identity, copy constructor
