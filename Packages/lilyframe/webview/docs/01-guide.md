# Guide

`lilyframe.webview` is LilyFrame's native web view: a real browser engine (WebView2 on Windows) a host shows where a
page asks for one, beside what LilyFrame draws itself. A web view costs memory and a process, so LilyFrame gives each
one a **life**: when it is first made, when it sleeps while hidden, when it is unloaded and later restored where it
was. This version gives that life cycle, and whether a web view can start on the machine.

## The life cycle

A `Life` is pure logic over the host's clock: it makes no view and starts no thread, and gives the same answers on
every system. Each frame, the host calls `step(now, visible)` with a monotonic time in seconds and whether the view
was shown, and carries out the `Command` it gets, calling `step` again until it gives `Nothing`:

| Command | The host |
|---|---|
| `Create` | makes the view, sizes it and loads its page: the first time it is shown, never before |
| `Suspend` | suspends it (hidden 5 s), then tells the life how it went: `note(now, LifeEvent.Suspended)` or `SuspendFailed` (tried again 5 s later) |
| `Resume` | resumes it: shown again, or a script or a message needs it to run |
| `Unload` | calls `remember(address, scroll)` with where it was, frees it and keeps showing its last picture (hidden 60 s) |
| `Restore` | makes it again, loads `address()` and scrolls back to `scroll()` once it loaded |

`note(now, event)` tells the life what happened: the user's `Input`, a new `Frame`, the outcome of a suspension, or
`Navigate` when the host showed another page in the view or called it (which wakes a suspended view).

`deadline()` is when `step` next has something to do if nothing changes (null when nothing will: the host's loop may
sleep), and `watching()` whether visibility must still be checked each frame. `state()` is where the life is: `Cold`,
`Live`, `Suspending`, `Suspended` or `Unloaded`.

## What is not bound yet

The view itself (`lfwv_view_create`, `_load`, `_poll`, `_frame`… in [the C API](03-c-api.md)) is bound in part but not
wrapped: showing a page needs `lfwv_view_load` and reading its events `lfwv_view_poll`, which pass structs by
pointer, which `frog bind` cannot bind yet. A life's own timings (`lfwv_life_new`'s configuration) wait for the same
reason: `newLife()` takes the library's defaults.

## Systems

Web views run on Windows, with the WebView2 runtime; the library loads `WebView2Loader.dll` at the first view, from its
own folder, where this package ships it (Microsoft's redistributable, its licence in LICENSE). On macOS and Linux,
and on a Windows without the runtime, `unavailable()` says why no view can start; the life cycle works everywhere.

## Threads

A `Life` is used by one thread at a time and freed by `dispose()`.
