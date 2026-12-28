# lilyframe.host

LilyFrame's page host from Froglet (`native/lilyframe-host`, C API `include/lilyframe_host.h`): the process's settings
for the pages it compiles, and a page bundle (`.lfb`, written by LilyFrameDesktop) opened, laid out at a size and read
back.

```sh
frog add lilyframe.host         # the project grants it the ffi capability (frog add asks)
```

## Example

```froglet
import lilyframe.host.{View, ColorScheme, openBundle, setColorScheme, setDevice};

setColorScheme(ColorScheme.Dark);
setDevice("linux", "desktop", false, false);
match (openBundle("/srv/app/page.lfb")) {
    Ok(opened) => {
        using var view = opened {
            match (view.layOut(1280.0, 800.0, 1.0)) {
                Ok(frame) => { print("${frame.items} quads, ${frame.clips} clips"); },
                Err(message) => { print(message); }
            }
            print(view.title());
        }
    },
    Err(message) => { print(message); }   // "the bundle could not be read, …: /srv/app/page.lfb"
}
```

## What it gives

| | |
|---|---|
| `setColorScheme`, `setDevice`, `setSafeArea`, `setMemoryBudget`, `governMemory` | the process's settings for the pages compiled from now on |
| `openBundle(path)` | a `View` of a page bundle |
| `view.layOut(width, height, scale)` | lays it out without drawing it: how many quads and clips its draw list holds |
| `view.title()`, `takeNavigation()`, `takeOpened()` | its title, and the addresses its scripts asked to go to or to open outside |
| `view.scrollY()`, `setScrollY`, `cursor()`, `nextFrameIn()`, `setVirtualClock` | its scroll, cursor and clock |
| `statusText(status)` | a status of the raw module as text |

## Not bound yet

- **Drawing.** `lfh_view_render` takes the host's engine calls (glyphs, textures, the clipboard) as a table of C
  function pointers and gives a C array of structs: neither crosses from Froglet yet. `layOut` passes no host, which
  the library takes as one that draws no glyph and uploads no picture.
- **Opening a site folder.** `lfh_view_open_site` takes its options as a struct by pointer: a view comes only from a
  bundle written beforehand.
- **Events** (pointer, keys, text, window state), the inspector, `lfh_memory_stats`: structs by pointer.

The page "The C API" (the raw module `lilyframe.host.lilyframe_host_raw`) lists each skipped function and why.

## Ownership, threads

- A `View` owns its page: `dispose()` frees it. Its texts are copied into Froglet strings (the buffer is always passed
  with its own length).
- A view is used from the thread that opened it, one call at a time (the library refuses others); the memory budget
  from the thread that first set it. Pages are compiled on the calling thread, which needs 1 MiB of stack.
- The settings are the process's: every view compiled after a change sees it.

## Native library

`native/<platform>/` holds `liblilyframe_host.so` (linux-x64) or `lilyframe_host.dll` (win-x64), built by
`Packages/lilyframe/build-natives.sh`; not committed. No macOS build exists yet.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
