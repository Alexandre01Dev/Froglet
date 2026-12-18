# Froglet: examples to copy

Each block is a verified program. Copy its forms exactly.

## Values, strings and collections
- A range excludes its end; a String is read one `substring(i, 1)` at a time. <!-- ex: loop-string-chars -->
- An empty map takes its type from the declaration; `get(key, 0)` reads a missing key. <!-- ex: map-counter -->
- A record is built with named fields; a `sort` comparator types its parameters. <!-- ex: list-sort-by-field -->

```froglet
var word = "frog"
for (i in 0..word.length) {
    print(word.substring(i, 1))
}

var words = ["a", "b", "a", "c", "a"]
Map<String, Int> counts = {}
for (w in words) {
    counts[w] = counts.get(w, 0) + 1
}
print(counts)

record Player { name: String, score: Int }
List<Player> players = [Player(name: "Kat", score: 7), Player(name: "Mo", score: 9), Player(name: "Ada", score: 7)]
players.sort((a: Player, b: Player) -> b.score - a.score)
print(players.map(p -> p.name))
```

## Functions, null and errors
- A function type is `fun(Int): Int`; the lambda given to it types its parameter. <!-- ex: fn-function-type -->
- `String?` may be null: `?.` and `??` read it. <!-- ex: null-declare -->
- `Result` with `Ok` and `Err`; `?` returns the `Err` at once. <!-- ex: error-question-mark -->

```froglet
fun twice(f: fun(Int): Int, x: Int): Int {
    return f(f(x))
}
fun plusTen(x: Int): Int {
    return twice(fun(n: Int): Int => n + 5, x)
}
print(plusTen(1), twice(fun(n: Int): Int { return n * 3 }, 2))

fun find(id: Int): String? {
    if (id == 1) {
        return "Ada"
    }
    return null
}
String? found = find(2)
print(found?.length ?? 0)

fun half(n: Int): Result<Int, String> {
    if (n % 2 != 0) {
        return Err("${n} is odd")
    }
    return Ok(n / 2)
}
fun quarter(n: Int): Result<Int, String> {
    var h = half(n)?
    return Ok(half(h)?)
}
print(quarter(12), quarter(6), quarter(7))
```

## Classes, records and enums
- Fields are reached through `this.`; a subclass's `init` starts with `super(...)`. <!-- ex: class-inheritance -->
- A record is changed by copy: `with { field: value }`. <!-- ex: record-with -->
- A `match` over an enum lists every case. <!-- ex: enum-match -->

```froglet
class Animal {
    readonly name: String
    init(name: String) {
        this.name = name
    }
}
class Dog extends Animal {
    readonly breed: String
    init(name: String, breed: String) {
        super(name)
        this.breed = breed
    }
}
var rex = Dog("Rex", "collie")
print(rex.name, rex.breed, rex is Animal)

record Hero {
    name: String,
    level: Int
}
fun levelUp(hero: Hero): Hero {
    return hero with { level: hero.level + 1 }
}

enum Light { Red, Yellow, Green }
fun next(light: Light): Light {
    return match (light) {
        .Red => .Green,
        .Green => .Yellow,
        .Yellow => .Red
    }
}
```

## Async, pools and actors
- Top-level code cannot `await`: start an async function with `.detach()`. <!-- ex: async-entry-point -->
- `pool for` runs each iteration on a worker; awaited, it gives a `List<Any>`. <!-- ex: async-pool-for -->
- An actor: `spawn`, `await send`, `await stop`; its handler returns the next state. <!-- ex: std-actors-spawn-send -->

```froglet
fun fetchScore(): Int {
    await sleep(5ms)
    return 42
}
fun main() {
    var score = await fetchScore()
    print("score", score)
}
main().detach()

fun squares(xs: List<Int>): List<Any> {
    return await pool for (x in xs) { x * x }
}
```

```froglet
import std.actors.{ spawn, send, stop }
enum Log { Line(String) }
fun printer(count: Int, message: Log): Int {
    await sleep(5ms)
    match (message) {
        Log.Line(text) => { print("${count + 1}: ${text}") }
    }
    return count + 1
}
fun logAll(lines: List<String>) {
    var actor = spawn(name: "printer", initial: 0, handle: printer)
    for (line in lines) {
        await send(actor, Log.Line(line))
    }
    await stop(actor)
    print("all handled")
}
```
