# Give a generic function's type argument explicitly

`wrap<Float>(1)` fixes `T` instead of inferring it from the argument, so the list is a `List<Float>` and accepts `0.5`.

Output:
```text
[1, 0.5] [1] Int
```

Not: `List<Float> c = wrap(1)` — refused with `FLET1215: Cannot assign a value of type 'List<Int>' to variable 'c' of type 'List<Float>'.`

Keywords: explicit type argument, type annotation, turbofish, generic call, inference, <Float>
