# Future

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Future); Editors/Language/froglet-language.json (types: Future, its documentation).

A value that is not ready yet, such as what an async function returns: await it for its T, or then(fun(result)) for its Result<T, Error>. Made by Future.resolved, Future.failed and Future.from.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun cancel(): Bool`: Stops this pending Future: a sleep never completes; an async function gets the error Cancelled at the await it is at, or at its next one when a value is on its way. Returns whether there was something to stop. Examples: `async-cancel-timer`.
- `fun detach(): Void`: Lets this Future run without awaiting it. Its failure is still reported as an unhandled error.
- `fun then(callback: Any): Void`: Calls callback with this Future's Result<T, Error> once it completes. The callback is always queued on the host scheduler, never run inline, even when the Future is already complete. @param callback A fun(Result<T, Error>): Void. Examples: `async-cancel-timer`.

## Example

Example `async-cancel-timer` (Tools/FrogletEvals/suites/froglet-usage/tasks/async-cancel-timer): Cancel a pending sleep so it never completes. Its output is checked by `verify`.

```froglet
fun remindLater(log: List<String>): Future<Void> {
    var timer = sleep(100ms)
    timer.then(fun(result) { log.add("reminder") })
    return timer
}

fun cancelReminder(log: List<String>): String {
    var timer = remindLater(log)
    var first = timer.cancel()
    var second = timer.cancel()
    await sleep(150ms)
    return "cancelled ${first}, again ${second}, log ${log}"
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    List<String> log = []
    print(await cancelReminder(log))
}
check().detach()
```

Output of the driver:

```text
cancelled true, again false, log []
```

Other examples that name it: `async-pool-for`, `async-future-any`, `async-declare`, `async-future-from`, `async-future-all`, `async-sleep`, `async-timeout`, `std-parallel-all` and 4 more.
