# The C API: `lilyframe_host_raw`

`host/lilyframe_host_raw.flet` is `include/lilyframe_host.h` as `frog bind` bound it: 37 functions of the library `lilyframe_host`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.host.lilyframe_host_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Rules applied

Where `bind.rules` overrides what `frog bind` would do on its own:

```
param lfh_view_frame host Pointer?
param lfh_view_pointer host Pointer?
param lfh_view_key host Pointer?
param lfh_view_text host Pointer?
param lfh_view_set_color_scheme host Pointer?
```

Froglet cannot pass a struct of function pointers yet: the host's engine calls (glyphs, textures, the clipboard) are NULL, which the library takes as a host that draws no glyph and uploads no picture (src/ffi.rs).

## Functions

### `lfh_abi_version`

```froglet
fun lfh_abi_version(): UInt32
```

### `lfh_inspect_close_window`

```froglet
fun lfh_inspect_close_window(inspector: Pointer?): UInt32
```

The window and what it showed over the document closed; agents stay connected and answered.

### `lfh_inspect_info_file`

```froglet
fun lfh_inspect_info_file(inspector: Pointer?, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

The agent.json written, empty when none was.

### `lfh_inspect_open_window`

```froglet
fun lfh_inspect_open_window(inspector: Pointer?): UInt32
```

### `lfh_inspect_pointer`

```froglet
fun lfh_inspect_pointer(inspector: Pointer?, document: Pointer?, x: Float32, y: Float32, press: UInt32, ref taken: UInt32): UInt32
```

### `lfh_inspect_set_pick`

```froglet
fun lfh_inspect_set_pick(inspector: Pointer?, on_: UInt32): UInt32
```

### `lfh_inspect_stop`

```froglet
fun lfh_inspect_stop(inspector: Pointer?): UInt32
```

### `lfh_inspect_url`

```froglet
fun lfh_inspect_url(inspector: Pointer?, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

ws://127.0.0.1:<port>/inspector?token=...: what an agent connects to (inspector-mcp.py --url).

### `lfh_inspect_window_url`

```froglet
fun lfh_inspect_window_url(inspector: Pointer?, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

The same with &name=window: LILY_INSPECTOR_REMOTE of a froglight --inspector-window started by hand.

### `lfh_memory_govern`

```froglet
fun lfh_memory_govern(): UInt32
```

ABI 3 (added): between two frames, on the budget's thread: the accounts pushed, a pass when one was asked. Nothing wakes the host for it: call it also while no frame is drawn (every 250 ms to 1 s), or the system's memory pressure waits for the next frame.

### `lfh_set_color_scheme`

```froglet
fun lfh_set_color_scheme(scheme: UInt32): UInt32
```

ABI 3: prefers-color-scheme for every page the process compiles or restyles from now on: 0 the system's, 1 light, 2 dark (FrogLight's --color-scheme).

### `lfh_set_device`

```froglet
fun lfh_set_device(platform_: String?, form_factor: String?, touch: UInt32, marks_root: UInt32): UInt32
```

ABI 3 (added): the device pages compiled from now on are shown on (docs/mobile.md): platform android, ios, windows, macos, linux or web, form_factor mobile, tablet or desktop (case ignored; NULL keeps the current one); touch 1 for a finger's pointer (pointer: coarse, hover: none); marks_root 1 for data-platform and data-form-factor on the root.

### `lfh_set_memory_budget`

```froglet
fun lfh_set_memory_budget(budget_mb: UInt64): UInt32
```

ABI 3 (added): the memory budget of the process's pages in MB (frog-memory); 0 turns it off. The first call makes it on the caller's thread, which alone may call lfh_memory_* after (LFH_WRONG_THREAD elsewhere) until it ends (the budget then gone, another thread may make one); past LFH_MAX_MEMORY_BUDGET_MB is LFH_INVALID_ARGUMENT with nothing changed. Going past it never stops a page.

### `lfh_set_safe_area`

```froglet
fun lfh_set_safe_area(top: Float, right: Float, bottom: Float, left: Float): UInt32
```

ABI 3 (added): env(safe-area-inset-*) in CSS px for pages compiled from now on (viewport-fit=cover); negative or non-finite is 0, past 10000 is LFH_INVALID_ARGUMENT with nothing changed.

### `lfh_view_animating`

```froglet
fun lfh_view_animating(view: LfhView, ref wake: Float): UInt32
```

1 while something moves on its own (draw again); *wake (when not NULL): seconds until the next frame wanted (its animations', iframes' and, ABI 3, scripts' timers), < 0 none.

### `lfh_view_clips`

```froglet
fun lfh_view_clips(view: LfhView): Pointer?
```

### `lfh_view_cursor`

```froglet
fun lfh_view_cursor(view: LfhView): UInt32
```

The pointer's look: 0 the arrow, else LF_UI_CURSOR_* (FrogEngine's frog_cursor_css keyword).

### `lfh_view_destroy`

```froglet
fun lfh_view_destroy(view: LfhView): UInt32
```

LFH_OK freed; LFH_BUSY from inside a call on it: freed when that call ends; LFH_WRONG_THREAD: not freed.

### `lfh_view_filter_ops`

```froglet
fun lfh_view_filter_ops(view: LfhView): Pointer?
```

### `lfh_view_filters`

```froglet
fun lfh_view_filters(view: LfhView): Pointer?
```

### `lfh_view_forget_glyphs`

```froglet
fun lfh_view_forget_glyphs(view: LfhView): UInt32
```

H4.4: the view keeps the host's glyphs (asked once a face file, whole size and code point); forgets them when the host's atlas changed (a font given back, a scale changed): they are asked again as drawn.

### `lfh_view_frame`

```froglet
fun lfh_view_frame(view: LfhView, host: Pointer?, x: Float32, y: Float32, w: Float32, h: Float32, scale: Float32, ref item_count: UInt32, ref clip_count: UInt32): UInt32
```

Lays the page out in (x, y, w, h) at `scale` physical pixels per logical one and draws a frame: then lfh_view_items and lfh_view_clips hold item_count items and clip_count clips until the next frame. A site's page has its scripts' turn first: their timers, the new size, their start after the first frame.

### `lfh_view_items`

```froglet
fun lfh_view_items(view: LfhView): Pointer?
```

### `lfh_view_key`

```froglet
fun lfh_view_key(view: LfhView, host: Pointer?, key: Int32, action: Int32, mods: Int32, typed: UInt32, ref taken: UInt32): UInt32
```

A key as GLFW reports it (key code, action 0 release / 1 press / 2 repeat, modifier bits); ABI 3: the character it types when the host knows it (GLFW gives it right after the key; 0 none) and *taken (may be NULL) = 1 when the page's scripts took it: its character, given next by lfh_view_text, is then not typed.

### `lfh_view_matrices`

```froglet
fun lfh_view_matrices(view: LfhView): Pointer?
```

### `lfh_view_open`

```froglet
fun lfh_view_open(abi: UInt32, bundle_path: String?, ref out: LfhView): UInt32
```

Opens a bundle; on LFH_OK writes a view the caller destroys. abi must be LFH_ABI_VERSION.

### `lfh_view_pinch`

```froglet
fun lfh_view_pinch(view: LfhView, ref out: Float32): UInt32
```

H4.5: how much a pinch magnifies the view (LFH_EVENT_PINCH): out[0] the scale (1 when it does not), out[1], out[2] the corner of the part shown, in the window's units before magnification. The host draws the frame's list out[0] larger from its window's corner (the list already moved for it). LFH_INVALID_ARGUMENT when out is NULL. Additive in ABI 3: a host finds it by its export.

### `lfh_view_pointer`

```froglet
fun lfh_view_pointer(view: LfhView, host: Pointer?, kind: UInt32, x: Float32, y: Float32, button: UInt32, notches: Float32, mods: UInt32): UInt32
```

Pointer: kind 1 move, 2 down, 3 up, 4 wheel (notches positive scroll down), 5 pixels; button 0 left, 1 right, 2 middle; ABI 3: mods GLFW's modifier bits (1 shift, 2 control, 4 alt, 8 super). The page's scripts have it first.

### `lfh_view_scroll_y`

```froglet
fun lfh_view_scroll_y(view: LfhView): Float32
```

### `lfh_view_set_color_scheme`

```froglet
fun lfh_view_set_color_scheme(view: LfhView, host: Pointer?, dark: UInt32): UInt32
```

ABI 3: the system's theme changed (dark 1): the page restyled, its scripts told (matchMedia's change events).

### `lfh_view_set_scroll_y`

```froglet
fun lfh_view_set_scroll_y(view: LfhView, y: Float32)
```

### `lfh_view_set_site`

```froglet
fun lfh_view_set_site(view: LfhView, folder: String?, page: String?): UInt32
```

H4.4: the site a bundle's view belongs to, named by its host (never inferred from the bundle): where its iframes find their pages. folder: an absolute local folder that exists (no share, no device path); page: a relative path in it. LFH_INVALID_ARGUMENT otherwise.

### `lfh_view_set_virtual_clock`

```froglet
fun lfh_view_set_virtual_clock(view: LfhView, on_: UInt32): UInt32
```

H4.4: the view's clock for its transitions and animations: on = 1, a frame a 60th of a second whatever the machine's speed (a capture's, a test's); 0, the real time (the default). Another value: LFH_INVALID_ARGUMENT.

### `lfh_view_take_navigation`

```froglet
fun lfh_view_take_navigation(view: LfhView, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

ABI 3: what the page's scripts asked of the host, taken once: *length 0 when nothing; LFH_BUFFER_TOO_SMALL with the length needed (the request kept). A page of its own site to go to (location), its path in the site's folder with its query or fragment, for the host to open with lfh_view_open_site in its place; an address to open outside the app (on the user's gesture or with open-external; only http, https and mailto ever), for the host to hand the system.

### `lfh_view_take_opened`

```froglet
fun lfh_view_take_opened(view: LfhView, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

### `lfh_view_text`

```froglet
fun lfh_view_text(view: LfhView, host: Pointer?, codepoint: UInt32): UInt32
```

### `lfh_view_title`

```froglet
fun lfh_view_title(view: LfhView, ref buffer: List<UInt8>, capacity: UInt32, ref length: UInt32): UInt32
```

ABI 3: the window's title: the page's document.title as a title bar may show it, else an app's name; *length 0 when none.

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `LfhView` | `lfh_view *` | `lfh_view_destroy` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LFH_ABI_MISMATCH` | `UInt32` | `10` |
| `LFH_ABI_VERSION` | `UInt32` | `3` |
| `LFH_ALREADY_SET` | `UInt32` | `13` |
| `LFH_APP_BUTTONS_DRAWN` | `UInt32` | `4` |
| `LFH_APP_OVERLAY` | `UInt32` | `2` |
| `LFH_APP_WINDOW` | `UInt32` | `1` |
| `LFH_BUFFER_TOO_SMALL` | `UInt32` | `2` |
| `LFH_BUSY` | `UInt32` | `11` |
| `LFH_CAPABILITIES_REFUSED` | `UInt32` | `42` |
| `LFH_CORE_FAILED` | `UInt32` | `41` |
| `LFH_EVENT_KEY` | `UInt32` | `2` |
| `LFH_EVENT_PINCH` | `UInt32` | `4` |
| `LFH_EVENT_POINTER` | `UInt32` | `1` |
| `LFH_EVENT_TEXT` | `UInt32` | `3` |
| `LFH_FILTER_BLUR` | `UInt32` | `2` |
| `LFH_FILTER_DROP_SHADOW` | `UInt32` | `3` |
| `LFH_FILTER_MATRIX` | `UInt32` | `1` |
| `LFH_FILTER_TEXT_SHADOW` | `UInt32` | `4` |
| `LFH_FRAME_BACKDROPS` | `UInt32` | `2` |
| `LFH_FRAME_BLENDS` | `UInt32` | `4` |
| `LFH_FRAME_LAYERS` | `UInt32` | `1` |
| `LFH_FRAME_SETTLING` | `UInt32` | `8` |
| `LFH_GLYPH_COLOR` | `UInt32` | `1` |
| `LFH_GLYPH_CORRECTED` | `UInt32` | `4` |
| `LFH_GLYPH_QUARTER_PENS` | `UInt32` | `2` |
| `LFH_GRANT_CLIPBOARD_READ` | `UInt32` | `4` |
| `LFH_GRANT_CLIPBOARD_WRITE` | `UInt32` | `8` |
| `LFH_GRANT_FS` | `UInt32` | `1` |
| `LFH_GRANT_NODE` | `UInt32` | `64` |
| `LFH_GRANT_OPEN_EXTERNAL` | `UInt32` | `32` |
| `LFH_GRANT_PTY` | `UInt32` | `2` |
| `LFH_GRANT_TRUSTED_BYTECODE` | `UInt32` | `16` |
| `LFH_HOST_BLURS_LAYERS` | `UInt32` | `1` |
| `LFH_HOST_RESERVED` | `Int32` | `7` |
| `LFH_INSPECT_MOVING` | `UInt32` | `16` |
| `LFH_INSPECT_NO_INFO` | `UInt32` | `2` |
| `LFH_INSPECT_OPEN_FAILED` | `UInt32` | `4` |
| `LFH_INSPECT_OPEN_WINDOW` | `UInt32` | `4` |
| `LFH_INSPECT_PICKING` | `UInt32` | `8` |
| `LFH_INSPECT_STILL` | `UInt32` | `1` |
| `LFH_INSPECT_WINDOW` | `UInt32` | `1` |
| `LFH_INSPECT_WINDOW_STARTING` | `UInt32` | `2` |
| `LFH_INVALID_ARGUMENT` | `UInt32` | `1` |
| `LFH_ITEM_BACKDROP` | `UInt32` | `7` |
| `LFH_ITEM_GLYPH` | `UInt32` | `3` |
| `LFH_ITEM_IMAGE` | `UInt32` | `2` |
| `LFH_ITEM_LAYER_BEGIN` | `UInt32` | `4` |
| `LFH_ITEM_LAYER_END` | `UInt32` | `5` |
| `LFH_ITEM_LAYER_MASK` | `UInt32` | `6` |
| `LFH_ITEM_RECT` | `UInt32` | `0` |
| `LFH_ITEM_RING` | `UInt32` | `1` |
| `LFH_MAX_EVENTS` | `UInt32` | `4096` |
| `LFH_MAX_MEMORY_BUDGET_MB` | `UInt64` | `1048576` |
| `LFH_OK` | `UInt32` | `0` |
| `LFH_OPEN_FAILED` | `UInt32` | `40` |
| `LFH_PANIC` | `UInt32` | `8` |
| `LFH_POISONED` | `UInt32` | `9` |
| `LFH_SITE_APP` | `UInt32` | `1` |
| `LFH_SITE_OVERLAY` | `UInt32` | `2` |
| `LFH_VARIANT_GRAYSCALE` | `UInt32` | `4` |
| `LFH_VIEW_APP` | `UInt32` | `8` |
| `LFH_VIEW_CAPABILITIES_REFUSED` | `UInt32` | `16` |
| `LFH_VIEW_SCRIPTS` | `UInt32` | `2` |
| `LFH_VIEW_SITE` | `UInt32` | `1` |
| `LFH_VIEW_STARTED` | `UInt32` | `4` |
| `LFH_WINDOW_ACTIVE` | `UInt32` | `2` |
| `LFH_WINDOW_MAXIMIZED` | `UInt32` | `1` |
| `LFH_WINDOW_SCREEN` | `UInt32` | `4` |
| `LFH_WRONG_THREAD` | `UInt32` | `12` |

## Not bound

What `frog bind` could not bind yet, and why:

- lfh_app_info: its field 'titlebar' is of type 'lfh_rect', not a number or a bool (a record holds scalars only)
- lfh_document_reader: its field 'abi_version' is of type 'lfh_core_function', not a number or a bool (a record holds scalars only)
- lfh_draw_item: its field 'rect' is of type 'lfh_rect', not a number or a bool (a record holds scalars only)
- lfh_engine: its field 'font_fallback_runs' is of type 'int32_t (*)(const uint16_t *, int32_t, const char *, const char *, const char *, int32_t, int32_t, int32_t, const char *, int32_t *, uint8_t *, int32_t, int32_t)', not a number or a bool (a record holds scalars only)
- lfh_event: a struct no bound function takes or returns by value
- lfh_filter: a struct no bound function takes or returns by value
- lfh_filter_op: its field 'matrix' is of type 'float[12]', not a number or a bool (a record holds scalars only)
- lfh_frame: its field 'items' is of type 'const lfh_draw_item *', not a number or a bool (a record holds scalars only)
- lfh_frame_info: a struct no bound function takes or returns by value
- lfh_glyph: its field 'uv' is of type 'lfh_rect', not a number or a bool (a record holds scalars only)
- lfh_glyph_variant: its field 'glyph' is of type 'lfh_glyph', not a number or a bool (a record holds scalars only)
- lfh_host: its field 'context' is of type 'void *', not a number or a bool (a record holds scalars only)
- lfh_image: a struct no bound function takes or returns by value
- lfh_info: a struct no bound function takes or returns by value
- uint32_t lfh_inspect_frame(lfh_inspector *, const lfh_host *, struct lf_ui_document *, lfh_inspect_overlay *): lfh_host passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfh_inspect_options: its field 'host' is of type 'const char *', not a number or a bool (a record holds scalars only)
- lfh_inspect_overlay: its field 'items' is of type 'const lfh_draw_item *', not a number or a bool (a record holds scalars only)
- uint32_t lfh_inspect_start(uint32_t, const lfh_inspect_options *, lfh_inspector **): lfh_inspect_options passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_install_engine(uint32_t, const lfh_engine *): lfh_engine passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfh_matrix: a struct no bound function takes or returns by value
- lfh_memory_info: a struct no bound function takes or returns by value
- uint32_t lfh_memory_stats(lfh_memory_info *): lfh_memory_info passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfh_pointer: a struct no bound function takes or returns by value
- lfh_rect: a struct no bound function takes or returns by value
- lfh_site_options: its field 'folder' is of type 'const char *', not a number or a bool (a record holds scalars only)
- lfh_title_region: its field 'rect' is of type 'lfh_rect', not a number or a bool (a record holds scalars only)
- uint32_t lfh_view_app(const lfh_view *, lfh_app_info *): lfh_app_info passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_events(lfh_view *, const lfh_host *, const lfh_event *, uint32_t, uint8_t *): lfh_host passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_frame_info(const lfh_view *, lfh_frame_info *): lfh_frame_info passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_info(const lfh_view *, lfh_info *): lfh_info passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_open_site(uint32_t, const lfh_site_options *, lfh_view **): lfh_site_options passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_render(lfh_view *, const lfh_host *, float, float, float, float, float, lfh_frame *): lfh_host passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_set_window(lfh_view *, const lfh_host *, const lfh_window_state *): lfh_host passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfh_view_title_regions(const lfh_view *, lfh_title_region *, uint32_t, uint32_t *): lfh_title_region passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfh_window_state: its field 'screen' is of type 'float[6]', not a number or a bool (a record holds scalars only)
