# std.future

What a program does with several Futures at once, as ordinary Froglet over `Future.from` and `then`. `Future<T>`, `async`
and `await` themselves belong to the language (FROGLET_SPEC.md §10.1).

```froglet
var both = await Future.all([fetch("a"), fetch("b")]);      // every value, in this order
var first = await Future.any([mirror1(), mirror2()]);       // whichever succeeds first
var text = await Future.race([mirror1(), mirror2()]);       // the first success, and stop the other download
var page = await Future.withTimeout(fetch("a"), 2s);        // or the error TimedOut, and the fetch is stopped
```

There is nothing to import: a file that writes one of these functions as `Future.all` gets this module's include from the
compiler (Compilation/FletFutureSynthesis.flet), and a file that writes none gets none of it. The functions can also be
called by their own names after `include std.future as future;`.

| Function | Gives |
|---|---|
| `all(futures: List<Future<T>>): Future<List<T>>` | every value, in the order of the list; the first failure to arrive if one fails; `[]` at once for an empty list |
| `any(futures: List<Future<T>>): Future<T>` | the first value to arrive; when every Future failed, the error of the first in the list; `FutureEmpty` for an empty list |
| `race(futures: List<Future<T>>): Future<T>` | the same value or error as `any`; on success it cancels the other Futures unless something else waits for them |
| `withTimeout(future: Future<T>, limit: Duration): Future<T>` | what the Future gives if it comes in time, else the error `TimedOut`; the Future is then cancelled, unless something else waits for it |

Cancelling one of them cancels the Futures it is made of, those that nothing else waits for (FROGLET_SPEC.md §10.3).
The executor given to `Future.from` returns the list of these Futures. `race` waits for each through an async function
of its own, so it can cancel just its own wait for a shared Future.

The text of `future.flet` is also in the host surface (Tools/FrogCliSelfHost/surface/cli-host-surface.txt), from which a
frog serves it: change both, then run `frog run Tools/FrogCliSelfHost/surface/generate.flet`.
`Tools/FletSelfHost/tests/futures.sh` checks that they agree.

It lives here and not in `Bundled/`, as std.contracts does: the C# compiler does not have it, and its tests list the
packages of `Bundled/`. That compiler writes `all` and `any` into the module that calls them (FletFutureSynthesis.cs).
