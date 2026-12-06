# The C API: `lilyframe_webview_raw`

`webview/lilyframe_webview_raw.flet` is `include/lilyframe_webview.h` as `frog bind` bound it: 30 functions of the library `lilyframe_webview`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.webview.lilyframe_webview_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Rules applied

Where `bind.rules` overrides what `frog bind` would do on its own:

```
param lfwv_life_new config Pointer?
```

NULL is the library's defaults (lilyframe_webview.h): Froglet cannot pass a struct by pointer yet.

```
param lfwv_view_set_wake wake Pointer?
```

NULL is the library's defaults (lilyframe_webview.h): Froglet cannot pass a struct by pointer yet. Froglet cannot pass a function to C yet: no wake (the host polls lfwv_view_animating and lfwv_view_poll).

## Functions

### `lfwv_abi_version`

```froglet
fun lfwv_abi_version(): UInt32
```

### `lfwv_life_address`

```froglet
fun lfwv_life_address(life: LfwvLife, ref length: UInt64): String?
```

### `lfwv_life_deadline`

```froglet
fun lfwv_life_deadline(life: LfwvLife): Float
```

When lfwv_life_step next has something to do if nothing changes; negative: nothing (wake the loop then).

### `lfwv_life_free`

```froglet
fun lfwv_life_free(life: LfwvLife)
```

### `lfwv_life_new`

```froglet
fun lfwv_life_new(config: Pointer?): LfwvLife?
```

NULL config: the defaults. NULL when config->abi is not this library's.

### `lfwv_life_note`

```froglet
fun lfwv_life_note(life: LfwvLife, now: Float, event_: UInt32)
```

### `lfwv_life_remember`

```froglet
fun lfwv_life_remember(life: LfwvLife, address: List<UInt8>, scroll_x: Float, scroll_y: Float)
```

### `lfwv_life_scroll`

```froglet
fun lfwv_life_scroll(life: LfwvLife, ref x: Float, ref y: Float)
```

### `lfwv_life_state`

```froglet
fun lfwv_life_state(life: LfwvLife): UInt32
```

### `lfwv_life_step`

```froglet
fun lfwv_life_step(life: LfwvLife, now: Float, visible: UInt32): UInt32
```

The view at now, shown or not: the command to carry out now (LFWV_DO_*); call again until LFWV_DO_NOTHING.

### `lfwv_life_watching`

```froglet
fun lfwv_life_watching(life: LfwvLife): UInt32
```

Non-zero while being shown must still be checked (it runs or sleeps).

### `lfwv_unavailable`

```froglet
fun lfwv_unavailable(ref length: UInt64): String?
```

Why no web view can start here (its runtime missing), NUL-terminated; NULL when one can. Starts nothing.

### `lfwv_view_animating`

```froglet
fun lfwv_view_animating(view: LfwvView): UInt32
```

Pictures may still come (a load, a resize or input in the last 1.5 s, or one waiting): keep drawing frames.

### `lfwv_view_back`

```froglet
fun lfwv_view_back(view: LfwvView)
```

### `lfwv_view_error`

```froglet
fun lfwv_view_error(view: LfwvView, ref length: UInt64): String?
```

Why it shows nothing, NUL-terminated; NULL while all is well.

### `lfwv_view_execute`

```froglet
fun lfwv_view_execute(view: LfwvView, id: UInt64, script: String?)
```

### `lfwv_view_forward`

```froglet
fun lfwv_view_forward(view: LfwvView)
```

### `lfwv_view_frame`

```froglet
fun lfwv_view_frame(view: LfwvView, rgba: List<UInt8>, ref width: Int32, ref height: Int32): Int32
```

1: the newest picture copied (straight RGBA); 0: nothing new; -1: new but capacity too small (width, height set).

### `lfwv_view_free`

```froglet
fun lfwv_view_free(view: LfwvView)
```

Ends it; its processes end shortly after.

### `lfwv_view_key`

```froglet
fun lfwv_view_key(view: LfwvView, down: UInt32, key: String?, code: String?, windows_key_code: Int32, modifiers: UInt32, repeat: UInt32)
```

### `lfwv_view_new`

```froglet
fun lfwv_view_new(data_folder: String?): LfwvView?
```

A new view, its platform's view started on a thread of its own (its browser processes start with it: create a view only when it is shown). data_folder: the browser's profile (cookies, storage), kept across views; NULL for LilyFrame's, under the temporary folder. Never NULL: without a web view, lfwv_view_error says why.

### `lfwv_view_pointer`

```froglet
fun lfwv_view_pointer(view: LfwvView, kind: UInt32, x: Float32, y: Float32, button: Int32, wheel_x: Float32, wheel_y: Float32, modifiers: UInt32, clicks: Int32)
```

### `lfwv_view_post_message`

```froglet
fun lfwv_view_post_message(view: LfwvView, json: String?)
```

### `lfwv_view_reload`

```froglet
fun lfwv_view_reload(view: LfwvView)
```

### `lfwv_view_resize`

```froglet
fun lfwv_view_resize(view: LfwvView, width: Int32, height: Int32, scale: Float32)
```

### `lfwv_view_resume`

```froglet
fun lfwv_view_resume(view: LfwvView)
```

### `lfwv_view_scroll`

```froglet
fun lfwv_view_scroll(view: LfwvView, ref x: Float, ref y: Float)
```

The page's scroll in CSS pixels, as of its last picture.

### `lfwv_view_set_wake`

```froglet
fun lfwv_view_set_wake(view: LfwvView, wake: Pointer?, user: UInt64)
```

### `lfwv_view_suspend`

```froglet
fun lfwv_view_suspend(view: LfwvView)
```

### `lfwv_view_text`

```froglet
fun lfwv_view_text(view: LfwvView, text: String?)
```

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `LfwvLife` | `lfwv_life *` | `lfwv_life_free` |
| `LfwvView` | `lfwv_view *` | `lfwv_view_free` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LFWV_ABI_VERSION` | `Int32` | `1` |
| `LFWV_ALT` | `Int32` | `4` |
| `LFWV_CTRL` | `Int32` | `2` |
| `LFWV_DO_CREATE` | `Int32` | `1` |
| `LFWV_DO_NOTHING` | `Int32` | `0` |
| `LFWV_DO_RESTORE` | `Int32` | `5` |
| `LFWV_DO_RESUME` | `Int32` | `3` |
| `LFWV_DO_SUSPEND` | `Int32` | `2` |
| `LFWV_DO_UNLOAD` | `Int32` | `4` |
| `LFWV_EVENT_HISTORY` | `Int32` | `6` |
| `LFWV_EVENT_MESSAGE` | `Int32` | `3` |
| `LFWV_EVENT_NAVIGATED` | `Int32` | `1` |
| `LFWV_EVENT_SCRIPT` | `Int32` | `4` |
| `LFWV_EVENT_SUSPENDED` | `Int32` | `5` |
| `LFWV_EVENT_TITLE` | `Int32` | `2` |
| `LFWV_LIFE_FRAME` | `Int32` | `2` |
| `LFWV_LIFE_INPUT` | `Int32` | `1` |
| `LFWV_LIFE_NAVIGATE` | `Int32` | `5` |
| `LFWV_LIFE_SUSPENDED` | `Int32` | `3` |
| `LFWV_LIFE_SUSPEND_FAILED` | `Int32` | `4` |
| `LFWV_META` | `Int32` | `8` |
| `LFWV_POINTER_DOWN` | `Int32` | `1` |
| `LFWV_POINTER_LEAVE` | `Int32` | `4` |
| `LFWV_POINTER_MOVE` | `Int32` | `0` |
| `LFWV_POINTER_UP` | `Int32` | `2` |
| `LFWV_POINTER_WHEEL` | `Int32` | `3` |
| `LFWV_SHIFT` | `Int32` | `1` |
| `LFWV_STATE_COLD` | `Int32` | `0` |
| `LFWV_STATE_LIVE` | `Int32` | `1` |
| `LFWV_STATE_SUSPENDED` | `Int32` | `3` |
| `LFWV_STATE_SUSPENDING` | `Int32` | `2` |
| `LFWV_STATE_UNLOADED` | `Int32` | `4` |

## Not bound

What `frog bind` could not bind yet, and why:

- lfwv_event: its field 'text' is of type 'const char *', not a number or a bool (a record holds scalars only)
- lfwv_life_config: a struct no bound function takes or returns by value
- uint32_t lfwv_life_configure(lfwv_life *, const lfwv_life_config *): lfwv_life_config passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfwv_life_counts: a struct no bound function takes or returns by value
- void lfwv_life_defaults(lfwv_life_config *): lfwv_life_config passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- void lfwv_life_stats(lfwv_life *, lfwv_life_counts *): lfwv_life_counts passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfwv_source: its field 'url' is of type 'const char *', not a number or a bool (a record holds scalars only)
- void lfwv_view_load(lfwv_view *, const lfwv_source *): lfwv_source passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- uint32_t lfwv_view_poll(lfwv_view *, lfwv_event *): lfwv_event passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
