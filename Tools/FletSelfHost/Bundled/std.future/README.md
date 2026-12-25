# std.future

What a program does with several Futures at once, as ordinary Froglet over `Future.from` and `then`. `Future<T>`, `async`
and `await` themselves belong to the language (FROGLET_SPEC.md §10.1).

```froglet
var both = await Future.all([fetch("a"), fetch("b")]);      // every value, in this order
var first = await Future.any([mirror1(), mirror2()]);       // whichever succeeds first
```

There is nothing to import: a file that writes `Future.all` or `Future.any` gets this module's include from the
compiler (Compilation/FletFutureSynthesis.flet), and a file that writes neither gets none of it. The functions can also be
called by their own names after `include std.future as future;`.

| Function | Gives |
|---|---|
| `all(futures: List<Future<T>>): Future<List<T>>` | every value, in the order of the list; the first failure to arrive if one fails; `[]` at once for an empty list |
| `any(futures: List<Future<T>>): Future<T>` | the first value to arrive; when every Future failed, the error of the first in the list; `FutureEmpty` for an empty list |

The text of `future.flet` is also in the host surface (Tools/FrogCliSelfHost/surface/cli-host-surface.txt), from which a
frog serves it: change both, then run `frog run Tools/FrogCliSelfHost/surface/generate.flet`.
`Tools/FletSelfHost/tests/futures.sh` checks that they agree.

It lives here and not in `Bundled/`, as std.contracts does: the C# compiler does not have it, and its tests list the
packages of `Bundled/`. It writes these functions into the module that calls them (FletFutureSynthesis.cs).
