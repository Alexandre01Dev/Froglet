# Guide

`lilyframe.host` is LilyFrame's page host: what LilyFrameDesktop and FrogLight run a compiled page in. It opens a page
bundle, lays the page out at a window's size, runs its scripts, and gives the host a draw list of quads and clips to
draw with its own engine. From Froglet, this version sets the process's settings and opens bundles to lay them out
and read them back, without drawing.

## The process's settings

They apply to every page compiled or restyled after the call, and are the process's, not a view's:

| | |
|---|---|
| `setColorScheme(scheme)` | `prefers-color-scheme`: `System`, `Light` or `Dark` |
| `setDevice(platform, formFactor, touch, marksRoot)` | the device pages see: platform `android`, `ios`, `windows`, `macos`, `linux` or `web`; form factor `mobile`, `tablet` or `desktop` (null keeps the current one); `touch` for a finger's pointer; `marksRoot` for `data-platform` and `data-form-factor` on the root element. An unknown name is `Err("invalid argument")` |
| `setSafeArea(top, right, bottom, left)` | `env(safe-area-inset-*)` in CSS pixels; negative or not finite is 0, past 10 000 is an `Err` with nothing changed |
| `setMemoryBudget(megabytes)`, `governMemory()` | the pages' memory budget (0 turns it off); made on the thread of the first call, which alone governs it: between two frames, and every 250 ms to 1 s while none is drawn |

## A view

`openBundle(path)` opens a `.lfb` page bundle, as LilyFrameDesktop writes it, and gives a `View`; `Err` names the
path when the file cannot be read or is no bundle. Then:

- `layOut(width, height, scale)` lays the page out in a box of `width` x `height` logical pixels at `scale` physical
  pixels each, and gives how many quads and clips its draw list holds. Nothing is drawn: no glyph or picture is asked
  for;
- `title()`, `takeNavigation()` and `takeOpened()` read the window's title, a page of its own site its scripts asked
  to go to, and an address to open outside the app (taken once each; `""` for none);
- `scrollY()`, `setScrollY(y)`, `cursor()` (0 for the arrow, else one of LilyFrame's cursor numbers);
- `nextFrameIn()` is when the next frame is wanted (animations, timers), null when nothing moves on its own;
  `setVirtualClock(true)` makes every frame a 60th of a second whatever the time, for tests and captures.

## What is not bound yet

- **Drawing.** `lfh_view_render` takes the host's engine calls (glyphs, textures, the clipboard) as a table of C
  function pointers and gives a C array of draw items: neither crosses from Froglet yet. `layOut` passes no host,
  which the library takes as one that draws no glyph and uploads no picture.
- **Opening a site folder.** `lfh_view_open_site` takes its options as a struct by pointer: a view comes only from a
  bundle written beforehand.
- **Input and window state** (`lfh_view_events`, `lfh_view_set_window`), the inspector, `lfh_memory_stats`: structs
  by pointer.

The raw functions bound so far, and each skipped one with its reason, are in [the C API](03-c-api.md).

## Ownership and threads

A `View` owns its page until `dispose()`. A view is used from the thread that opened it, one call at a time; the
library refuses others (`LFH_WRONG_THREAD`, `LFH_BUSY`). Pages are compiled on the calling thread, which needs 1 MiB
of stack. Texts are copied into Froglet strings, the buffer always passed with its own length.

## Platforms

linux-x64 and win-x64 (`native/<platform>/`). No macOS build yet.
