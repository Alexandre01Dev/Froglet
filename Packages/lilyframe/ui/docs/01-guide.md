# Guide

`lilyframe.ui` is LilyFrame's UI core: the layout, retained documents, text and paint lists its hosts draw with. From
Froglet, this version gives its SVG engine, the one LilyFrame draws `<img src="….svg">` and inline SVG with.

## An SVG's size

`svgNaturalSize(svg)` is the size an SVG has on its own, in CSS pixels, as CSS Images 3 defines it:

- its `width` and `height`;
- with a `viewBox` alone, the view box's ratio fitted in 300 x 150;
- with neither, no natural size: `Err("the document has neither a size nor a view box")`. It still draws, at the
  size it is given.

## An SVG's picture

`renderSvg(svg, width, height)` draws it at `width` x `height` pixels and gives straight (not premultiplied) RGBA,
the top row first, 4 bytes a pixel: pixel (x, y) starts at `(y * width + x) * 4`. The document is scaled to the size
as an `<img>` would be; one with neither a view box nor a size takes its user units from the pixels. Each side goes
from 1 to `maxSvgSide()`, 8192, which the package checks before calling the library.

A picture is a `List<UInt8>`, copied from the library into Froglet once per call (and the empty buffer copied in):
an 8192 x 8192 picture is 256 MiB each way.

A program compiled with `frog run --native` cannot read the picture's bytes yet: the native backend does not index
a list that a `Result` carries (FLETC1510), so there `len(rgba)` works and `rgba[i]` does not. The VM and the IL
tiers read it whole.

Errors: `Err("not an SVG document")` for what does not parse as SVG, `Err("the text is not UTF-8")`, and the size
errors above.

## What is not bound yet

The core's layout (batches of nodes in, rects out), its retained documents, text shaping and paint lists pass arrays
of structs by pointer, which `frog bind` cannot bind yet: 20 functions, listed with their reasons in
[the C API](03-c-api.md). What it could bind is there (versions, contexts and documents made and freed, fonts added
and removed), unwrapped, since nothing can be laid out without the rest.

## Threads

The SVG functions keep no state and may be called from several threads at once.

## Platforms

linux-x64 and win-x64 (`native/<platform>/`). No macOS build yet.
