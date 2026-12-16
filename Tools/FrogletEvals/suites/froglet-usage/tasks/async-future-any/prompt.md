# Use whichever async call finishes first

`await Future.any([a(), b()])` gives the value of the first Future to complete, whatever its place in the list; it fails only when every one has failed.

Output:
```text
asia
```

Not: `(await Future.all([...]))[0]` — prints `europe` instead of `asia`.

Keywords: Future.any, Promise.any, Promise.race, asyncio.wait FIRST_COMPLETED, Task.WhenAny, select, first to finish
