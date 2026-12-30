# lilyframe.ui

LilyFrame's UI core from Froglet (`native/lilyframe-ui`, C API `include/lilyframe_ui.h`). This version gives its SVG
engine: an SVG document's natural size, and its picture as RGBA pixels.

```sh
frog add lilyframe.ui           # the project grants it the ffi capability (frog add asks)
```

## Example

```froglet run
import lilyframe.ui.{SvgSize, svgNaturalSize, renderSvg};

String svg = "<svg xmlns='http://www.w3.org/2000/svg' width='40' height='20'><rect width='40' height='20' fill='#2a7'/></svg>";
match (svgNaturalSize(svg)) {
    Ok(size) => { print("${size.width} x ${size.height}"); },  // 40 x 20
    Err(message) => { print(message); }
}
match (renderSvg(svg, 80, 40)) {                                // drawn at twice its size
    Ok(rgba) => { print(len(rgba)); },                          // 12800: 80 x 40 pixels, 4 bytes each
    Err(message) => { print(message); }
}
```

```output
40 x 20
12800
```

## What it gives

| | |
|---|---|
| `svgNaturalSize(svg)` | the width and height in CSS pixels; with a view box alone, its ratio fitted in 300 x 150 |
| `renderSvg(svg, width, height)` | straight RGBA, top row first; each side from 1 to `maxSvgSide()` (8192) |
| `abiVersion()`, `svgAbiVersion()` | the library's C ABIs |

## Not bound yet

The rest of the C API (layout batches, retained documents, text, paint lists: 20 functions) passes arrays of structs
by pointer, which `frog bind` cannot bind yet; the page "The C API" lists each one it skipped and why. What it
could bind is there: versions, contexts and documents made and freed, fonts added and removed.

## Threads

The SVG functions keep no state and may be called from several threads at once. A picture's buffer is copied into
Froglet and back once per call: a picture of 8192 x 8192 is 256 MiB each way.

## Native library

`native/<platform>/` holds `liblilyframe_ui.so` (linux-x64) or `lilyframe_ui.dll` (win-x64), built by
`Packages/lilyframe/build-natives.sh`; not committed. No macOS build exists yet.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
