# Check for null before using a value

After `if (name == null) { return ... }`, `name` is non-null below (a smart cast, as in Kotlin). `?.` inside a String gives the text `null` instead.

Output:
```text
Hello, KAT
Hello, stranger
```

Not: `"Hello, ${name?.toUpper()}"` — prints `Hello, KAT` / `Hello, null` instead.

Keywords: null check, smart cast, narrowing, if not null, guard, != null, early return, type guard
