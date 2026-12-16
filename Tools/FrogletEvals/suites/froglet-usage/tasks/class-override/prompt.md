# Override a method in a subclass

A method with the same name and parameters replaces the inherited one, and calls through the base type reach it. Write `override`: it is optional, but with it a misspelled name is an error instead of a new method.

Output:
```text
a shape
a circle of radius 1.5
```

Not: `override fun descripe()` — refused with `FLET1430: Method 'Circle.descripe' is marked override but no inherited method was found.`; not `fun descripe()` without `override` — prints `a shape` instead of `a circle of radius 1.5`

Keywords: override, polymorphism, virtual method, dynamic dispatch, subclass, @Override
