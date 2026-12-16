# Loop over the characters of a string

`for (c in "frog")` is refused with `FLET1219: Cannot iterate over 'String'. A for-in collection must be a non-null List, Map, Set or Deque.` Loop over the positions: `0..word.length` already stops before the length, so Kotlin's `0..word.length - 1` skips the last character.

Output:
```text
0 f
1 r
2 o
3 g
```

Not: `for (i in 0..word.length - 1)` — prints 3 lines and stops: `3 g` is missing.

Keywords: iterate characters, for each char, chars(), toCharArray, loop string, characters, enumerate
