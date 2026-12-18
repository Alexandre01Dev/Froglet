# Call one method from another in the same class

A method calls another method of its own object through `this.`, exactly as it reads a field. A bare call looks for a top-level function, and finds one if the file has a function of that name.

Output:
```text
empty
1 items
```

Not: `if (isEmpty())` — refused with `FLET1204: Undefined function 'isEmpty'.`; not `if (isEmpty())` while the file has a top-level `fun isEmpty()` — prints `empty` instead of `1 items`

Keywords: this, self, method call, helper method, member function, implicit receiver
