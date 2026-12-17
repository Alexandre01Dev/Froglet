# Duration

Sources: Editors/Language/froglet-language.json (types: Duration, its documentation).

A length of time, written 250ms, 2s or 1min and stored in seconds: what now() returns and sleep(duration) waits for.

No source lists its members.

## Example

Example `async-future-any` (Tools/FrogletEvals/suites/froglet-usage/tasks/async-future-any): Use whichever async call finishes first. Its output is checked by `verify`.

```froglet
fun mirror(name: String, delay: Duration): String {
    await sleep(delay)
    return name
}

fun fastestMirror(): String {
    return await Future.any([mirror("europe", 80ms), mirror("asia", 20ms), mirror("america", 50ms)])
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await fastestMirror())
}
check().detach()
```

Output of the driver:

```text
asia
```

Other examples that name it: `async-future-all`, `async-sleep`, `async-timeout`, `std-streams-merge`.
