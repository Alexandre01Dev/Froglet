# Implement several interfaces in one class

List every interface after the colon, separated by commas: `class Frog : Named, Swimmer`. The compiler checks each method; an interface left off the list is simply not implemented, even if the method is there.

Output:
```text
frog
frog swims
```

Not: `class Frog : Named, Swimmer` without its `swim()` method — refused with `FLET1426: Class 'Frog' must implement abstract method 'swim'.`; not `class Frog : Named` that still has `swim()` — prints nothing in place of `frog swims`

Keywords: multiple interfaces, implements, traits, protocols, mixins, multiple inheritance
