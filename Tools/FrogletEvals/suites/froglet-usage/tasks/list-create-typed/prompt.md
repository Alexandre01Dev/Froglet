# Create a list with an element type and add to it

A literal infers its element type, and a type-first declaration states it; `add` appends. Writing at an index past the end does not grow a list, as it does in JavaScript.

Output:
```text
[Ada, Kat, Mo] 3
```

Not: `names[2] = "Mo"` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: list, array, add, append, push, List<T>, literal, ArrayList, mutableListOf
