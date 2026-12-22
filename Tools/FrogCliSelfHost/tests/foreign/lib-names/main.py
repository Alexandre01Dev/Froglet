import names
from names import Action, Box, Given, Kind, Native, Object, Option, Path, Reader, Text, Value

held = Object()
held.handle = 4
print(names.call(1, 2, 3), Object.make(9), held.object(), Box(held).to_string())
print(names.bytes([1, 2], {"a": 1}, Path("x", self_=5, class_=1), b"abc"), names.bytes([], {}, None, b""))
print(names.each(lambda count, text: count * 10 + len(text), Text([1, 2, 3], Path("ab", 0, 0)), Value(7, True)))
print(names.keep(lambda: None, held).object(), names.keep(lambda: Object(), held).object())
print(names.go(Action.Go(Kind.SOME)) == Action.Then(Action.Go(Kind.SOME)), names.go(Action.Stop) == Action.Then(Action.Stop), names.go(Action.None_) == Action.Then(Action.None_))
print(len(names.options(Option(3, []))), names.options(Option(3, []))[1].box[0].some, names.options(Option(None, []))[0].some is None)
print(names.name("x", Kind.DEFAULT), names.self_(Reader(), True, 0.5), type(Given()).__name__, type(Native()).__name__)
