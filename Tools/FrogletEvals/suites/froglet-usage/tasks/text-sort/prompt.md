# Sort a list of strings

`sort()` sorts the List in place and returns nothing, ordinally: capitals come before lowercase letters. There is no `sorted()` copy (refused with `FLET1213: Undefined native method 'sorted'.`): copy with `[:]` first, since assigning a List shares it.

Output:
```text
[Banana, Cherry, apple, pear]
[pear, Banana, apple, Cherry]
```

Not: `var sorted = names` — prints `[Banana, Cherry, apple, pear]` where the example prints `[pear, Banana, apple, Cherry]`.

Keywords: sort, sorted, order, alphabetical, sort strings, copy list, in place
