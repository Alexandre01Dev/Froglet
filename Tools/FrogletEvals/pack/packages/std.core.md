# std.core

Source: Bundled/std.core/project.pad. The prelude: print, str, conversions, collections, text, futures, the clock and workers. Modules: `std`. Tiers: vm, il, c, web.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.core/interfaces/std.fleti:

- `fun Float(value: Number): Float`: Library version: 0.1.0 Froglet API: V1 Converts a number to Float. @param value Number to convert.
- `fun Int(value: Number): Int`: Converts a number to Int, truncating toward zero; NaN, infinities and out-of-range values fail. @param value Number to convert. Examples: `module-exclude-std`.
- `fun String(value: Any): String`: Converts a value to its Froglet display String, exactly as str does. @param value Value to convert.
- `fun assert(condition: Bool, message?: String): Void`: Fails with runtime error FLET2011 when condition is false; the message is evaluated only then. @param condition What must hold. @param message Error message, Assertion failed by default.
- `fun clamp(value: Number, minimum: Number, maximum: Number): Number`: Returns min(max(value, minimum), maximum); bounds out of order or NaN fail. @param value Number to clamp. @param minimum Lower bound, included. @param maximum Upper bound, included.
- `fun cpuCount(): Int`: Returns how many logical cores this machine has: how many workers keep every core busy. FROGLET_THREADS in the environment, a number of 1 or more, replaces it.
- `fun fromUtf8(bytes: List<UInt8>): String`: Decodes UTF-8 bytes into a String; ill-formed bytes become U+FFFD, one per maximal subpart. @param bytes The UTF-8 bytes.
- `fun len(value: Any): Int`: Returns the length of a String or the number of elements in a collection; len(x) is x.length. @param value A String, List, Map, Set, Deque or PriorityQueue.
- `fun max(a: Any, b?: Number): Number`: Returns the larger of two numbers, or the largest number in a List, Set or Deque. @param a A number, or a collection of numbers when b is omitted. @param b The other number.
- `fun min(a: Any, b?: Number): Number`: Returns the smaller of two numbers, or the smallest number in a List, Set or Deque. @param a A number, or a collection of numbers when b is omitted. @param b The other number.
- `fun now(): Duration`: Returns the host clock's monotonic time: real time, or the virtual time of a test clock.
- `fun panic(message: String): Never`: Stops the program with runtime error FLET2010 carrying message. @param message What went wrong.
- `fun print(values?: Any...): Void`: Writes values to the host output separated by spaces. @param values Values to display. Examples: `module-exclude-std`.
- `fun range(start: Int, end: Int, step?: Int): List<Int>`: Returns a new List of the Ints that for (i in start..end step step) visits. @param start First value, included. @param end Bound, excluded. @param step Increment, 1 by default; negative counts down.
- `fun sleep(duration: Duration): Future<Void>`: Returns a Future that completes once duration has passed on the host clock; cancel() stops it. @param duration How long to wait; zero or less waits for the next timer.
- `fun str(value: Any): String`: Converts a value to its Froglet display String. @param value Value to convert. Examples: `module-exclude-std`.
- `fun toUtf8(text: String): List<UInt8>`: Encodes a String as a new List<UInt8> of UTF-8 bytes; a lone surrogate is U+FFFD, EF BF BD. @param text The String to encode.
- `fun typeOf(value: Any?): String`: Returns the name of the value's runtime type, such as Int, Float, String, List or a class name. @param value Value to inspect; null is Null.
- `type Deque`: 8 members, see types/Deque.md.
- `type Error`: 3 members, see types/Error.md.
- `type Float`: 1 members, see types/Float.md.
- `type Future`: 3 members, see types/Future.md.
- `type Int`: 1 members, see types/Int.md.
- `type List`: 12 members, see types/List.md.
- `type Map`: 6 members, see types/Map.md.
- `type PersistentList`: 6 members, see types/PersistentList.md.
- `type PersistentMap`: 5 members, see types/PersistentMap.md.
- `type PriorityQueue`: 5 members, see types/PriorityQueue.md.
- `type Set`: 5 members, see types/Set.md.
- `type SlotMap`: 8 members, see types/SlotMap.md.
- `type SortedMap`: 11 members, see types/SortedMap.md.
- `type SortedSet`: 10 members, see types/SortedSet.md.
- `type String`: 12 members, see types/String.md.
- `type Worker`: 6 members, see types/Worker.md.
- `type WorkerChannel`: 10 members, see types/WorkerChannel.md.

The prelude: every file sees it without an include (Bundled/std.core/project.pad).

Include, as the examples write it: `import std.{print, str}`.

## Example

Example `module-exclude-std` (Tools/FrogletEvals/suites/froglet-usage/tasks/module-exclude-std): Use only the standard-library names you list. Its output is checked by `verify`.

```froglet
exclude std
import std.{print, str}

fun shout(n: Int) {
    print("value " + str(n) + "!")
}
```

driver.flet, appended after the solution by the grader:

```froglet
shout(7)
```

Output of the driver:

```text
value 7!
```
