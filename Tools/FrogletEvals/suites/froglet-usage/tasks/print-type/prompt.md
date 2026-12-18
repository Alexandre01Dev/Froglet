# Print the type of a value

`typeOf(value)` names the type the value has when the program runs: `List`, not `List<Int>`, and `Int` for every integer width.

Output:
```text
Int Float String List Int
true
```

Not: `typeOf(xs) == "List<Int>"` — prints `false` where the example prints `true`.

Keywords: typeOf, type, typeof, getClass, runtime type, ::class, type(x), instanceof
