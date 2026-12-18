# Froglet: the rules

Froglet is statically checked. Write only the forms below; a form not listed may not exist.

## Values and types
- `var x = 1` infers the type; `Int n = 3`, `String? s = null`, `List<String> names = []` state it.
- Types: `Int` (64-bit; overflow is error FLET2003), `Float`, `Bool`, `String`, `Void`.
- There is no Char: one character is a one-letter String, `s.substring(i, 1)`.
- `/` between two Ints truncates toward zero: `Float(total) / scores.length` for a Float.
- `Int(x)` truncates a Float toward zero; round with `Int(math.round(x))`.
- `%` keeps the sign of the left side: `-7 % 3` is `-1`.
- Division by zero fails (FLET2002), for Floats too: check the divisor.
- No power operator: `math.pow(x, y)` gives a Float.
- `+` takes two numbers or two Strings: `"Total: " + str(count)`.
- Interpolate with braces only: `"${name}"`; `"$name"` prints `$name`.
- A Float prints in its shortest form: `3.0` prints `3`; `x.toFixed(2)` keeps two decimals.

## Functions and lambdas
- `fun clamp(score: Int, low: Int): Int { return ... }`: every path ends in `return`; no `= expression` body.
- No return type, or `: Void`, returns nothing; the last expression is never returned.
- A default is a literal, `null` or a list or map of literals, after the required parameters.
- A named argument uses a colon, after the positional ones: `move(x, y, dy: 1)`.
- A function type is `fun(Int): Int`.
- A lambda stored, returned or passed to a `fun(...)` parameter types its parameters: `fun(n: Int): Int => n + 5`.
- Lambda forms: `fun(x: Int): Int { return x * x }`, `fun(x: Int): Int => x * x`, `(x: Int) => x / 2`.
- The short `v -> v * v` is only for the library's `map`, `filter`, `fold`, `sort`.
- In `sort`, type the comparator: `players.sort((a: Player, b: Player) -> b.score - a.score)`.
- Pass a named function by its name, `applyAll(values, double)`; there is no `::`.
- A method is not a value: wrap it, `fun() { target.click() }`.
- Generic function: `fun firstOr<T>(items: List<T>, fallback: T): T`; records and enums take them too, classes and methods do not.

## Null and errors
- `T?` may be null; read it with `?.` and `??`.
- After `if (name == null) { return ... }`, `name` is not null below.
- `print` and `+` refuse a `T?`: write `"${x}"` or `x ?? 0`.
- Require a value: `value ?? throw Error("CONFIG", "no port set")`.
- `x is Dog d` tests and binds; `x as? Dog` is null when not a Dog; `x as Dog` fails at run time.
- In a condition `0`, `""`, an empty list and null are all false: test `!= null`, `>= 0`, `.length == 0`.
- `Result<Int, String>` holds `Ok(value)` or `Err(reason)`: read it with `match`, arms `Ok(v) =>` and `Err(e) =>`.
- `half(n)?` gives the Ok value or returns the Err; the function must return a `Result` with the same error type.
- `throw Error("FUNDS", "message")`; `catch (e: Error)` reads `e.code` and `e.message`; there is no `Exception`.
- A custom error `extends Error`; its `init` sets `this.code` and `this.message`.
- Several `catch (e: Type)` blocks: the most specific first.
- `finally { }` runs on every exit; `defer print("unlock")` runs when the function exits; `throw;` rethrows.
- Bad index (FLET2501), missing map key (FLET2502), division by zero (FLET2002) are `Error`s a `catch` takes.

## Collections and strings
- Literals: `[1, 2]`, `{pear: 3, apple: 5}`; a bare key is a String, `{(id): 36}` uses the variable.
- An empty collection takes its type from the declaration: `Map<String, Int> counts = {}`.
- `Set<String> seen = Set()`; `{}` is an empty map; `xs.toSet()` builds a set.
- `length` is a property of String, List, Map, Set: `xs.length == 0` tests empty.
- `a..b` includes `a` and excludes `b`: 1 to 5 is `1..6`.
- Steps: `0..11 step 2`; down: `5..0 step -1` (end still excluded).
- Every index: `for (i in 0..xs.length)`; with the index: `for (i, name in names.enumerate())`.
- `for (key, value in map)`; one name gives the keys.
- `map[k]` fails on a missing key: `map.get(k, 0)`, or `map.get(k)` which is `V?`.
- Count: `counts[w] = counts.get(w, 0) + 1`.
- `containsKey(k)`; `remove(k)` answers a Bool, not the value.
- Keys as a list: `votes.map((key, value) -> key)`.
- Assigning a list or map shares it: copy with `xs[:]` or `xs.clone()`, nested with `deepClone()`.
- Slices `xs[1:4]`, `xs[:2]`, `xs[-3:]`, `xs[::-1]`; `xs[-1]` is the last element.
- `sort()` sorts in place and returns nothing; `sort(cmp)` takes an Int comparator.
- `map`, `filter`, `fold(0, (acc, x) -> acc + x)`, `flatMap`, `sum()`, `find(p)` (null if none).
- `join(", ")` takes a `List<String>` only: `xs.map(s -> str(s)).join(", ")`.
- `removeAt(i)`, `retain(p)` keeps matches in place, `pop()` removes the last.
- `==` on two lists or maps compares identity; records compare by value.
- A collection cannot change while a `for` walks it (FLET2504): use `while` with an index.
- Queue: `Deque<String>()`, `pushBack`, `popFront`; also `PriorityQueue`, `SortedMap`, `SortedSet`.
- `s.substring(start, length)`: the second argument is a length; `s.substring(start)` runs to the end.
- `s[i]` and `s[a:b]` compile and fail when run: use `substring`.
- A String is not iterable: `for (i in 0..word.length) { word.substring(i, 1) }`.
- String methods: `indexOf` (-1 if absent), `contains`, `startsWith`, `endsWith`, `replace` (every occurrence), `trim()`, `toUpper()`, `toLower()`.
- `str(n)` turns a value into text; `print(a, b)` separates with a space and ends the line.

## Classes, structs and interfaces
- A class lists `var name: String` fields and one `init(name: String) { this.name = name }`; build `Player("Ada")`, no `new`.
- Inside a class every field and method is reached through `this.`: `this.count`, `this.isEmpty()`.
- A field default is a literal or `[]` or `{}`: `var tags: List<String> = []`.
- `readonly id: Int` is written only by the class; `private var` hides a field (methods cannot be private).
- `class Dog extends Animal`, and `init` starts with `super(name)`; every class can be extended.
- `override fun` replaces a method; `super.greet(name)` calls the parent's.
- `abstract class` with `abstract fun f(): Int` (no body).
- `init celsius(...)` is a named constructor, called `Temperature.celsius(...)`.
- `static var issued: Int = 0`, reached as `Ticket.issued`, inside the class too.
- `fun toString(): String`, without `override`, decides what `print` shows.
- Value equality of objects: `equals(other: Money): Bool` and `hashCode(): Int` together.
- An object is shared when assigned or passed; a `struct` is copied.
- `record Book { title: String, pages: Int }`, built `Book(title: "Dune", pages: 412)` with every field named.
- Record fields are immutable: `hero with { level: 2 }` is a changed copy; a record field has no default.
- `enum Weekday { Mon, Tue }`, written `Weekday.Mon`; payloads are positional: `Rect(Float, Float)`.
- Enums hold no methods: write a top-level function that matches.
- `match (light) { .Red => .Green, .Green => .Red }` lists every enum case; a match on types or Strings needs `_ =>`.
- An arm has no guard: `.Temp(t) => if (t > 30) "hot" else "cold"`.
- An arm with statements is a block that `return`s; the `match` is then a statement.
- `interface Shape { fun area(): Float }` holds methods only, no bodies; `class Square : Shape`.
- `class Toad extends Animal : Named`; `interface Pet : Named`; `class Frog : Named, Swimmer`.
- A list of mixed classes gets the interface type: `List<Priced> cart = [Book(), Lamp()]`.

## Async, pools and actors
- A function that awaits is async; declare the value's type (`fun f(): Int`, `async fun f(): String`), never `Future<...>`.
- Every caller awaits: `var name = await loadName(id)`; without `await` it holds a Future.
- Top-level code cannot `await`: `fun main() { ... }` then `main().detach()`.
- `task().detach()` runs without waiting; a failure nothing observes fails the run (FLET2032).
- `await Future.all([a(), b()])` waits for all, in order; `await Future.any([...])` takes the first.
- `await sleep(5ms)`; `now() - started` is a Duration.
- Put the `await` inside the `try` to catch an async error.
- `f().then(fun(result) { match (result) { Ok(v) => { ... } Err(e) => { ... } } })`.
- `await pool for (x in xs) { x * x }` runs iterations on workers and gives a `List<Any>`.
- `pool together { var a = f(); var b = g() }` runs both; `a` and `b` exist after the block.
- `include std.parallel as parallel`; `await parallel.map(xs, f)` with `f` a module function; top-level code: `parallel.mapBlocking(xs, f)`.
- A result that crosses workers is immutable: numbers, Strings, records, enums, `PersistentList`.
- `var w = Worker.spawn(integerRoot, a)` then `await w.join()`.
- Actor: `spawn(name: "printer", initial: 0, handle: printer)`; `printer(state, message)` returns the next state.
- `await send(actor, Log.Line(text))`; `await stop(actor)` once everything sent is handled.
- Ask an actor: `await call<Counter, Int>(actor, fun(reply: Reply<Int>): Counter { return Counter.Get(reply) })`; the handler calls `answer(reply, total)`.
- `Supervisor("tallies", Strategy.OneForOne)` passed as `supervisor:` restarts a failed actor.
- `Channel(capacity: 2)`: `await channel.send(v)`, `for await (v in channel)`; the producer calls `close()`.
- `using Permit permit = await gate.acquire() { ... }` holds a `Semaphore` permit for the block.
- Stream operators are functions: `map(prices, f)`, not `prices.map(f)`.

## Modules and projects
- `include std.math as math` then `math.sqrt(x)`, `math.PI`.
- `import std.math.{floor, ceil}` brings those names alone.
- `include std.math` makes every export global.
- `exclude std` then `import std.{print, str}` keeps only those.
- `include std.platform as platform`: `platform.isMobile()` is the form, `platform.name()` the system.

## What does not exist, and what to write instead
- `val` → `var`, or a `readonly` field.
- `new P()` → `P()`; `class P(val x: Int)` → fields and `init`.
- `when` → `match`; `?:` → `??`; `!!` → `?? throw Error(...)`.
- `unwrap()`, `isOk` → `match` on `Ok` and `Err`.
- `split` → a loop of `indexOf` and `substring`.
- `lastIndexOf` → `indexOf` again on the rest.
- `"ab" * 3`, `repeat`, `padStart` → `List<String> parts = []`, `parts.resize(n, text)`, `parts.join()`.
- `Int("42")` → read the digits: `"0123456789".indexOf(text.substring(i, 1))`.
- `"a" < "b"`, `compareTo` → sort the pair.
- StringBuilder → a `List<String>` and one `join`.
- `sorted()` → `var ranked = scores[:]` then `ranked.sort()`.
- `reverse()` → `xs[::-1]`.
- `insert` → `xs[:2]`, add the value, then add `xs[2:]`.
- `remove(value)` → `var at = xs.indexOf(v)`, then `removeAt(at)` if `at >= 0`.
- `a + b` on lists → copy `a` and add each of `b`.
- `keys`, `values`, `mapValues` → `map.map((k, v) -> ...)` or a loop.
- Tuples, `return a, b` → a small record.
- Varargs → a `List` parameter.
- `Enum.values()` → keep the cases in a list.
- `break@outer` → put the loops in a function and `return`.
- Default methods in an interface → an `abstract class` that implements it.
