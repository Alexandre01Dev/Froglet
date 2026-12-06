# The C API: `lilyframe_compiler_raw`

`compiler/lilyframe_compiler_raw.flet` is `include/lilyframe_compiler.h` as `frog bind` bound it: 5 functions of the library `lilyframe_compiler`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.compiler.lilyframe_compiler_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Rules applied

Where `bind.rules` overrides what `frog bind` would do on its own:

```
owned lfc_compile_site
```

lfc_compile_site makes the page lfc_page_free frees ("compile" is not a verb frog bind reads as making one).

## Functions

### `lfc_abi_version`

```froglet
fun lfc_abi_version(): UInt32
```

### `lfc_compile_site`

```froglet
fun lfc_compile_site(folder: String?, page: String?, width: Float, height: Float): LfcPage?
```

page: relative to folder, NULL for index.html; width and height in CSS pixels. NULL when the page cannot be read.

### `lfc_page_bytes`

```froglet
fun lfc_page_bytes(page: LfcPage, kind: UInt32, ref length: UInt64): Pointer?
```

Valid until the page is freed.

### `lfc_page_compiled`

```froglet
fun lfc_page_compiled(page: LfcPage): Bool
```

### `lfc_page_free`

```froglet
fun lfc_page_free(page: LfcPage)
```

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `LfcPage` | `LfcPage *` | `lfc_page_free` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LFC_ABI_VERSION` | `UInt32` | `2` |
| `LFC_MEDIA` | `UInt32` | `5` |
| `LFC_NODES` | `UInt32` | `0` |
| `LFC_NOT_DRAWN` | `UInt32` | `3` |
| `LFC_STATES` | `UInt32` | `4` |
| `LFC_UNSUPPORTED` | `UInt32` | `1` |
| `LFC_WARNINGS` | `UInt32` | `2` |
