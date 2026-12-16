# Pass an object's method as a callback

A method cannot be taken as a value (`clicker.click` is refused): wrap the call in a lambda, `fun() { target.click() }`, which keeps the object.

Output:
```text
2
```

Not: `return target.click` — refused with `FLET1403: Class 'Clicker' has no field 'click'.`; not `return target::click` — refused with `FLET1101: Expected ';' or a line break between statements.`

Keywords: method reference, bound method, ::, delegate, callback, this binding, method as value
