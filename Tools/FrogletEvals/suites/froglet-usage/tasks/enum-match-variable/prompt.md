# Compare a payload with a variable in a match

A name in a pattern always binds a new variable, even when a variable of that name exists, so `.At(target)` matches every value. Bind the payload, then compare it in the arm.

Output:
```text
hit near miss
```

Not: `.At(target) => "hit"` — prints `hit hit miss` instead of `hit near miss`

Keywords: pattern variable, binding, shadowing, match against variable, pinned pattern, guard
