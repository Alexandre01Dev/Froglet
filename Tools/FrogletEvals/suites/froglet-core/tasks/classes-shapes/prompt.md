Write a class `Shape`, built with `Shape()`, that has a string field `name` (`shape` for a plain shape), a method `area()` returning an integer (0 for a plain shape) and a method `describe()` returning the text `<name> of area <area>`.

Then write two classes that extend `Shape`: `Rectangle`, built with `Rectangle(width, height)` (two integers) and named `rectangle`, and `Square`, built with `Square(side)` (an integer) and named `square`. Each overrides `area()`; `describe()` is written once, in `Shape`, and must use the overriding `area()`.
