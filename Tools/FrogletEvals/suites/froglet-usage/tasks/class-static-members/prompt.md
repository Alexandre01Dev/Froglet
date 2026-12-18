# Declare a static field and a static method

`static var` and `static fun` belong to the class and are always reached through its name, inside the class too (`Ticket.issued`); `this.issued` does not find a static field.

Output:
```text
1 2 2
0 1
```

Not: `this.issued += 1` — refused with `FLET1403: Class 'Ticket' has no field 'issued'.`; not `this.number = Ticket.issued` before `Ticket.issued += 1` — prints `0 1 2` instead of `1 2 2`

Keywords: static, class variable, class method, companion object, shared counter, @staticmethod
