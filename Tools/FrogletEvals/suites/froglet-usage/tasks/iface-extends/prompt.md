# Make one interface extend another

An interface extends another with a colon, `interface Pet : Named`, not `extends`. A class that implements `Pet` is then also a `Named`; copying `name()` into `Pet` instead does not make it one.

Output:
```text
Mo Kat
true
```

Not: `interface Pet extends Named` — refused with `FLET1103: Expected OpenBraceToken, found ExtendsKeyword.`; not an `interface Pet` that repeats `fun name()` instead of extending `Named` — prints `false` instead of `true`

Keywords: interface inheritance, extends, sub-interface, protocol inheritance, supertrait
