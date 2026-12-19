# Froglet: the rules

Froglet is statically checked. Write only the forms below; a form not listed may not exist.

## Values and types
- `var x = 1` infers the type; `Int n = 3`, `String? s = null`, `List<String> names = []` state it. <!-- ex: list-is-empty -->
- Types: `Int` (64-bit; overflow is error FLET2003), `Float`, `Bool`, `String`, `Void`. <!-- ex: num-overflow -->
- There is no Char: one character is a one-letter String, `s.substring(i, 1)`. <!-- ex: text-char-at -->
- `/` between two Ints truncates toward zero: `Float(total) / scores.length` for a Float. <!-- ex: num-average -->
- `Int(x)` truncates a Float toward zero; round with `Int(math.round(x))`. <!-- ex: std-math-round -->
- `%` keeps the sign of the left side: `-7 % 3` is `-1`. <!-- ex: num-modulo-negative -->
- Division by zero fails (FLET2002), for Floats too: check the divisor. <!-- ex: num-division-by-zero -->
- No power operator: `math.pow(x, y)` gives a Float. <!-- ex: std-math-pow -->
- `+` takes two numbers or two Strings: `"Total: " + str(count)`. <!-- ex: text-concatenate -->
- Interpolate with braces only: `"${name}"`; `"$name"` prints `$name`. <!-- ex: text-interpolate -->
- A Float prints in its shortest form: `3.0` prints `3`; `x.toFixed(2)` keeps two decimals. <!-- ex: print-float -->

## Functions and lambdas
- `fun clamp(score: Int, low: Int): Int { return ... }`: every path ends in `return`; no `= expression` body. <!-- ex: fn-declare -->
- No return type, or `: Void`, returns nothing; the last expression is never returned. <!-- ex: fn-void -->
- A default is a literal, `null` or a list or map of literals, after the required parameters. <!-- ex: fn-default-params -->
- A named argument uses a colon, after the positional ones: `move(x, y, dy: 1)`. <!-- ex: fn-named-args -->
- A function type is `fun(Int): Int`. <!-- ex: fn-function-type -->
- A lambda stored, returned or passed to a `fun(...)` parameter types its parameters: `fun(n: Int): Int => n + 5`. <!-- ex: fn-function-type -->
- Lambda forms: `fun(x: Int): Int { return x * x }`, `fun(x: Int): Int => x * x`, `(x: Int) => x / 2`. <!-- ex: fn-lambda -->
- The short `v -> v * v` is only for the library's `map`, `filter`, `fold`, `sort`. <!-- ex: fn-lambda -->
- In `sort`, type the comparator: `players.sort((a: Player, b: Player) -> b.score - a.score)`. <!-- ex: list-sort-by-field -->
- Pass a named function by its name, `applyAll(values, double)`; there is no `::`. <!-- ex: fn-pass-named-function -->
- A method is not a value: wrap it, `fun() { target.click() }`. <!-- ex: fn-method-callback -->
- Generic function: `fun firstOr<T>(items: List<T>, fallback: T): T`; records and enums take them too, classes and methods do not. <!-- ex: generic-function -->

## Null and errors
- `T?` may be null; read it with `?.` and `??`. <!-- ex: null-default -->
- After `if (name == null) { return ... }`, `name` is not null below. <!-- ex: null-check -->
- `print` and `+` refuse a `T?`: write `"${x}"` or `x ?? 0`. <!-- ex: null-print -->
- Require a value: `value ?? throw Error("CONFIG", "no port set")`. <!-- ex: null-require -->
- `x is Dog d` tests and binds; `x as? Dog` is null when not a Dog; `x as Dog` fails at run time. <!-- ex: class-type-test -->
- In a condition `0`, `""`, an empty list and null are all false: test `!= null`, `>= 0`, `.length == 0`. <!-- ex: null-vs-empty -->
- `Result<Int, String>` holds `Ok(value)` or `Err(reason)`: read it with `match`, arms `Ok(v) =>` and `Err(e) =>`. <!-- ex: error-match-result -->
- `half(n)?` gives the Ok value or returns the Err; the function must return a `Result` with the same error type. <!-- ex: error-question-mark -->
- `throw Error("FUNDS", "message")`; `catch (e: Error)` reads `e.code` and `e.message`; there is no `Exception`. <!-- ex: error-throw-catch -->
- A custom error `extends Error`; its `init` sets `this.code` and `this.message`. <!-- ex: error-custom-class -->
- Several `catch (e: Type)` blocks: the most specific first. <!-- ex: error-typed-catch -->
- `finally { }` runs on every exit; `defer print("unlock")` runs when the function exits; `throw;` rethrows. <!-- ex: error-defer -->
- Bad index (FLET2501), missing map key (FLET2502), division by zero (FLET2002) are `Error`s a `catch` takes. <!-- ex: error-runtime-errors -->

## Collections and strings
- Literals: `[1, 2]`, `{pear: 3, apple: 5}`; a bare key is a String, `{(id): 36}` uses the variable. <!-- ex: map-create-literal -->
- An empty collection takes its type from the declaration: `Map<String, Int> counts = {}`. <!-- ex: map-counter -->
- `Set<String> seen = Set()`; `{}` is an empty map; `xs.toSet()` builds a set. <!-- ex: set-create-add -->
- `length` is a property of String, List, Map, Set: `xs.length == 0` tests empty. <!-- ex: list-is-empty -->
- `a..b` includes `a` and excludes `b`: 1 to 5 is `1..6`. <!-- ex: loop-range-exclusive -->
- Before a block the parentheses of a condition may be left out: `if x > 0 {`, `while i > 0 {`, `for x in xs {`. <!-- ex: loop-bare-condition -->
- Steps: `0..11 step 2`; down: `5..0 step -1` (end still excluded). <!-- ex: loop-backwards -->
- Every index: `for (i in 0..xs.length)`; with the index: `for (i, name in names.enumerate())`. <!-- ex: loop-with-index -->
- `for (key, value in map)`; one name gives the keys. <!-- ex: map-iterate -->
- `map[k]` fails on a missing key: `map.get(k, 0)`, or `map.get(k)` which is `V?`. <!-- ex: map-get-missing -->
- Count: `counts[w] = counts.get(w, 0) + 1`. <!-- ex: map-counter -->
- `containsKey(k)`; `remove(k)` answers a Bool, not the value. <!-- ex: map-remove -->
- Keys as a list: `votes.map((key, value) -> key)`. <!-- ex: map-keys-values-list -->
- Assigning a list or map shares it: copy with `xs[:]` or `xs.clone()`, nested with `deepClone()`. <!-- ex: list-copy -->
- Slices `xs[1:4]`, `xs[:2]`, `xs[-3:]`, `xs[::-1]`; `xs[-1]` is the last element. <!-- ex: list-slice -->
- `sort()` sorts in place and returns nothing; `sort(cmp)` takes an Int comparator. <!-- ex: list-sort-in-place -->
- `map`, `filter`, `fold(0, (acc, x) -> acc + x)`, `flatMap`, `sum()`, `find(p)` (null if none). <!-- ex: list-fold -->
- `join(", ")` takes a `List<String>` only: `xs.map(s -> str(s)).join(", ")`. <!-- ex: text-join-numbers -->
- `removeAt(i)`, `retain(p)` keeps matches in place, `pop()` removes the last. <!-- ex: list-remove-matching -->
- `==` on two lists or maps compares identity; records compare by value. <!-- ex: list-equal-contents -->
- A collection cannot change while a `for` walks it (FLET2504): use `while` with an index. <!-- ex: loop-growing-list -->
- Queue: `Deque<String>()`, `pushBack`, `popFront`; also `PriorityQueue`, `SortedMap`, `SortedSet`. <!-- ex: set-deque-queue -->
- `s.substring(start, length)`: the second argument is a length; `s.substring(start)` runs to the end. <!-- ex: text-substring -->
- A String has no index or slice, `s[i]` and `s[a:b]`: use `substring`. <!-- ex: text-substring-from -->
- `"ab" * 3` or `"ab".repeat(3)`; `"7".padStart(3, "0")` is `"007"`, `padEnd` pads after. <!-- ex: text-repeat-method -->
- A String is not iterable: `for (i in 0..word.length) { word.substring(i, 1) }`. <!-- ex: loop-string-chars -->
- String methods: `indexOf` (-1 if absent), `contains`, `startsWith`, `endsWith`, `replace` (every occurrence), `trim()`, `toUpper()`, `toLower()`. <!-- ex: text-replace-all -->
- `str(n)` turns a value into text; `print(a, b)` separates with a space and ends the line. <!-- ex: print-several-values -->

## Classes, structs and interfaces
- A class lists `var name: String` fields and one `init(name: String) { this.name = name }`; build `Player("Ada")`, no `new`. <!-- ex: class-constructor -->
- Inside a class every field and method is reached through `this.`: `this.count`, `this.isEmpty()`. <!-- ex: class-this-required -->
- A field default is a literal or `[]` or `{}`: `var tags: List<String> = []`. <!-- ex: class-field-defaults -->
- `readonly id: Int` is written only by the class; `private var` hides a field (methods cannot be private). <!-- ex: class-readonly-field -->
- `class Dog extends Animal`, and `init` starts with `super(name)`; every class can be extended. <!-- ex: class-inheritance -->
- `override fun` replaces a method; `super.greet(name)` calls the parent's. <!-- ex: class-super-method -->
- `abstract class` with `abstract fun f(): Int` (no body). <!-- ex: class-abstract -->
- `init celsius(...)` is a named constructor, called `Temperature.celsius(...)`. <!-- ex: class-named-constructor -->
- `static var issued: Int = 0`, reached as `Ticket.issued`, inside the class too. <!-- ex: class-static-members -->
- `fun toString(): String`, without `override`, decides what `print` shows. <!-- ex: class-tostring -->
- Value equality of objects: `equals(other: Money): Bool` and `hashCode(): Int` together. <!-- ex: class-equals-hashcode -->
- An object is shared when assigned or passed; a `struct` is copied. <!-- ex: class-pass-to-function -->
- `record Book { title: String, pages: Int }`, built `Book(title: "Dune", pages: 412)` with every field named. <!-- ex: record-declare -->
- Record fields are immutable: `hero with { level: 2 }` is a changed copy; a record field has no default. <!-- ex: record-with -->
- `enum Weekday { Mon, Tue }`, written `Weekday.Mon`; payloads are positional: `Rect(Float, Float)`. <!-- ex: enum-payload -->
- Enums hold no methods: write a top-level function that matches. <!-- ex: enum-no-methods -->
- `match (light) { .Red => .Green, .Green => .Red }` lists every enum case; a match on types or Strings needs `_ =>`. <!-- ex: enum-match -->
- An arm has no guard: `.Temp(t) => if (t > 30) "hot" else "cold"`. <!-- ex: enum-guard -->
- An arm with statements is a block that `return`s; the `match` is then a statement. <!-- ex: enum-match-block -->
- `interface Shape { fun area(): Float }` holds methods only, no bodies; `class Square : Shape`. <!-- ex: iface-implement -->
- `class Toad extends Animal : Named`; `interface Pet : Named`; `class Frog : Named, Swimmer`. <!-- ex: iface-with-base-class -->
- A list of mixed classes gets the interface type: `List<Priced> cart = [Book(), Lamp()]`. <!-- ex: iface-list -->

## Async, pools and actors
- A function that awaits is async; declare the value's type (`fun f(): Int`, `async fun f(): String`), never `Future<...>`; every caller awaits, `var name = await loadName(id)`, else it holds a Future. <!-- ex: async-declare -->
- Top-level code cannot `await`: `fun main() { ... }` then `main().detach()`. <!-- ex: async-entry-point -->
- `task().detach()` runs without waiting; a failure nothing observes fails the run (FLET2032). <!-- ex: async-unobserved-error -->
- `await Future.all([a(), b()])` waits for all, in order; `await Future.any([...])` takes the first. <!-- ex: async-future-all -->
- `await sleep(5ms)`; `now() - started` is a Duration. <!-- ex: async-sleep -->
- Put the `await` inside the `try` to catch an async error. <!-- ex: async-try-catch -->
- `f().then(fun(result) { match (result) { Ok(v) => { ... } Err(e) => { ... } } })`. <!-- ex: async-then -->
- `await pool for (x in xs) { x * x }` runs iterations on workers and gives a `List<Any>`. <!-- ex: async-pool-for -->
- `pool together { var a = f(); var b = g() }` runs both; `a` and `b` exist after the block. <!-- ex: async-pool-together -->
- `include std.parallel as parallel`; `await parallel.map(xs, f)` with `f` a module function; top-level code: `parallel.mapBlocking(xs, f)`. <!-- ex: std-parallel-map -->
- A result that crosses workers is immutable: numbers, Strings, records, enums, `PersistentList`. <!-- ex: std-parallel-immutable-results -->
- `var w = Worker.spawn(integerRoot, a)` then `await w.join()`. <!-- ex: std-workers-spawn-join -->
- Actor: `spawn(name: "printer", initial: 0, handle: printer)`; `printer(state, message)` returns the next state. <!-- ex: std-actors-spawn-send -->
- `await send(actor, Log.Line(text))`; `await stop(actor)` once everything sent is handled. <!-- ex: std-actors-spawn-send -->
- Ask an actor: `await call<Counter, Int>(actor, fun(reply: Reply<Int>): Counter { return Counter.Get(reply) })`; the handler calls `answer(reply, total)`. <!-- ex: std-actors-call -->
- `Supervisor("tallies", Strategy.OneForOne)` passed as `supervisor:` restarts a failed actor. <!-- ex: std-actors-supervisor -->
- `Channel(capacity: 2)`: `await channel.send(v)`, `for await (v in channel)`; the producer calls `close()`. <!-- ex: std-sync-channel-for-await -->
- `using Permit permit = await gate.acquire() { ... }` holds a `Semaphore` permit for the block. <!-- ex: std-sync-semaphore -->
- Stream operators are functions: `map(prices, f)`, not `prices.map(f)`. <!-- ex: std-streams-map -->

## Modules and projects
- `include std.math as math` then `math.sqrt(x)`, `math.PI`. <!-- ex: module-include-alias -->
- `import std.math.{floor, ceil}` brings those names alone. <!-- ex: module-import-names -->
- `include std.math` makes every export global. <!-- ex: module-include-all -->
- `exclude std` then `import std.{print, str}` keeps only those. <!-- ex: module-exclude-std -->
- `include std.platform as platform`: `platform.isMobile()` is the form, `platform.name()` the system. <!-- ex: std-platform-form -->

## What does not exist, and what to write instead
- `val` → `var`, or a `readonly` field. <!-- ex: class-readonly-field -->
- `new P()` → `P()`; `class P(val x: Int)` → fields and `init`. <!-- ex: class-constructor -->
- `when` → `match`; `?:` → `??`; `!!` → `?? throw Error(...)`. <!-- ex: null-require -->
- `unwrap()`, `isOk` → `match` on `Ok` and `Err`. <!-- ex: error-match-result -->
- `split` → a loop of `indexOf` and `substring`. <!-- ex: text-split -->
- `lastIndexOf` → `indexOf` again on the rest. <!-- ex: text-last-index-of -->
- `Int("42")` → read the digits: `"0123456789".indexOf(text.substring(i, 1))`. <!-- ex: text-parse-int -->
- `"a" < "b"`, `compareTo` → sort the pair. <!-- ex: text-compare-order -->
- StringBuilder → a `List<String>` and one `join`. <!-- ex: text-build-in-loop -->
- `sorted()` → `var ranked = scores[:]` then `ranked.sort()`. <!-- ex: list-sort-copy -->
- `reverse()` → `xs[::-1]`. <!-- ex: list-reverse -->
- `insert` → `xs[:2]`, add the value, then add `xs[2:]`. <!-- ex: list-insert-at -->
- `remove(value)` → `var at = xs.indexOf(v)`, then `removeAt(at)` if `at >= 0`. <!-- ex: list-remove-value -->
- `a + b` on lists → copy `a` and add each of `b`. <!-- ex: list-concat -->
- `keys`, `values`, `mapValues` → `map.map((k, v) -> ...)` or a loop. <!-- ex: map-transform-values -->
- Tuples, `return a, b` → a small record. <!-- ex: record-return-several -->
- Varargs → a `List` parameter. <!-- ex: fn-varargs -->
- `Enum.values()` → keep the cases in a list. <!-- ex: enum-all-values -->
- `break@outer` → put the loops in a function and `return`. <!-- ex: loop-nested-exit -->
- Default methods in an interface → an `abstract class` that implements it. <!-- ex: iface-default-method -->
