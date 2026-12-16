# Catch the error of an async call

An error thrown inside an async function comes out at the `await`, so put the `await` inside the `try`; a Future stored in a variable and awaited after the `try` throws past it.

Output:
```text
level forest
default level (NoName)
```

Not: `try { pending = loadLevel(name) } ... await pending after the try` — the run fails with `FLET2032: A Future failed and nothing awaited it: NoName: a level needs a name`.

Keywords: try catch, async error, exception, await, rejected promise, catch, error handling, Future
