# Concatenate two lists

`+` does not join lists (`FLET1224: Operator '+' requires two numbers or two Strings, but found 'List<Int>' and 'List<Int>'.`): copy the first and add the second's elements (or `[a, b].flatMap(l -> l)`).

Output:
```text
[1, 2, 3, 4] [1, 2]
```

Not: `var both = a` then adding to `both` — prints `[1, 2, 3, 4] [1, 2, 3, 4]` instead.

Keywords: concat, concatenate, plus, +, addAll, extend, merge lists, append list, spread
