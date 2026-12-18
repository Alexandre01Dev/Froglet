# Start async code from the top level of a file

Top-level code cannot `await` (FLET1962): put the async code in a function and start it with `.detach()`. Only a function that awaits returns a Future; `.detach()` on a function that does not is a run-time error.

Output:
```text
score 42
```

Not: `main().detach() where main never awaits` — the run fails with `FLET3004: Type 'Null' has no method 'detach'.`.

Keywords: main, entry point, top-level await, asyncio.run, runBlocking, detach, fire and forget, async main
