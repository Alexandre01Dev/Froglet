# How a language gets its library

`frog build --lib --for python scoring.flet` builds the C library of `scoring.flet`, writes its description,
`build/scoring.api.json`, and hands that text to one **writer** per language. A writer gives back the files of a package that
reads as if it had been written in that language.

To add one, three things:

1. **`<Language>.flet` in this folder**, with one exported function,
   `fun swiftPackage(library: BoundLibrary, target: BindingTarget): BindingPackage`. `Python.flet` is the shortest to read,
   `CSharp.flet` the one to copy for a language with static types.
2. **`Tools/FletLlvm/runtime/bindings/<language>.template`**: what is the same for every library (loading it, calling, reading
   an error, reading and writing bytes), in that language, with `@NAME@`-like words `target.template(...)` fills. It is read
   when frog runs, so a change of it needs no build of frog.
3. **One line in `bindingLanguages()`**, in `Bindings.flet`.

Give the methods of your class names of their own: a thread of frog finds a method by its name and its number of parameters, and
one named as a method of the compiler's gives `FLET1983`, far from your file.

A language that calls C through functions of a shape of its own (Java's native methods, Node's addons) gets them in C: the writer
gives `made.bridge`, a `BindingBridge` with that C, the names its loader looks for, and what to do with the shared library frog
makes of it and of the objects of the library, usually `made.data(path, bytes)`. The user needs no C compiler.

PHP and Lua go through C too, and share what JavaScript has: `NativeCalls.flet` writes one `run` for each function, which takes parts
(`native-calls.template`), and an array of them all; `php-bridge.template` and `lua-module.template` are what is their own.
`Scripting.flet` holds what the writers of languages without types share.

Dart calls the functions of the library as they are, but one of its own only from the isolate that gave it: `dart-bridge.template` is the C
that knows which isolate calls, and keeps the functions given to the library.

No other file changes. A writer never looks at the module, the header or the machine: when the description lacks something,
the description is what must change.

**A language that calls C through functions of a shape of its own**, as Java's machine (JNI) or Node do, gives a `BindingBridge` with its
package (`Files.flet`): the C of those functions, which frog compiles with the library into one shared library, and what to make of its
bytes. `Java.flet` does. What else such a language needs of the command, a package's name for instance, is in `target.asked`, and what it
cannot offer goes in `made.warnings`.

**Test it** on `Tools/FrogCliSelfHost/tests/foreign/lib-python/club.flet`, which has every kind of value: a folder
`tests/foreign/lib-<language>` whose `command` builds that file, as `lib-rust` does, and a program that prints what `lib-rust`'s
prints. Then one folder more in `Examples/Interop/library`, and a column in `Docs/froglet/libraries.md`.

To try a writer without building frog: `Tools/FrogCliSelfHost/assemble.sh <folder>` puts the sources of frog in one folder; a
program of ten lines there that calls `readDescription` and the writer runs with `frog run`.

## What a writer has to do

- **Load the library**, once, and check `<name>_abi_version()` against `library.abi`.
- **Give each thread a runtime of its own**, made by `library.own["shared"]` the first time it calls, let go by
  `library.own["destroy"]` when the thread, or the language's environment, ends. The library starts with the first and stays
  until the process ends. A language whose tasks move between threads takes one from a pool for the call and the reading of its
  error. No lock is needed: any thread may call, the library makes the others wait.
- **Call `function.link`**, always: `(runtime, object if it is a method, the parameters, a pointer to the result)`, and look at
  the status it returns. Anything but 0 is an error: `code` and `message` of the same runtime say which, until its next call.
  Raise it as the language does, with the code kept.
- **Let go of what the library holds** when the language does: `klass.release(handle)`, from any thread, a collector's too; it
  never waits.
- **Write names as the language does**: `snakeCase`, `pascalCase`, `camelCase` and `upperSnakeCase` in `Description.flet`; a word
  the language keeps gets what is usual there. Overloads: `function.overload` is the end that tells one from the others.
- **Two names that are one there** are told apart before your writer is called: give your language its `NameHabits` in `Bindings.flet`, the
  function that says what it makes of a name, and whether a field's setter is a function. `tests/foreign/lib-one-name` has them all.
- **Keep your own names out of the way.** A library may have a type called `Path`, `Reader` or `Box`, and a parameter called
  `result` or `value`: what the code you write uses for itself goes in a module, a namespace or under a name that no library would
  have. `tests/foreign/lib-names` is full of such names.
- **Give it functions**, when `library.takesFunctions()`: below.
- **Say what is missing**: `library.skipped`, in a comment.
- **Notice a new build of the library**, when the tools of the language do not: `go build` keeps the program it linked with the old
  file. `target.buildNumber()`, written in a source, is another number when the static library is.
- **Give a map's entries in one order**, when the language has none: the library keeps the order it is given, and two runs of one
  program would answer differently.

## How a value crosses

`value.cross` says it, for a parameter and for a result. There is nothing else: no struct is ever passed by value.

| `cross` | What it is | A parameter | A result, by a pointer |
|---|---|---|---|
| `number` | Int, Float, Bool, an enum whose cases hold nothing | the C number: `Int` `int64_t`, `Float` `double`, `Bool` one byte, `Int8`... `UInt64`, `Float32` theirs, an enum `int32_t` | the same |
| `text` | String | UTF-8 bytes, their count (`size_t`); no end mark needed | `{ char *utf8; size_t length; }`, copied, then freed by `own["free"]` |
| `struct` | a record of numbers | a pointer to the C struct: `record.offsets`, `record.size` | room for one |
| `object` | an instance of a class, null when its type ends with `?` | what the library gave, or 0 | a new one: this side owns it |
| `function` | a function of this language | a pointer to `{ call, context, release }`, `own["function"]` in C: below | never |
| `bytes` | everything else: `List`, `Set`, `Map`, what may be null, a record or an enum that holds more | the bytes, their count | as a text: copied, then freed |

What an object is known by is not an address: never read it, keep it as an integer or an opaque pointer.

## A function given to the library

`value.type` is `fun(String, Int): Int`: its `parts` are the parameters, then the result, `Void` for none.
`Docs/froglet/c-abi.md`, "Functions given to the library", says what the three fields do. In a writer:

- `context` is a number or an address by which the call finds the function. It is let go of by `release`, and by nothing else once
  the library was called: also when the call fails. If the call never happens (another argument is refused first), let go of it.
- `call` reads the arguments with what reads a result, one after the other, calls, writes the answer with what writes a parameter,
  and gives it by `own["set"]`. **No exception may leave it**: catch everything, write its name and its message as two texts, return 1.
- Keep the last answer until the next one when it holds objects (`library.holdsObject(type)`): the library reads them after the
  call.
- Remember what was caught, for the thread. When the call that led there fails with the same code and message, raise that again,
  not the library's error.
- What does this for every library goes in a second template, `<language>-functions.template`, written only when it is needed.

A language whose functions run on one thread only (JavaScript, Dart, Lua) refuses a call from another: an error, `FLET3108`.

## Values as bytes

One after the other, nothing between, little-endian. Three shapes: a byte, eight bytes, and a count followed by that many
things.

| Type | Bytes |
|---|---|
| `Bool` | one, 0 or 1 |
| `Int` and every whole number | eight, signed; a `UInt64` too, which Froglet holds none of above the greatest Int |
| `Float`, `Float32` | eight, a `double` |
| `String` | the count of its UTF-8 bytes in eight, then they |
| `T?` | one byte, 0 for null; 1, then the value |
| `List<T>`, `Set<T>` | the count in eight, then each value |
| `List<UInt8>` | the count in eight, then the bytes as they are: `type.isBytes()` |
| `Map<K, V>` | the count in eight, then each key and its value |
| a record | its fields, in their order; one without fields, a byte, 0 |
| an enum | the number of its case in eight, then what that case holds |
| an object, or null | what it is known by in eight, 0 for null. In a parameter it is lent; in a result this side owns it |

The library checks every byte it is given: a wrong count, a number outside its type, a text that is not UTF-8 or an object
that is gone is an error with a message (`FLETC1517`), never a crash. A writer checks only what gives its users a better one.

## The description

`readDescription` (`Description.flet`) gives it as classes; this is the file, for a writer that is not part of frog.

```json
{
  "format": 1, "module": "scoring", "language": "froglet", "source": "scoring.flet", "doc": "...",
  "reach": { "by": "c", "load": "scoring", "abi": 2, "revision": 1, "shared": "scoring_runtime_shared", "...": "..." },
  "items": [
    { "kind": "enum", "name": "Medal", "cross": "number", "cases": [{ "name": "Gold", "value": 0 }] },
    { "kind": "record", "name": "Jump", "cross": "struct", "layout": { "size": 24, "align": 8, "offsets": [0, 8, 16] },
      "fields": [{ "name": "distance", "type": "Int" }] },
    { "kind": "object", "name": "Scorecard", "release": "scoring_Scorecard_release", "number": 0, "is": ["Card"], "members": [
      { "kind": "function", "name": "new", "role": "new", "link": "scoring_Scorecard_new", "params": [], "returns": {} }] },
    { "kind": "function", "name": "best", "link": "scoring_best_p",
      "params": [{ "name": "first", "type": "Jump", "cross": "struct" }], "returns": { "type": "Jump", "cross": "struct" } }
  ],
  "skipped": [{ "name": "", "why": "..." }]
}
```

- Types are Froglet's own words: `Map<String, List<Int?>>`. `readLibType` (`Cli/LibTypes.flet`) takes one apart.
- `role` is `new`, `get` or `set`; without it a member is a method, or a function of the class when `static` is true. A named
  constructor is `new` with a `name` of its own.
- `default`, on a parameter that a call may leave out: a number or a Bool as Froglet writes it, a String's text, or `null`; for
  a List, a Set or a Map an array of those, each key before its value (`givenMany`: a language that does not write one has every
  call give that parameter).
- `number`: what `own["type"]` (`scoring_object_type`) answers for an object of the class. An object given as one class may be
  of another that extends it (`library.below(name)`): ask only then.
- `own["identity"]` (`scoring_object_identity`) answers the same number for two handles of one object, while they are held: for a
  language where `==` finds an object again.
- `is`: the class it extends first, then the interfaces, those of the library only. `"interface": true` has no constructor.
- An enum whose cases hold something has `"cross": "bytes"`, and `fields` in those cases, named `value`, or `value1`, `value2`.
- `c` is the function a C program calls, `link` the one to call from here; they differ when a value is a struct or bytes.
- `result`: the function returns a Froglet `Result`, whose `Err` is an error like the others (status 1 instead of 2).
