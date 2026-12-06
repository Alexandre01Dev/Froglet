# The C API: `lilyframe_ui_raw`

`ui/lilyframe_ui_raw.flet` is `include/lilyframe_ui.h` as `frog bind` bound it: 14 functions of the library `lilyframe_ui`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.ui.lilyframe_ui_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Functions

### `lf_svg_abi_version`

```froglet
fun lf_svg_abi_version(): UInt32
```

### `lf_svg_natural_size`

```froglet
fun lf_svg_natural_size(svg: List<UInt8>, ref out_width: Float, ref out_height: Float): UInt32
```

The natural size in CSS pixels: width and height, or with only a view box its ratio fitted in 300x150 (CSS Images 3 section 5.2). Writes the outputs only on LF_UI_OK; LF_SVG_NO_SIZE for an SVG with neither (it still draws).

### `lf_svg_render`

```froglet
fun lf_svg_render(svg: List<UInt8>, width: UInt32, height: UInt32, viewport_width: Float, viewport_height: Float, out_rgba: List<UInt8>): UInt32
```

Draws the image at width x height pixels into out_rgba (at least width * height * 4 bytes): straight RGBA, top row first, fully transparent pixels given their visible neighbours' colour two pixels deep (no dark fringe when a GPU filters it). A document with no view box nor size takes its user units from viewport_width x viewport_height (the CSS pixels of the box it fills; 0 for the pixels). out_rgba is written only on LF_UI_OK.

### `lf_ui_abi_version`

```froglet
fun lf_ui_abi_version(): UInt32
```

C calling convention. The version is checked once before first use of a loaded module.

### `lf_ui_context_create`

```froglet
fun lf_ui_context_create(reserve: UInt32, ref out_context: LfUiContext): UInt32
```

### `lf_ui_context_destroy`

```froglet
fun lf_ui_context_destroy(context: LfUiContext)
```

### `lf_ui_document_abi_version`

```froglet
fun lf_ui_document_abi_version(): UInt32
```

### `lf_ui_document_add_font`

```froglet
fun lf_ui_document_add_font(document: LfUiDocument, font: LfUiTextFont, ref out_font: UInt32): UInt32
```

Holds font for the document's text leaves and writes its number (from 1, at most 1024 fonts held at once, then LF_UI_INVALID_FONT) to *out_font (0 on error): a removed font's number when there is one. The document shares the font: it may be destroyed with lf_ui_text_font_destroy afterwards, the document keeps it until its own destruction. font must come from this loaded library. NULL font: LF_UI_INVALID_FONT.

### `lf_ui_document_create`

```froglet
fun lf_ui_document_create(abi_version: UInt32, reserve: UInt32, ref out_document: LfUiDocument): UInt32
```

abi_version must equal LF_UI_DOCUMENT_ABI_VERSION; reserve is 0..LF_UI_DOCUMENT_MAX_NODES nodes of storage. On success writes a newly owned document; on error the out slot is untouched.

### `lf_ui_document_destroy`

```froglet
fun lf_ui_document_destroy(document: LfUiDocument)
```

### `lf_ui_document_remove_font`

```froglet
fun lf_ui_document_remove_font(document: LfUiDocument, font: UInt32): UInt32
```

Stops holding the font numbered font (ABI 34): the document drops its share of it, and lf_ui_document_add_font gives the number out again. No committed node's text or strut may name it (LF_UI_FONT_IN_USE); LF_UI_INVALID_FONT when no font has that number. Between batches, as add_font.

### `lf_ui_document_replace_font`

```froglet
fun lf_ui_document_replace_font(document: LfUiDocument, font: UInt32, replacement: LfUiTextFont): UInt32
```

Holds replacement under the number of the font numbered font, dropping the document's share of the one it held (ABI 34). No committed node's text or strut may name it (LF_UI_FONT_IN_USE): a host recycles the numbers of fonts it no longer sets text in. LF_UI_INVALID_FONT when no font has that number, or for a NULL replacement.

### `lf_ui_text_abi_version`

```froglet
fun lf_ui_text_abi_version(): UInt32
```

### `lf_ui_text_font_destroy`

```froglet
fun lf_ui_text_font_destroy(font: LfUiTextFont)
```

Destroy each font exactly once, after its last use and before unloading the module; NULL is a no-op.

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `LfUiContext` | `lf_ui_context *` | `lf_ui_context_destroy` |
| `LfUiDocument` | `lf_ui_document *` | `lf_ui_document_destroy` |
| `LfUiTextFont` | `lf_ui_text_font *` | `lf_ui_text_font_destroy` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LF_SVG_INVALID_SIZE` | `UInt32` | `50` |
| `LF_SVG_NOT_SVG` | `UInt32` | `48` |
| `LF_SVG_NO_SIZE` | `UInt32` | `49` |
| `LF_UI_ABI_MISMATCH` | `UInt32` | `10` |
| `LF_UI_ABI_VERSION` | `UInt32` | `1` |
| `LF_UI_ACCESS_ALL` | `UInt32` | `511` |
| `LF_UI_ACCESS_CHECKED` | `UInt32` | `2` |
| `LF_UI_ACCESS_DISABLED` | `UInt32` | `1` |
| `LF_UI_ACCESS_EXPANDABLE` | `UInt32` | `16` |
| `LF_UI_ACCESS_EXPANDED` | `UInt32` | `32` |
| `LF_UI_ACCESS_FOCUSABLE` | `UInt32` | `65536` |
| `LF_UI_ACCESS_FOCUSED` | `UInt32` | `131072` |
| `LF_UI_ACCESS_HIDDEN` | `UInt32` | `64` |
| `LF_UI_ACCESS_MIXED` | `UInt32` | `4` |
| `LF_UI_ACCESS_READ_ONLY` | `UInt32` | `128` |
| `LF_UI_ACCESS_REQUIRED` | `UInt32` | `256` |
| `LF_UI_ACCESS_SELECTED` | `UInt32` | `8` |
| `LF_UI_ALIGN_AUTO` | `UInt32` | `0` |
| `LF_UI_ALIGN_BASELINE` | `UInt32` | `5` |
| `LF_UI_ALIGN_CENTER` | `UInt32` | `3` |
| `LF_UI_ALIGN_CONTENT_BASELINE` | `UInt32` | `7` |
| `LF_UI_ALIGN_CONTENT_CENTER` | `UInt32` | `2` |
| `LF_UI_ALIGN_CONTENT_FLEX_END` | `UInt32` | `1` |
| `LF_UI_ALIGN_CONTENT_FLEX_START` | `UInt32` | `0` |
| `LF_UI_ALIGN_CONTENT_LAST_BASELINE` | `UInt32` | `8` |
| `LF_UI_ALIGN_CONTENT_SPACE_AROUND` | `UInt32` | `5` |
| `LF_UI_ALIGN_CONTENT_SPACE_BETWEEN` | `UInt32` | `4` |
| `LF_UI_ALIGN_CONTENT_SPACE_EVENLY` | `UInt32` | `6` |
| `LF_UI_ALIGN_CONTENT_STRETCH` | `UInt32` | `3` |
| `LF_UI_ALIGN_FLEX_END` | `UInt32` | `2` |
| `LF_UI_ALIGN_FLEX_START` | `UInt32` | `1` |
| `LF_UI_ALIGN_LAST_BASELINE` | `UInt32` | `7` |
| `LF_UI_ALIGN_NORMAL` | `UInt32` | `6` |
| `LF_UI_ALIGN_SAFE` | `UInt32` | `256` |
| `LF_UI_ALIGN_STRETCH` | `UInt32` | `4` |
| `LF_UI_ALLOCATION_FAILED` | `UInt32` | `9` |
| `LF_UI_BASELINE_EDGE_BORDER` | `UInt32` | `2` |
| `LF_UI_BASELINE_EDGE_CONTENT` | `UInt32` | `4` |
| `LF_UI_BASELINE_EDGE_MARGIN` | `UInt32` | `0` |
| `LF_UI_BASELINE_IGNORES_OVERFLOW` | `UInt32` | `1` |
| `LF_UI_BORDER_COLLAPSE` | `UInt32` | `1` |
| `LF_UI_BORDER_SEPARATE` | `UInt32` | `0` |
| `LF_UI_BOX_FIXED` | `UInt32` | `4` |
| `LF_UI_BOX_INLINE` | `UInt32` | `8` |
| `LF_UI_BOX_LAID_OUT` | `UInt32` | `1` |
| `LF_UI_BOX_SCROLLS` | `UInt32` | `2` |
| `LF_UI_BOX_SIZING_BORDER_BOX` | `UInt32` | `1` |
| `LF_UI_BOX_SIZING_CONTENT_BOX` | `UInt32` | `0` |
| `LF_UI_BUFFER_TOO_SMALL` | `UInt32` | `7` |
| `LF_UI_CAPTION_BOTTOM` | `UInt32` | `1` |
| `LF_UI_CAPTION_TOP` | `UInt32` | `0` |
| `LF_UI_CLEAR_BOTH` | `UInt32` | `3` |
| `LF_UI_CLEAR_LEFT` | `UInt32` | `1` |
| `LF_UI_CLEAR_NONE` | `UInt32` | `0` |
| `LF_UI_CLEAR_RIGHT` | `UInt32` | `2` |
| `LF_UI_COLUMN` | `UInt32` | `1` |
| `LF_UI_CONTAIN_BLOCK_SIZE` | `UInt32` | `2` |
| `LF_UI_CONTAIN_COMPRESSIBLE` | `UInt32` | `256` |
| `LF_UI_CONTAIN_INLINE_SIZE` | `UInt32` | `1` |
| `LF_UI_CONTAIN_SIZE` | `UInt32` | `3` |
| `LF_UI_CONTENT_BREAK` | `UInt32` | `3` |
| `LF_UI_CONTENT_MEASURED` | `UInt32` | `1` |
| `LF_UI_CONTENT_NONE` | `UInt32` | `0` |
| `LF_UI_CONTENT_REPLACED` | `UInt32` | `4` |
| `LF_UI_CONTENT_TEXT` | `UInt32` | `2` |
| `LF_UI_CURSOR_ALIAS` | `UInt32` | `13` |
| `LF_UI_CURSOR_ALL_SCROLL` | `UInt32` | `20` |
| `LF_UI_CURSOR_AUTO` | `UInt32` | `1` |
| `LF_UI_CURSOR_CELL` | `UInt32` | `9` |
| `LF_UI_CURSOR_COL_RESIZE` | `UInt32` | `21` |
| `LF_UI_CURSOR_CONTEXT_MENU` | `UInt32` | `4` |
| `LF_UI_CURSOR_COPY` | `UInt32` | `14` |
| `LF_UI_CURSOR_CROSSHAIR` | `UInt32` | `10` |
| `LF_UI_CURSOR_DEFAULT` | `UInt32` | `2` |
| `LF_UI_CURSOR_EW_RESIZE` | `UInt32` | `31` |
| `LF_UI_CURSOR_E_RESIZE` | `UInt32` | `24` |
| `LF_UI_CURSOR_GRAB` | `UInt32` | `18` |
| `LF_UI_CURSOR_GRABBING` | `UInt32` | `19` |
| `LF_UI_CURSOR_HELP` | `UInt32` | `5` |
| `LF_UI_CURSOR_INHERIT` | `UInt32` | `0` |
| `LF_UI_CURSOR_MOVE` | `UInt32` | `15` |
| `LF_UI_CURSOR_NESW_RESIZE` | `UInt32` | `33` |
| `LF_UI_CURSOR_NE_RESIZE` | `UInt32` | `27` |
| `LF_UI_CURSOR_NONE` | `UInt32` | `3` |
| `LF_UI_CURSOR_NOT_ALLOWED` | `UInt32` | `17` |
| `LF_UI_CURSOR_NO_DROP` | `UInt32` | `16` |
| `LF_UI_CURSOR_NS_RESIZE` | `UInt32` | `32` |
| `LF_UI_CURSOR_NWSE_RESIZE` | `UInt32` | `34` |
| `LF_UI_CURSOR_NW_RESIZE` | `UInt32` | `28` |
| `LF_UI_CURSOR_N_RESIZE` | `UInt32` | `23` |
| `LF_UI_CURSOR_POINTER` | `UInt32` | `6` |
| `LF_UI_CURSOR_PROGRESS` | `UInt32` | `7` |
| `LF_UI_CURSOR_ROW_RESIZE` | `UInt32` | `22` |
| `LF_UI_CURSOR_SE_RESIZE` | `UInt32` | `29` |
| `LF_UI_CURSOR_SW_RESIZE` | `UInt32` | `30` |
| `LF_UI_CURSOR_S_RESIZE` | `UInt32` | `25` |
| `LF_UI_CURSOR_TEXT` | `UInt32` | `11` |
| `LF_UI_CURSOR_VERTICAL_TEXT` | `UInt32` | `12` |
| `LF_UI_CURSOR_WAIT` | `UInt32` | `8` |
| `LF_UI_CURSOR_W_RESIZE` | `UInt32` | `26` |
| `LF_UI_CURSOR_ZOOM_IN` | `UInt32` | `35` |
| `LF_UI_CURSOR_ZOOM_OUT` | `UInt32` | `36` |
| `LF_UI_CYCLE` | `UInt32` | `23` |
| `LF_UI_DEPTH_LIMIT` | `UInt32` | `5` |
| `LF_UI_DIRECTION_COLUMN` | `UInt32` | `2` |
| `LF_UI_DIRECTION_COLUMN_REVERSE` | `UInt32` | `3` |
| `LF_UI_DIRECTION_ROW` | `UInt32` | `0` |
| `LF_UI_DIRECTION_ROW_REVERSE` | `UInt32` | `1` |
| `LF_UI_DISPLAY_BLOCK` | `UInt32` | `1` |
| `LF_UI_DISPLAY_CONTENTS` | `UInt32` | `19` |
| `LF_UI_DISPLAY_FLEX` | `UInt32` | `0` |
| `LF_UI_DISPLAY_FLOW_ROOT` | `UInt32` | `3` |
| `LF_UI_DISPLAY_GRID` | `UInt32` | `17` |
| `LF_UI_DISPLAY_INLINE` | `UInt32` | `4` |
| `LF_UI_DISPLAY_INLINE_BLOCK` | `UInt32` | `5` |
| `LF_UI_DISPLAY_INLINE_FLEX` | `UInt32` | `6` |
| `LF_UI_DISPLAY_INLINE_GRID` | `UInt32` | `18` |
| `LF_UI_DISPLAY_INLINE_MATH` | `UInt32` | `21` |
| `LF_UI_DISPLAY_INLINE_TABLE` | `UInt32` | `8` |
| `LF_UI_DISPLAY_MATH` | `UInt32` | `20` |
| `LF_UI_DISPLAY_NONE` | `UInt32` | `2` |
| `LF_UI_DISPLAY_TABLE` | `UInt32` | `7` |
| `LF_UI_DISPLAY_TABLE_CAPTION` | `UInt32` | `14` |
| `LF_UI_DISPLAY_TABLE_CELL` | `UInt32` | `13` |
| `LF_UI_DISPLAY_TABLE_COLUMN` | `UInt32` | `15` |
| `LF_UI_DISPLAY_TABLE_COLUMN_GROUP` | `UInt32` | `16` |
| `LF_UI_DISPLAY_TABLE_FOOTER_GROUP` | `UInt32` | `11` |
| `LF_UI_DISPLAY_TABLE_HEADER_GROUP` | `UInt32` | `10` |
| `LF_UI_DISPLAY_TABLE_ROW` | `UInt32` | `12` |
| `LF_UI_DISPLAY_TABLE_ROW_GROUP` | `UInt32` | `9` |
| `LF_UI_DOCUMENT_ABI_VERSION` | `UInt32` | `49` |
| `LF_UI_DOCUMENT_EPOCH_EXHAUSTED` | `UInt32` | `14` |
| `LF_UI_DOCUMENT_MAX_NODES` | `UInt32` | `1048576` |
| `LF_UI_DOCUMENT_POISONED` | `UInt32` | `25` |
| `LF_UI_EVENT_CLICK` | `UInt32` | `8` |
| `LF_UI_EVENT_DOWN` | `UInt32` | `3` |
| `LF_UI_EVENT_ENTER` | `UInt32` | `1` |
| `LF_UI_EVENT_FOCUS_IN` | `UInt32` | `10` |
| `LF_UI_EVENT_FOCUS_OUT` | `UInt32` | `9` |
| `LF_UI_EVENT_LEAVE` | `UInt32` | `2` |
| `LF_UI_EVENT_MOVE` | `UInt32` | `5` |
| `LF_UI_EVENT_PRESS` | `UInt32` | `6` |
| `LF_UI_EVENT_RELEASE` | `UInt32` | `7` |
| `LF_UI_EVENT_TARGET_REMOVED` | `UInt32` | `1` |
| `LF_UI_EVENT_UP` | `UInt32` | `4` |
| `LF_UI_EXTRA_MATH` | `UInt32` | `1` |
| `LF_UI_EXTRA_MULTICOL` | `UInt32` | `2` |
| `LF_UI_FIELD_ALIGN_CONTENT` | `UInt32` | `64` |
| `LF_UI_FIELD_ALIGN_ITEMS` | `UInt32` | `16` |
| `LF_UI_FIELD_ALIGN_SELF` | `UInt32` | `32` |
| `LF_UI_FIELD_ALL` | `UInt32` | `4294967295` |
| `LF_UI_FIELD_ASPECT_RATIO` | `UInt32` | `16384` |
| `LF_UI_FIELD_BASIS` | `UInt32` | `32768` |
| `LF_UI_FIELD_BORDER` | `UInt32` | `134217728` |
| `LF_UI_FIELD_BORDER_RGBA` | `UInt32` | `536870912` |
| `LF_UI_FIELD_BOX_SIZING` | `UInt32` | `512` |
| `LF_UI_FIELD_COLUMN_GAP` | `UInt32` | `8388608` |
| `LF_UI_FIELD_CONTENT` | `UInt32` | `268435456` |
| `LF_UI_FIELD_DIRECTION` | `UInt32` | `2` |
| `LF_UI_FIELD_DISPLAY` | `UInt32` | `1` |
| `LF_UI_FIELD_GROW` | `UInt32` | `4096` |
| `LF_UI_FIELD_HEIGHT` | `UInt32` | `131072` |
| `LF_UI_FIELD_INSET` | `UInt32` | `67108864` |
| `LF_UI_FIELD_JUSTIFY_CONTENT` | `UInt32` | `8` |
| `LF_UI_FIELD_MARGIN` | `UInt32` | `33554432` |
| `LF_UI_FIELD_MAX_HEIGHT` | `UInt32` | `2097152` |
| `LF_UI_FIELD_MAX_WIDTH` | `UInt32` | `1048576` |
| `LF_UI_FIELD_MIN_HEIGHT` | `UInt32` | `524288` |
| `LF_UI_FIELD_MIN_WIDTH` | `UInt32` | `262144` |
| `LF_UI_FIELD_ORDER` | `UInt32` | `1024` |
| `LF_UI_FIELD_OVERFLOW` | `UInt32` | `256` |
| `LF_UI_FIELD_PADDING` | `UInt32` | `16777216` |
| `LF_UI_FIELD_POSITION` | `UInt32` | `128` |
| `LF_UI_FIELD_RADII` | `UInt32` | `1073741824` |
| `LF_UI_FIELD_RGBA` | `UInt32` | `2048` |
| `LF_UI_FIELD_ROW_GAP` | `UInt32` | `4194304` |
| `LF_UI_FIELD_SHRINK` | `UInt32` | `8192` |
| `LF_UI_FIELD_TEXT_RGBA` | `UInt32` | `2147483648` |
| `LF_UI_FIELD_WIDTH` | `UInt32` | `65536` |
| `LF_UI_FIELD_WRAP` | `UInt32` | `4` |
| `LF_UI_FLEX_LINE_COUNT_SHIFT` | `UInt32` | `16` |
| `LF_UI_FLOAT_LEFT` | `UInt32` | `1` |
| `LF_UI_FLOAT_NONE` | `UInt32` | `0` |
| `LF_UI_FLOAT_RIGHT` | `UInt32` | `2` |
| `LF_UI_FOCUS_FOCUSABLE` | `UInt32` | `1` |
| `LF_UI_FOCUS_NONE` | `UInt32` | `0` |
| `LF_UI_FONT_IN_USE` | `UInt32` | `37` |
| `LF_UI_FONT_KERNING_AUTO` | `UInt32` | `0` |
| `LF_UI_FONT_KERNING_NONE` | `UInt32` | `2` |
| `LF_UI_FONT_KERNING_NORMAL` | `UInt32` | `1` |
| `LF_UI_GENERATION_EXHAUSTED` | `UInt32` | `24` |
| `LF_UI_GEOMETRY_LIMIT` | `UInt32` | `6` |
| `LF_UI_GRID_FLOW_COLUMN` | `UInt32` | `1` |
| `LF_UI_GRID_FLOW_DENSE` | `UInt32` | `2` |
| `LF_UI_GRID_FLOW_ROW` | `UInt32` | `0` |
| `LF_UI_GRID_LINE_AUTO` | `UInt32` | `0` |
| `LF_UI_GRID_LINE_LINE` | `UInt32` | `1` |
| `LF_UI_GRID_LINE_SPAN` | `UInt32` | `2` |
| `LF_UI_INITIAL_LETTER_SINK_SHIFT` | `UInt32` | `24` |
| `LF_UI_INITIAL_LETTER_SIZE_SHIFT` | `UInt32` | `8` |
| `LF_UI_INVALID_ANCHOR` | `UInt32` | `21` |
| `LF_UI_INVALID_ARGUMENT` | `UInt32` | `1` |
| `LF_UI_INVALID_COUNT` | `UInt32` | `2` |
| `LF_UI_INVALID_FONT` | `UInt32` | `32` |
| `LF_UI_INVALID_MEASUREMENT` | `UInt32` | `30` |
| `LF_UI_INVALID_NODE` | `UInt32` | `4` |
| `LF_UI_INVALID_PARENT` | `UInt32` | `20` |
| `LF_UI_INVALID_REFERENCE` | `UInt32` | `17` |
| `LF_UI_INVALID_TEXT` | `UInt32` | `33` |
| `LF_UI_INVALID_TEXT_STYLE` | `UInt32` | `34` |
| `LF_UI_INVALID_TREE` | `UInt32` | `3` |
| `LF_UI_JUSTIFY_BASELINE` | `UInt32` | `7` |
| `LF_UI_JUSTIFY_CENTER` | `UInt32` | `2` |
| `LF_UI_JUSTIFY_FLEX_END` | `UInt32` | `1` |
| `LF_UI_JUSTIFY_FLEX_START` | `UInt32` | `0` |
| `LF_UI_JUSTIFY_LAST_BASELINE` | `UInt32` | `8` |
| `LF_UI_JUSTIFY_SELF_AUTO` | `UInt32` | `0` |
| `LF_UI_JUSTIFY_SELF_BASELINE` | `UInt32` | `6` |
| `LF_UI_JUSTIFY_SELF_CENTER` | `UInt32` | `5` |
| `LF_UI_JUSTIFY_SELF_END` | `UInt32` | `4` |
| `LF_UI_JUSTIFY_SELF_LAST_BASELINE` | `UInt32` | `7` |
| `LF_UI_JUSTIFY_SELF_NORMAL` | `UInt32` | `1` |
| `LF_UI_JUSTIFY_SELF_SAFE` | `UInt32` | `256` |
| `LF_UI_JUSTIFY_SELF_START` | `UInt32` | `3` |
| `LF_UI_JUSTIFY_SELF_STRETCH` | `UInt32` | `2` |
| `LF_UI_JUSTIFY_SPACE_AROUND` | `UInt32` | `4` |
| `LF_UI_JUSTIFY_SPACE_BETWEEN` | `UInt32` | `3` |
| `LF_UI_JUSTIFY_SPACE_EVENLY` | `UInt32` | `5` |
| `LF_UI_JUSTIFY_STRETCH` | `UInt32` | `6` |
| `LF_UI_KEY_BLUR` | `UInt32` | `7` |
| `LF_UI_KEY_DOWN` | `UInt32` | `1` |
| `LF_UI_KEY_EVENT_FOCUS_IN` | `UInt32` | `2` |
| `LF_UI_KEY_EVENT_FOCUS_OUT` | `UInt32` | `1` |
| `LF_UI_KEY_EVENT_FOCUS_VISIBLE` | `UInt32` | `2` |
| `LF_UI_KEY_EVENT_KEY_DOWN` | `UInt32` | `3` |
| `LF_UI_KEY_EVENT_KEY_UP` | `UInt32` | `4` |
| `LF_UI_KEY_EVENT_REPEAT` | `UInt32` | `1` |
| `LF_UI_KEY_EVENT_TARGET_REMOVED` | `UInt32` | `4` |
| `LF_UI_KEY_EVENT_TEXT` | `UInt32` | `5` |
| `LF_UI_KEY_FOCUS_NEXT` | `UInt32` | `4` |
| `LF_UI_KEY_FOCUS_NODE` | `UInt32` | `6` |
| `LF_UI_KEY_FOCUS_PREVIOUS` | `UInt32` | `5` |
| `LF_UI_KEY_INPUT_FOCUS_VISIBLE` | `UInt32` | `2` |
| `LF_UI_KEY_INPUT_REPEAT` | `UInt32` | `1` |
| `LF_UI_KEY_TEXT` | `UInt32` | `3` |
| `LF_UI_KEY_UP` | `UInt32` | `2` |
| `LF_UI_LENGTH_AUTO` | `UInt32` | `0` |
| `LF_UI_LENGTH_CALC` | `UInt32` | `7` |
| `LF_UI_LENGTH_FIT_CONTENT` | `UInt32` | `5` |
| `LF_UI_LENGTH_MAX_CONTENT` | `UInt32` | `4` |
| `LF_UI_LENGTH_MIN_CONTENT` | `UInt32` | `3` |
| `LF_UI_LENGTH_PERCENT` | `UInt32` | `2` |
| `LF_UI_LENGTH_POINTS` | `UInt32` | `1` |
| `LF_UI_LENGTH_STRETCH` | `UInt32` | `6` |
| `LF_UI_LINE_HEIGHT_LENGTH` | `UInt32` | `2` |
| `LF_UI_LINE_HEIGHT_NORMAL` | `UInt32` | `0` |
| `LF_UI_LINE_HEIGHT_NUMBER` | `UInt32` | `1` |
| `LF_UI_MALFORMED_INPUT` | `UInt32` | `26` |
| `LF_UI_MALFORMED_OPERATION` | `UInt32` | `11` |
| `LF_UI_MALFORMED_REQUEST` | `UInt32` | `35` |
| `LF_UI_MARGIN_TRIM_BLOCK_END` | `UInt32` | `4` |
| `LF_UI_MARGIN_TRIM_BLOCK_START` | `UInt32` | `1` |
| `LF_UI_MARGIN_TRIM_INLINE_END` | `UInt32` | `2` |
| `LF_UI_MARGIN_TRIM_INLINE_START` | `UInt32` | `8` |
| `LF_UI_MATH_BAR` | `UInt32` | `15` |
| `LF_UI_MATH_FLAG_ACCENT` | `UInt32` | `4` |
| `LF_UI_MATH_FLAG_ACCENT_UNDER` | `UInt32` | `8` |
| `LF_UI_MATH_FLAG_AUTO_DEPTH` | `UInt32` | `512` |
| `LF_UI_MATH_FLAG_AUTO_HEIGHT` | `UInt32` | `256` |
| `LF_UI_MATH_FLAG_AUTO_WIDTH` | `UInt32` | `128` |
| `LF_UI_MATH_FLAG_CENTER` | `UInt32` | `1024` |
| `LF_UI_MATH_FLAG_LARGEOP_BASE` | `UInt32` | `2` |
| `LF_UI_MATH_FLAG_OVER_LIMIT` | `UInt32` | `32` |
| `LF_UI_MATH_FLAG_STACK` | `UInt32` | `1` |
| `LF_UI_MATH_FLAG_TOP_ACCENT` | `UInt32` | `64` |
| `LF_UI_MATH_FLAG_UNDER_LIMIT` | `UInt32` | `16` |
| `LF_UI_MATH_FRACTION` | `UInt32` | `3` |
| `LF_UI_MATH_OVER` | `UInt32` | `8` |
| `LF_UI_MATH_PADDED` | `UInt32` | `13` |
| `LF_UI_MATH_ROOT` | `UInt32` | `11` |
| `LF_UI_MATH_ROW` | `UInt32` | `1` |
| `LF_UI_MATH_SPACE` | `UInt32` | `12` |
| `LF_UI_MATH_SQRT` | `UInt32` | `10` |
| `LF_UI_MATH_SUB` | `UInt32` | `4` |
| `LF_UI_MATH_SUBSUP` | `UInt32` | `6` |
| `LF_UI_MATH_SUP` | `UInt32` | `5` |
| `LF_UI_MATH_SURD` | `UInt32` | `16` |
| `LF_UI_MATH_TABLE` | `UInt32` | `14` |
| `LF_UI_MATH_TOKEN` | `UInt32` | `2` |
| `LF_UI_MATH_UNDER` | `UInt32` | `7` |
| `LF_UI_MATH_UNDEROVER` | `UInt32` | `9` |
| `LF_UI_MAX_COORDINATE` | `Float` | `1000000000.0` |
| `LF_UI_MAX_DEPTH` | `UInt32` | `128` |
| `LF_UI_MAX_GRID_LINE` | `Int32` | `10000000` |
| `LF_UI_MAX_KERN_PAIRS` | `UInt32` | `4194304` |
| `LF_UI_MAX_KEY_INPUTS` | `UInt32` | `10000` |
| `LF_UI_MAX_NODES` | `UInt32` | `10000` |
| `LF_UI_MAX_OPERATIONS` | `UInt32` | `10000` |
| `LF_UI_MAX_POINTERS` | `UInt32` | `16` |
| `LF_UI_MAX_POINTER_INPUTS` | `UInt32` | `10000` |
| `LF_UI_MAX_TEXT_BYTES` | `UInt32` | `16777216` |
| `LF_UI_MEASUREMENT_FAILED` | `UInt32` | `29` |
| `LF_UI_MEASURE_AT_MOST` | `UInt32` | `2` |
| `LF_UI_MEASURE_EXACTLY` | `UInt32` | `1` |
| `LF_UI_MEASURE_MIN_CONTENT` | `UInt32` | `3` |
| `LF_UI_MEASURE_UNDEFINED` | `UInt32` | `0` |
| `LF_UI_MULTICOL_AVOID_BREAK_INSIDE` | `UInt32` | `4` |
| `LF_UI_MULTICOL_BREAK_AFTER` | `UInt32` | `16` |
| `LF_UI_MULTICOL_BREAK_BEFORE` | `UInt32` | `8` |
| `LF_UI_MULTICOL_FILL_AUTO` | `UInt32` | `1` |
| `LF_UI_MULTICOL_MAX_COUNT` | `UInt32` | `65535` |
| `LF_UI_MULTICOL_SPAN_ALL` | `UInt32` | `2` |
| `LF_UI_NODE_LIMIT` | `UInt32` | `15` |
| `LF_UI_NOT_FOCUSABLE` | `UInt32` | `36` |
| `LF_UI_NO_OPERATION` | `UInt32` | `4294967295` |
| `LF_UI_OK` | `UInt32` | `0` |
| `LF_UI_OP_INSERT` | `UInt32` | `1` |
| `LF_UI_OP_MOVE` | `UInt32` | `3` |
| `LF_UI_OP_PATCH` | `UInt32` | `2` |
| `LF_UI_OP_REMOVE_SUBTREE` | `UInt32` | `4` |
| `LF_UI_OVERFLOW_AUTO` | `UInt32` | `3` |
| `LF_UI_OVERFLOW_CLIP` | `UInt32` | `4` |
| `LF_UI_OVERFLOW_HIDDEN` | `UInt32` | `1` |
| `LF_UI_OVERFLOW_SCROLL` | `UInt32` | `2` |
| `LF_UI_OVERFLOW_VISIBLE` | `UInt32` | `0` |
| `LF_UI_OVERFLOW_Y_SHIFT` | `UInt32` | `8` |
| `LF_UI_PAINT_BORDER` | `UInt32` | `2` |
| `LF_UI_PAINT_COLUMN_RULE` | `UInt32` | `10` |
| `LF_UI_PAINT_CONTENT` | `UInt32` | `4` |
| `LF_UI_PAINT_FILL` | `UInt32` | `1` |
| `LF_UI_PAINT_FLAG_OUTLINE` | `UInt32` | `1` |
| `LF_UI_PAINT_FLAG_STACKING_CONTEXT` | `UInt32` | `2` |
| `LF_UI_PAINT_OUTLINE` | `UInt32` | `9` |
| `LF_UI_PAINT_POP_CLIP` | `UInt32` | `6` |
| `LF_UI_PAINT_POP_TRANSFORM` | `UInt32` | `8` |
| `LF_UI_PAINT_PUSH_CLIP` | `UInt32` | `5` |
| `LF_UI_PAINT_PUSH_TRANSFORM` | `UInt32` | `7` |
| `LF_UI_PAINT_TEXT` | `UInt32` | `3` |
| `LF_UI_PANIC` | `UInt32` | `8` |
| `LF_UI_POINTER_DOWN` | `UInt32` | `2` |
| `LF_UI_POINTER_EDITABLE` | `UInt32` | `1` |
| `LF_UI_POINTER_LEAVE` | `UInt32` | `4` |
| `LF_UI_POINTER_LIMIT` | `UInt32` | `27` |
| `LF_UI_POINTER_MOVE` | `UInt32` | `1` |
| `LF_UI_POINTER_NONE` | `UInt32` | `2` |
| `LF_UI_POINTER_SEQUENCE` | `UInt32` | `28` |
| `LF_UI_POINTER_UP` | `UInt32` | `3` |
| `LF_UI_POSITION_ABSOLUTE` | `UInt32` | `1` |
| `LF_UI_POSITION_FIXED` | `UInt32` | `3` |
| `LF_UI_POSITION_RELATIVE` | `UInt32` | `0` |
| `LF_UI_POSITION_STATIC` | `UInt32` | `2` |
| `LF_UI_POSITION_STICKY` | `UInt32` | `4` |
| `LF_UI_REENTRANT_CALL` | `UInt32` | `31` |
| `LF_UI_REF_EXISTING` | `UInt32` | `1` |
| `LF_UI_REF_INSERTED` | `UInt32` | `2` |
| `LF_UI_REF_NONE` | `UInt32` | `0` |
| `LF_UI_REVISION_EXHAUSTED` | `UInt32` | `13` |
| `LF_UI_ROLE_BUTTON` | `UInt32` | `1` |
| `LF_UI_ROLE_CHECKBOX` | `UInt32` | `2` |
| `LF_UI_ROLE_DIALOG` | `UInt32` | `13` |
| `LF_UI_ROLE_GROUP` | `UInt32` | `12` |
| `LF_UI_ROLE_HEADING` | `UInt32` | `8` |
| `LF_UI_ROLE_IMAGE` | `UInt32` | `9` |
| `LF_UI_ROLE_LINK` | `UInt32` | `5` |
| `LF_UI_ROLE_LIST` | `UInt32` | `10` |
| `LF_UI_ROLE_LIST_ITEM` | `UInt32` | `11` |
| `LF_UI_ROLE_MENU` | `UInt32` | `19` |
| `LF_UI_ROLE_MENU_ITEM` | `UInt32` | `20` |
| `LF_UI_ROLE_NONE` | `UInt32` | `0` |
| `LF_UI_ROLE_PROGRESS_BAR` | `UInt32` | `15` |
| `LF_UI_ROLE_RADIO` | `UInt32` | `3` |
| `LF_UI_ROLE_SCROLL_AREA` | `UInt32` | `21` |
| `LF_UI_ROLE_SLIDER` | `UInt32` | `14` |
| `LF_UI_ROLE_SWITCH` | `UInt32` | `4` |
| `LF_UI_ROLE_TAB` | `UInt32` | `16` |
| `LF_UI_ROLE_TAB_LIST` | `UInt32` | `17` |
| `LF_UI_ROLE_TAB_PANEL` | `UInt32` | `18` |
| `LF_UI_ROLE_TEXT` | `UInt32` | `6` |
| `LF_UI_ROLE_TEXT_FIELD` | `UInt32` | `7` |
| `LF_UI_ROOT` | `UInt32` | `4294967295` |
| `LF_UI_ROOT_OPERATION` | `UInt32` | `22` |
| `LF_UI_ROW` | `UInt32` | `0` |
| `LF_UI_RULE_DASHED` | `UInt32` | `3` |
| `LF_UI_RULE_DOTTED` | `UInt32` | `2` |
| `LF_UI_RULE_DOUBLE` | `UInt32` | `5` |
| `LF_UI_RULE_GROOVE` | `UInt32` | `6` |
| `LF_UI_RULE_HIDDEN` | `UInt32` | `1` |
| `LF_UI_RULE_INSET` | `UInt32` | `8` |
| `LF_UI_RULE_NONE` | `UInt32` | `0` |
| `LF_UI_RULE_OUTSET` | `UInt32` | `9` |
| `LF_UI_RULE_RIDGE` | `UInt32` | `7` |
| `LF_UI_RULE_SOLID` | `UInt32` | `4` |
| `LF_UI_SCENE_INSERT` | `UInt32` | `1` |
| `LF_UI_SCENE_MOVE` | `UInt32` | `3` |
| `LF_UI_SCENE_REMOVE` | `UInt32` | `2` |
| `LF_UI_SCENE_UPDATE` | `UInt32` | `4` |
| `LF_UI_SEMANTIC_ALL` | `UInt32` | `15` |
| `LF_UI_SEMANTIC_FOCUS` | `UInt32` | `1` |
| `LF_UI_SEMANTIC_LABEL` | `UInt32` | `4` |
| `LF_UI_SEMANTIC_POINTER` | `UInt32` | `8` |
| `LF_UI_SEMANTIC_ROLE` | `UInt32` | `2` |
| `LF_UI_STALE_ID` | `UInt32` | `19` |
| `LF_UI_STALE_REVISION` | `UInt32` | `12` |
| `LF_UI_STATE_FOCUSED` | `UInt32` | `4` |
| `LF_UI_STATE_FOCUS_VISIBLE` | `UInt32` | `8` |
| `LF_UI_STATE_FOCUS_WITHIN` | `UInt32` | `16` |
| `LF_UI_STATE_HOVERED` | `UInt32` | `1` |
| `LF_UI_STATE_PRESSED` | `UInt32` | `2` |
| `LF_UI_TABLE_LAYOUT_AUTO` | `UInt32` | `0` |
| `LF_UI_TABLE_LAYOUT_FIXED` | `UInt32` | `1` |
| `LF_UI_TABLE_TRACK_COLLAPSED` | `UInt32` | `256` |
| `LF_UI_TEXT_ABI_VERSION` | `UInt32` | `2` |
| `LF_UI_TEXT_ALIGN_CENTER` | `UInt32` | `2` |
| `LF_UI_TEXT_ALIGN_END` | `UInt32` | `1` |
| `LF_UI_TEXT_ALIGN_JUSTIFY` | `UInt32` | `3` |
| `LF_UI_TEXT_ALIGN_LAST_AUTO` | `UInt32` | `0` |
| `LF_UI_TEXT_ALIGN_LAST_CENTER` | `UInt32` | `3` |
| `LF_UI_TEXT_ALIGN_LAST_END` | `UInt32` | `2` |
| `LF_UI_TEXT_ALIGN_LAST_JUSTIFY` | `UInt32` | `4` |
| `LF_UI_TEXT_ALIGN_LAST_SHIFT` | `UInt32` | `8` |
| `LF_UI_TEXT_ALIGN_LAST_START` | `UInt32` | `1` |
| `LF_UI_TEXT_ALIGN_START` | `UInt32` | `0` |
| `LF_UI_TEXT_DIRECTION_LTR` | `UInt32` | `0` |
| `LF_UI_TEXT_DIRECTION_RTL` | `UInt32` | `1` |
| `LF_UI_TEXT_FLAGS_OVERFLOW_WRAP_ANYWHERE` | `UInt32` | `2` |
| `LF_UI_TEXT_FLAGS_OVERFLOW_WRAP_BREAK_WORD` | `UInt32` | `1` |
| `LF_UI_TEXT_FLAGS_UNICODE_BIDI_BIDI_OVERRIDE` | `UInt32` | `48` |
| `LF_UI_TEXT_FLAGS_UNICODE_BIDI_EMBED` | `UInt32` | `16` |
| `LF_UI_TEXT_FLAGS_UNICODE_BIDI_ISOLATE` | `UInt32` | `32` |
| `LF_UI_TEXT_FLAGS_UNICODE_BIDI_ISOLATE_OVERRIDE` | `UInt32` | `64` |
| `LF_UI_TEXT_FLAGS_UNICODE_BIDI_PLAINTEXT` | `UInt32` | `80` |
| `LF_UI_TEXT_FLAGS_WORD_BREAK_BREAK_ALL` | `UInt32` | `4` |
| `LF_UI_TEXT_FLAGS_WORD_BREAK_BREAK_WORD` | `UInt32` | `12` |
| `LF_UI_TEXT_FLAGS_WORD_BREAK_KEEP_ALL` | `UInt32` | `8` |
| `LF_UI_TREE_LABEL` | `UInt32` | `2` |
| `LF_UI_TREE_TEXT` | `UInt32` | `1` |
| `LF_UI_USER_SELECT_ALL` | `UInt32` | `3` |
| `LF_UI_USER_SELECT_AUTO` | `UInt32` | `0` |
| `LF_UI_USER_SELECT_CONTAIN` | `UInt32` | `4` |
| `LF_UI_USER_SELECT_NONE` | `UInt32` | `1` |
| `LF_UI_USER_SELECT_TEXT` | `UInt32` | `2` |
| `LF_UI_VERTICAL_ALIGN_BASELINE` | `UInt32` | `0` |
| `LF_UI_VERTICAL_ALIGN_BOTTOM` | `UInt32` | `7` |
| `LF_UI_VERTICAL_ALIGN_LENGTH` | `UInt32` | `8` |
| `LF_UI_VERTICAL_ALIGN_MIDDLE` | `UInt32` | `5` |
| `LF_UI_VERTICAL_ALIGN_PERCENT` | `UInt32` | `9` |
| `LF_UI_VERTICAL_ALIGN_SUB` | `UInt32` | `1` |
| `LF_UI_VERTICAL_ALIGN_SUPER` | `UInt32` | `2` |
| `LF_UI_VERTICAL_ALIGN_TEXT_BOTTOM` | `UInt32` | `4` |
| `LF_UI_VERTICAL_ALIGN_TEXT_TOP` | `UInt32` | `3` |
| `LF_UI_VERTICAL_ALIGN_TOP` | `UInt32` | `6` |
| `LF_UI_WHITE_SPACE_BREAK_SPACES` | `UInt32` | `5` |
| `LF_UI_WHITE_SPACE_NORMAL` | `UInt32` | `0` |
| `LF_UI_WHITE_SPACE_NOWRAP` | `UInt32` | `1` |
| `LF_UI_WHITE_SPACE_PRE` | `UInt32` | `2` |
| `LF_UI_WHITE_SPACE_PRE_LINE` | `UInt32` | `4` |
| `LF_UI_WHITE_SPACE_PRE_WRAP` | `UInt32` | `3` |
| `LF_UI_WORK_LIMIT` | `UInt32` | `16` |
| `LF_UI_WRAP_BALANCE` | `UInt32` | `3` |
| `LF_UI_WRAP_NO_WRAP` | `UInt32` | `0` |
| `LF_UI_WRAP_WRAP` | `UInt32` | `1` |
| `LF_UI_WRAP_WRAP_REVERSE` | `UInt32` | `2` |
| `LF_UI_WRITING_MODE_HORIZONTAL_TB` | `UInt32` | `0` |
| `LF_UI_WRITING_MODE_SIDEWAYS_LR` | `UInt32` | `4` |
| `LF_UI_WRITING_MODE_SIDEWAYS_RL` | `UInt32` | `3` |
| `LF_UI_WRITING_MODE_VERTICAL_LR` | `UInt32` | `2` |
| `LF_UI_WRITING_MODE_VERTICAL_RL` | `UInt32` | `1` |
| `LF_UI_WRONG_DOCUMENT` | `UInt32` | `18` |
| `LF_UI_Z_INDEX_AUTO` | `UInt32` | `0` |
| `LF_UI_Z_INDEX_INTEGER` | `UInt32` | `1` |

## Not bound

What `frog bind` could not bind yet, and why:

- lf_ui_access_info: a struct no bound function takes or returns by value
- lf_ui_access_node: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_batch_result: its field 'error_node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_box: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- uint32_t lf_ui_context_layout_batch(lf_ui_context *, const lf_ui_node *, uint32_t, lf_ui_rect *, uint32_t, uint32_t *): lf_ui_node passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lf_ui_corners: a struct no bound function takes or returns by value
- lf_ui_cursor: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- uint32_t lf_ui_document_apply(lf_ui_document *, uint64_t, const lf_ui_op *, uint32_t, const uint8_t *, uint32_t, lf_ui_node_id *, uint32_t, lf_ui_scene_command *, uint32_t, lf_ui_measure_fn, void *, lf_ui_batch_result *): lf_ui_op passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_cursor_at(lf_ui_document *, const lf_ui_point *, uint32_t, lf_ui_cursor *, uint32_t, lf_ui_pointer_result *): lf_ui_point passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_focused(lf_ui_document *, lf_ui_node_id *, uint32_t *): lf_ui_node_id passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_hit_test(lf_ui_document *, const lf_ui_point *, uint32_t, lf_ui_node_id *, uint32_t, lf_ui_pointer_result *): lf_ui_point passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_key_events(lf_ui_document *, const lf_ui_key_input *, uint32_t, lf_ui_key_event *, uint32_t, lf_ui_node_id *, uint32_t, lf_ui_pointer_result *): lf_ui_key_input passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_node_states(lf_ui_document *, const lf_ui_node_id *, uint32_t, uint32_t *, uint32_t, lf_ui_pointer_result *): lf_ui_node_id passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_pointer_events(lf_ui_document *, const lf_ui_pointer_input *, uint32_t, lf_ui_pointer_event *, uint32_t, lf_ui_node_id *, uint32_t, lf_ui_pointer_result *): lf_ui_pointer_input passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_accessibility(lf_ui_document *, lf_ui_access_node *, uint32_t, uint8_t *, uint32_t, lf_ui_access_info *): lf_ui_access_node passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_boxes(lf_ui_document *, const lf_ui_node_id *, uint32_t, lf_ui_box *, uint32_t, lf_ui_pointer_result *): lf_ui_node_id passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_paint(lf_ui_document *, lf_ui_paint_command *, uint32_t, lf_ui_paint_glyph *, uint32_t, lf_ui_paint_info *): lf_ui_paint_command passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_scene(lf_ui_document *, lf_ui_scene_item *, uint32_t, lf_ui_scene_info *): lf_ui_scene_item passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_styles(lf_ui_document *, const lf_ui_node_id *, uint32_t, lf_ui_style *, uint32_t, lf_ui_pointer_result *): lf_ui_node_id passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_read_tree(lf_ui_document *, lf_ui_tree_node *, uint32_t, uint8_t *, uint32_t, lf_ui_tree_info *): lf_ui_tree_node passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_scroll_states(lf_ui_document *, const lf_ui_node_id *, uint32_t, lf_ui_scroll *, uint32_t, lf_ui_pointer_result *): lf_ui_node_id passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_document_set_scroll(lf_ui_document *, const lf_ui_scroll *, uint32_t, lf_ui_scroll *, uint32_t, lf_ui_pointer_result *): lf_ui_scroll passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lf_ui_edge_lengths: its field 'left' is of type 'lf_ui_length', not a number or a bool (a record holds scalars only)
- lf_ui_edges: a struct no bound function takes or returns by value
- lf_ui_font_metrics: a struct no bound function takes or returns by value
- lf_ui_glyph_advance: a struct no bound function takes or returns by value
- lf_ui_grid_line: a struct no bound function takes or returns by value
- lf_ui_kern_pair: a struct no bound function takes or returns by value
- lf_ui_key_event: its field 'target' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_key_input: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- uint32_t lf_ui_layout_batch(const lf_ui_node *, uint32_t, lf_ui_rect *, uint32_t, uint32_t *): lf_ui_node passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lf_ui_length: a struct no bound function takes or returns by value
- lf_ui_math: its field 'params' is of type 'float[14]', not a number or a bool (a record holds scalars only)
- lf_ui_measure_axis: a struct no bound function takes or returns by value
- lf_ui_measure_request: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_multicol: a struct no bound function takes or returns by value
- lf_ui_node: a struct no bound function takes or returns by value
- lf_ui_node_id: a struct no bound function takes or returns by value
- lf_ui_node_ref: its field 'id' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_op: its field 'target' is of type 'lf_ui_node_ref', not a number or a bool (a record holds scalars only)
- lf_ui_paint_command: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_paint_corners: a struct no bound function takes or returns by value
- lf_ui_paint_edges: a struct no bound function takes or returns by value
- lf_ui_paint_glyph: a struct no bound function takes or returns by value
- lf_ui_paint_info: a struct no bound function takes or returns by value
- lf_ui_paint_rect: a struct no bound function takes or returns by value
- lf_ui_point: a struct no bound function takes or returns by value
- lf_ui_pointer_event: its field 'target' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_pointer_input: a struct no bound function takes or returns by value
- lf_ui_pointer_result: a struct no bound function takes or returns by value
- lf_ui_rect: a struct no bound function takes or returns by value
- lf_ui_scene_command: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_scene_info: a struct no bound function takes or returns by value
- lf_ui_scene_item: its field 'id' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_scroll: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
- lf_ui_size: a struct no bound function takes or returns by value
- lf_ui_style: its field 'basis' is of type 'lf_ui_length', not a number or a bool (a record holds scalars only)
- uint32_t lf_ui_text_font_create(uint32_t, const lf_ui_font_metrics *, const lf_ui_glyph_advance *, uint32_t, lf_ui_text_font **): lf_ui_font_metrics passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_text_font_create_kerned(uint32_t, const lf_ui_font_metrics *, const lf_ui_glyph_advance *, uint32_t, const lf_ui_kern_pair *, uint32_t, lf_ui_text_font **): lf_ui_font_metrics passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lf_ui_text_measure(const lf_ui_text_font *, const uint8_t *, uint32_t, const lf_ui_text_style *, const lf_ui_measure_request *, lf_ui_size *): lf_ui_text_style passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lf_ui_text_style: a struct no bound function takes or returns by value
- lf_ui_tree_info: a struct no bound function takes or returns by value
- lf_ui_tree_node: its field 'node' is of type 'lf_ui_node_id', not a number or a bool (a record holds scalars only)
