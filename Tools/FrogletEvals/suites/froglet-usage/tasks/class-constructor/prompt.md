# Declare a class with a constructor

A class lists its fields with `var`, its constructor is `init`, and an object is made by calling the class like a function, without `new`. An `Int` field the constructor forgets silently starts at 0, so assign every field.

Output:
```text
Ada 3
```

Not: `var p = new Player("Bo", 1)` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `class Player(var name: String, var score: Int)` — refused with `FLET1103: Expected OpenBraceToken, found OpenParenthesisToken.`; not an `init` that skips `this.score = score` — prints `Ada 0` instead of `Ada 3`

Keywords: constructor, init, __init__, new, class, fields, object, instance, primary constructor
