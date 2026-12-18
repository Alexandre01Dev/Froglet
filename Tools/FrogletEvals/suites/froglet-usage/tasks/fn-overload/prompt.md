# Overload a function on parameter types

Functions may share a name when their parameter types cannot hold the same value (String, List, Bool); Int and Float overlap, and so do overloads that differ only in their return type.

Output:
```text
4 3 1
```

Not: `fun size(n: Int)` beside `fun size(x: Float)` — refused with `FLET1442: Function 'size(x: Float)' overlaps 'size(n: Int)' (line 12): a call with 1 argument(s) can fit both. Overloads must differ in a parameter whose types cannot hold the same value (Any overlaps every type, and all numeric types overlap each other).`; not `fun size(text: String): Bool` beside `fun size(text: String): Int` — refused with `FLET1207: Function 'size(text: String)' is already declared with these parameter types (line 1).`

Keywords: overloading, overload, same name, method overloading, multiple dispatch, signature
