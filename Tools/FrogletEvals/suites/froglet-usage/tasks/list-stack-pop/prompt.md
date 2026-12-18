# Use a list as a stack (push, peek, pop)

A list is Froglet's stack: `add` pushes, `last` peeks and `pop()` removes and returns the last element. Both `last` and `pop()` fail on an empty list, so test `length` first.

Output:
```text
delete
delete
paste
type
```

Not: `for (i in 0..4) { print(undo.pop()) }` on a list of three — fails at run time with `FLET2507: pop() requires a non-empty List.`

Keywords: stack, push, pop, peek, last, removeLast, LIFO, Stack, ArrayDeque
