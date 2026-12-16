# Compare two strings alphabetically (compareTo)

`"a" < "b"` is refused with `FLET1224: Operator '<' requires numeric operands, but found 'String' and 'String'.`, and there is no `compareTo`: sorting the pair orders them ordinally, by UTF-16 code unit, so `"Zoo"` comes before `"apple"`.

Output:
```text
-1 1 -1
```

Not: `a < b` — fails when it runs: `FLET2001: Operator '<' requires numeric operands, found String and String.`

Keywords: compareTo, compare, strcmp, localeCompare, alphabetical order, less than, cmp, ordering
