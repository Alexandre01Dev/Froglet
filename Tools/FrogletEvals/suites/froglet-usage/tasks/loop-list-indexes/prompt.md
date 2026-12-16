# Loop over the indexes of a list

`for (i in 0..xs.length)` visits every index, because the end is excluded. Kotlin's `0..xs.length - 1` loses the last element, since `..` binds looser than `-`.

Output:
```text
0 Ada
1 Kat
2 Mo
```

Not: `for (i in 0..names.length - 1)` — prints `0 Ada` / `1 Kat` instead.

Keywords: indices, index loop, for i, 0 until size, range(len()), lastIndex, indexes, enumerate
