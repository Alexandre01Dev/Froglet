# Change an object's field from a lambda made in a method

A lambda created inside a method captures `this`, so `this.count += step` changes the object later. Copying the field into a local first changes only the copy.

Output:
```text
12
```

Not: `var count = this.count; return fun() { count += step }` — prints `0` instead of `12`

Keywords: capture this, closure in method, self in closure, callback, bound this, arrow function this
