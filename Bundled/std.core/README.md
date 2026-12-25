# std.core

The prelude: the module `std`, which every Froglet file sees without asking for it. It holds what nearly every
program uses: `print` and `str`, number conversions, `min`, `max` and `clamp`, ranges, assertions, the ten
collections, the methods of Strings, Futures and the host clock, UTF-8, and the `Worker` types.

## Use it

There is nothing to write: the module `std` is included in every file. A file outside any project sees exactly `std`;
in a project, the `include` line of `project.pad` is the complete list of what every file sees, so it names `std`:

```froglet
project game {
    include std
}
```

A file can opt out with `exclude std;` and then import only the names it wants. `include std as standard;` also
reaches the functions qualified, as `standard.min(...)`. A function, class, record or local of the program's own that
has the same name as a `std` function takes precedence over it.

```froglet
List<Int> scores = [12, 7, 30];
scores.sort();
print("best", max(scores), "of", len(scores));           // best 30 of 3

Map<String, Int> stock = {};
stock.set("apples", 3);
print(stock.get("pears", 0));                             // 0

Deque<String> queue = Deque();
queue.pushBack("first");
queue.pushBack("second");
print(queue.popFront());                                  // first

String name = "  Froglet ";
print(name.trim().toUpper(), Int(2.7), clamp(15, 0, 10)); // FROGLET 2 10

fun later() {
    var started = now();
    await sleep(250ms);
    print("waited", now() - started);
}
later().detach();
```

## Functions

| Function | Does |
|---|---|
| `print(values...)` | writes the values to the host's output, separated by spaces |
| `str(value)`, `String(value)` | the display text of a value, as `print` and interpolation write it |
| `typeOf(value)` | the name of the value's runtime type: `Int`, `String`, `List`, a class name; `Null` for null |
| `len(value)` | the length of a String or the element count of a collection; `len(x)` is `x.length` |
| `Int(value)` | a number as an Int, truncated toward zero; NaN, infinities and out-of-range values fail (FLET2009) |
| `Float(value)` | a number as the nearest Float; never fails on a number |
| `min(a, b)`, `max(a, b)` | the smaller or larger of two numbers; NaN propagates |
| `min(values)`, `max(values)` | the smallest or largest number in a List, Set or Deque; an empty one fails (FLET2507) |
| `clamp(value, minimum, maximum)` | `min(max(value, minimum), maximum)`; bounds out of order or NaN fail |
| `range(start, end, step = 1)` | a new List of the Ints `for (i in start..end step step)` visits |
| `panic(message)` | stops with runtime error FLET2010; its type is `Never` |
| `assert(condition, message)` | fails with FLET2011 when the condition is false; the message is evaluated only then |
| `now()` | the host clock's monotonic time, as a Duration |
| `sleep(duration)` | a `Future<Void>` that completes once the duration has passed on the host clock |
| `toUtf8(text)`, `fromUtf8(bytes)` | a String as a new `List<UInt8>` of UTF-8 bytes, and back (ill-formed bytes become U+FFFD) |
| `cpuCount()` | how many logical cores the machine has: how many workers keep every core busy |

Neither `Int` nor `Float` parses text: `Int("42")` does not compile.

## Collections

| Type | For |
|---|---|
| `List<T>` | an ordered sequence you index, append to and iterate; also the stack (`add`, `pop()`, `last`) |
| `Deque<T>` | a ring buffer, O(1) at both ends; the queue (`pushBack`, then `popFront`) |
| `Map<K, V>` | lookups by key, in insertion order (`get(key, fallback)`, `set`, `containsKey`, `remove`) |
| `Set<T>` | membership and deduplication, in insertion order (`add` returns whether the value was absent) |
| `PriorityQueue<T>` | always the lowest priority next (`push(item, priority)`, `pop()`, `peek()`); ties in push order |
| `SortedMap<K, V>`, `SortedSet<T>` | keys in order, with `first`, `last`, `floor`, `ceiling` and `range(from, to)` |
| `SlotMap<T>` | things that come and go while others hold handles: `insert` returns a handle, a stale one is detected |
| `PersistentList<T>`, `PersistentMap<K, V>` | values that never change: each update returns a new collection, sharing the rest |

`[1, 2]` builds a List and `{a: 1}` a Map; every other collection is built with `Name()` (`Set<Int> seen = Set()`).
Mutable collections compare by identity, persistent ones by content. Changing a collection while iterating over it is
FLET2504; taking from an empty end (`pop`, `popFront`, `peek`, `first`) is FLET2507. The costs of every operation,
the memory per element and what a real-time callback may call are in the collections guide (Docs/collections.md in
the Froglet repository).

## Text and numbers

A `String` has `length` (UTF-16 code units), `utf8Length`, `isEmpty`, `contains`, `startsWith`, `endsWith`,
`indexOf`, `substring(start, length)`, `replace`, `trim`, `toLower` and `toUpper`. An `Int` or a `Float` has
`toFixed(digits)`, which writes it with that many digits after the point, a half rounded away from zero.

## Errors

`Error(code, message)` builds an error; a caught one has `code`, `message` and `filePath`. `panic` and `assert` are
errors of this kind, so `defer` and `finally` run on the way out and a `catch` can intercept them.

## Futures and time

A `Future<T>` completes once, with a `Result<T, Error>`. `Future.resolved(value)`, `Future.failed(error)` and
`Future.from(executor)` build one; `then(callback)` registers a callback, `detach()` lets it run without being
awaited, and `cancel()` stops it: a `sleep` never completes, and an async function gets the error `Cancelled` at the
`await` it is at, so that its cleanup runs. `Future.all(futures)` completes with every value in the order of the list, or
the first failure. `Future.any(futures)` gives the first success and lets the rest run. `Future.race(futures)` gives
the same answer and cancels the others unless something else waits for them. `Future.withTimeout(future, limit)` gives
the Future's value, or the error `TimedOut`. These are functions of the library std.future, which the compiler includes
where a file writes one of them. A callback, and the code after an `await`, always runs on the scheduler, never inline.
The full rules are in the spec, §10.1 and §10.3.

## Workers

`Worker` and `WorkerChannel` are built in, as `Future` is. `Worker.spawn(entry, arguments..., affinity: ...)` runs a
function on a thread with a Froglet runtime of its own; `join()` is a Future of its result, `joinBlocking()` waits
for it, and `isRunning()`, `placement()` and `tier()` describe it. A `WorkerChannel<T>(capacity: n)` carries values
between workers (`send`, `receive`, `trySend`, `close`, and the blocking `sendBlocking` and `receiveBlocking`).
`Affinity` and `bands` come from the std.workers package; the rules of what may cross between workers are the spec's,
§10.6.

## Capability

None.

## Where it runs

`tiers vm, il, c, web`: the bytecode VM, typed IL, native C and the web build. The functions above give the same
results and error codes on the VM and typed IL. Some parts are narrower:

- Async code runs on the VM: typed IL refuses the Future instructions (FLETIL1407), so a module that awaits stays on
  the VM, and native C refuses them (FLETC1502, FLETC1503). `sleep` needs the VM's scheduler (FLET2028 from typed IL).
- `now()` reads the platform's monotonic clock natively and `performance.now()` on the web.
- Native C runs `Worker` and `WorkerChannel` in a whole program (std.workers says what crosses); a single function
  or a library that uses them is refused (FLETC1530). It refuses some collection element types it has no layout
  for (FLETC1513).
