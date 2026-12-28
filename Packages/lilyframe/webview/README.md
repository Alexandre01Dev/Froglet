# lilyframe.webview

LilyFrame's native web view from Froglet (`native/lilyframe-webview`, C API `include/lilyframe_webview.h`). This
version gives the life cycle that decides when a web view starts, sleeps and goes, and whether one can start on this
machine.

```sh
frog add lilyframe.webview      # the project grants it the ffi capability (frog add asks)
```

## Example

```froglet
import lilyframe.webview.{Life, Command, newLife, unavailable};

print(unavailable() ?? "a web view can start here");
match (newLife()) {
    Ok(made) => {
        using var life = made {
            print(life.step(0.0, true));    // Command.Create: shown for the first time
            print(life.step(10.0, false));  // Command.Nothing: hidden, suspended after 5 s
            print(life.deadline() ?? -1.0); // 15: null when nothing is due
        }
    },
    Err(message) => { print(message); }
}
```

## What it gives

| | |
|---|---|
| `newLife()` | a life with the library's defaults: hidden 5 s, suspended; hidden 60 s, unloaded |
| `life.step(now, visible)` | the `Command` to carry out now: `Create`, `Suspend`, `Resume`, `Unload`, `Restore` or `Nothing` |
| `life.note(now, event)` | what happened to the view (`Input`, `Frame`, `Suspended`, `SuspendFailed`, `Navigate`) |
| `life.state()`, `deadline()`, `watching()` | where it is, when `step` next has work, whether visibility must be checked |
| `life.remember(address, scroll)`, `address()`, `scroll()` | what an unloaded view comes back to |
| `unavailable()` | why no web view can start here, or null |

The life is pure logic over the caller's clock, the same on every system.

## Not bound yet

The view itself (`lfwv_view_*`) is in the raw module `lilyframe.webview.lilyframe_webview_raw` but not wrapped:
showing a page needs `lfwv_view_load` and reading its events `lfwv_view_poll`, which pass structs by pointer, which
`frog bind` cannot bind yet. A life's own settings (`lfwv_life_new`'s config) wait for the same reason: `newLife()`
takes the defaults.

## Threads, systems

A `Life` is used by one thread at a time and freed by `dispose()`. Web views run on Windows (WebView2: the library loads
`WebView2Loader.dll`, Microsoft's redistributable this package ships beside it, at the first view); on macOS and Linux
`unavailable()` says why not, and the life cycle works everywhere.

## Native library

`native/<platform>/` holds `liblilyframe_webview.so` (linux-x64) or `lilyframe_webview.dll` (win-x64), built by
`Packages/lilyframe/build-natives.sh`; not committed. No macOS build exists yet.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
