# Declare an abstract class with an abstract method

An `abstract class` cannot be instantiated, and each `abstract fun` has no body: every concrete subclass must define it, which the compiler checks. A base method returning a placeholder instead lets a subclass forget it.

Output:
```text
7
```

Not: `Account()` — refused with `FLET1428: Abstract class 'Account' cannot be instantiated.`; not a base `fun fee(): Int { return 0 }` that a subclass forgets to override — prints `10` instead of `7`

Keywords: abstract class, abstract method, pure virtual, template method, base class, ABC
