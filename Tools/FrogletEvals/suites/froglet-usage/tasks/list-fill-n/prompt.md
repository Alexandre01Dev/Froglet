# Create a list holding n copies of a value

`resize(n, fill)` grows a list to `n` elements by appending `fill`. Python's `[0] * 5` does not exist (`FLET1224: Operator '*' requires numeric operands, but found 'List<Int>' and 'Int'.`).

Output:
```text
[0, 0, 0, 0, 0]
```

Not: `range(0, 5)` — prints `[0, 1, 2, 3, 4]` instead.

Keywords: fill, repeat, n copies, [0] * n, List.filled, Array(n), arrayOf, resize, initialize list
