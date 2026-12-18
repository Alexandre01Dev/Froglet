# Make a field private

`private var` hides a field from code outside the class; methods cannot be private yet. A method may not share its name with a field, so a getter needs its own name.

Output:
```text
5
```

Not: `Wallet().coins` outside the class — refused with `FLET1411: Field 'coins' is private to class 'Wallet'.`; not `private fun check()` — refused with `FLET1103: Expected IdentifierToken, found FunKeyword.`; not `fun coins(): Int` beside the field `coins` — refused with `FLET1402: Class member 'coins' is already declared.`

Keywords: private, encapsulation, getter, access modifier, hidden field, protected, information hiding
