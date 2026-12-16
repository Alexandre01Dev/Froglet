# Declare an async function and get its value

A function is async when it awaits or is declared `async fun`; it is declared with the type of its value (`async fun f(): String`), and every caller gets a `Future<String>` that it must `await`. Writing `: Future<String>` as the declared type is refused (FLET1217).

Output:
```text
hello user7
```

Not: `var name = loadName(id)` — prints `hello <future>` instead of `hello user7`.

Keywords: async, await, async fun, Future, Promise, coroutine, suspend fun, Task, async def
