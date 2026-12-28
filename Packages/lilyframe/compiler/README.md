# lilyframe.compiler

LilyFrame's site compiler from Froglet: a site's HTML and CSS page compiled, for a window of a given size, into the
records LilyFrame's UI core lays out and draws (`native/lilyframe-compiler`, C API `include/lilyframe_compiler.h`).

```sh
frog add lilyframe.compiler     # the project grants it the ffi capability (frog add asks)
```

## Example

```froglet
import lilyframe.compiler.{Page, Section, compileSite};

match (compileSite("/srv/my-site", null, 1280.0, 800.0)) {     // index.html, for a 1280 x 800 window
    Ok(compiled) => {
        using var page = compiled {
            print(page.compiled());                             // true
            print(page.byteCount(Section.Nodes) > 0);           // true
            print(page.byteCount(Section.Unsupported));         // what the compiler did not take, as bytes of text
        }
    },
    Err(message) => { print(message); }
}
```

## What it gives

| | |
|---|---|
| `compileSite(folder, page, width, height)` | a compiled page (`page` null: index.html); `folder` must be absolute |
| `page.compiled()` | whether the compiler made it |
| `page.byteCount(section)` | the size of each section: `Nodes`, `Unsupported`, `Warnings`, `NotDrawn`, `States`, `Media` |
| `isAbsolute(path)` | the check `compileSite` makes before the library sees the path |
| `abiVersion()` | the library's C ABI (this package: 2) |

The raw module, `lilyframe.compiler.lilyframe_compiler_raw`, has the header's five functions (`frog bind`, rules in
`bind.rules`); the page "The C API" documents it.

## Ownership, threads

- A `Page` owns what the compiler made: `dispose()` frees it.
- A page is compiled on the calling thread; compiles of different pages may run on different threads at once.
- **The sections' bytes are not read yet**: `lfc_page_bytes` gives a pointer and a length, which `frog bind` reads as
  a bare pointer. Their sizes are exact; reading them waits for `frog bind` to copy a pointer with its length into a
  `List<UInt8>`.

## Native library

`native/<platform>/` holds `liblilyframe_compiler.so` (linux-x64) or `lilyframe_compiler.dll` (win-x64), built by
`Packages/lilyframe/build-natives.sh`; not committed. No macOS build exists yet.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
