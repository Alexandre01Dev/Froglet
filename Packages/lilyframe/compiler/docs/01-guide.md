# Guide

`lilyframe.compiler` compiles a static site's page the way LilyFrameDesktop does: HTML and CSS in, the node records
LilyFrame's UI core lays out and draws out, for a window of a given size. A Froglet program uses it to check that a
site compiles, to see what the compiler did not take, or to prepare pages ahead of a host that draws them.

## Compiling a page

`compileSite(folder, page, width, height)` reads `page` (relative to `folder`; null for `index.html`) and what it links
to, then compiles it for a window of `width` x `height` CSS pixels. The folder must be absolute: the library resolves
no relative path, and the package refuses one before calling it (`isAbsolute` says which are). It gives:

- `Err` when the page cannot be read (the message names the page and the folder) or the window has no area;
- `Ok(page)` otherwise, even when the compiler refused the page: `page.compiled()` says whether it made it.

A page is not compiled when the core could not take its tree as it is: a page nesting deeper than the core's 128
levels under an element whose clip, opacity, filter, transform or positioning flattening would lose, or a state or
a width giving such an element. The `Unsupported` section then says why.

## Sections

| Section | Holds |
|---|---|
| `Nodes` | the node records the core lays out (empty when the page did not compile) |
| `Unsupported` | what the compiler did not take, one reason a line |
| `Warnings` | what it took with a loss, one a line |
| `NotDrawn` | what it took but does not draw yet |
| `States` | the styles of states (hover, focus…) the host switches |
| `Media` | the styles of media queries the host switches when the window changes |

`byteCount(section)` gives each one's size. **Reading the bytes is not bound yet**: `lfc_page_bytes` returns a
pointer and a length, which `frog bind` reads as a bare pointer. When it can copy a pointer with its length, `Page`
gains `bytes(section)` and `report(section)` (the reports are UTF-8 lines).

## Ownership and threads

A `Page` owns what the compiler made until `dispose()`. Pages are compiled on the calling thread; different pages may
be compiled on different threads at once, a page is used by one thread at a time. Compiling a large page with media
queries can take seconds: the states and media sections are made with the page.

## Platforms

linux-x64 and win-x64 (`native/<platform>/`). No macOS build yet.
