Froglet reads like Kotlin. Only the differences:
- `0..n` excludes n; `3..0 step -1`. No `val`, `until`, `x++`.
- `"${x}"`; `"$x"` prints as is.
- `print`; it refuses `T?`: `x ?? 0`.
- `[1]`, `{"a": 1}`; no `listOf`, `mapOf`.
- `+` takes 2 numbers or 2 Strings: `str(n)`.
- `.length`; `s.substring(start, length)`; no `s[i]`, `split`, `toInt`: `Int(f)`.
- A Float prints without `.0`: `2.0` shows `2`.
- `xs = []` fails on a typed list: `List<Int>()`.
- `map[k]` fails if missing: `map.get(k)` is `V?`.
- `match (x) { 1 => "a", _ => "b" }`, no `when`.
- `(x: Int) -> x + 1`; untyped lambdas fail as `fun(Int): Int`.
- `??`, `Void`, `init(...)`, `extends`, `catch (e: Error)`; no `?:`, `!!`, `fun f() = e`, primary constructor.
- `if` statements need braces; `if (a) 1 else 2` as a value.
- `record P { x: Int }`: `P(x: 1) with { x: 2 }`.

```froglet
record P { x: Int }
fun ap(f: fun(Int): Int): Int { return f(2) }
print(str(ap((x: Int) -> x + 1)) + "${P(x: 1) with { x: 2 }}")
```
