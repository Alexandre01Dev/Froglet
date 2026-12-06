# The C API: `lilyframe_jsbridge_raw`

`jsbridge/lilyframe_jsbridge_raw.flet` is `include/lilyframe_jsbridge.h` as `frog bind` bound it: 28 functions of the library `lilyframe_jsbridge`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.jsbridge.lilyframe_jsbridge_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Rules applied

Where `bind.rules` overrides what `frog bind` would do on its own:

```
param lfjs_new host Pointer?
param lfjs_new user Pointer?
param lfjs_new_in_port_hub host Pointer?
param lfjs_new_in_port_hub user Pointer?
param lfjs_set_wake wake Pointer?
```

Froglet cannot pass a function to C yet (FROGLET_SPEC 14.6.9): the world is made without a host callback and without a wake. lfjs_host is an Option on the Rust side, so NULL is a world whose __lily_host requests (console, fetch, script.load, focus) fail as a refused request does; a worker's news waits for lfjs_pending. Without these rules frog bind skips lfjs_new, and a world could not be made at all.

## Functions

### `lfjs_abi_version`

```froglet
fun lfjs_abi_version(): UInt32
```

### `lfjs_bytecode_hits`

```froglet
fun lfjs_bytecode_hits(js: Lfjs): UInt32
```

How many of the world's evaluations ran bytecode instead of their source.

### `lfjs_cache_script`

```froglet
fun lfjs_cache_script(js: Lfjs, code: List<UInt8>, filename: String?, module: Int32): Int32
```

A host's build of a site's script (no capability: nothing of the content is read): the bridge compiles the source itself and keeps its bytecode in the host's sealed code cache, bound to that source, this QuickJS and this build. LFJS_OK, LFJS_EXCEPTION (no compile, or no cache), -1 (V8: none).

### `lfjs_call`

```froglet
fun lfjs_call(js: Lfjs, name: String?, arg: List<UInt8>): Int32
```

### `lfjs_calling_realm`

```froglet
fun lfjs_calling_realm(js: Lfjs): Int32
```

During the host callback: the kind of the realm whose script asks: 0 the page's, 1 an iframe's realm, 2 a worker's (0 outside a call). The capabilities are the page's alone: a host serves another realm nothing they grant (a worker's fetch of a file: address in a granted folder, its importScripts there: the page's site only).

### `lfjs_compile_to_bytecode`

```froglet
fun lfjs_compile_to_bytecode(js: Lfjs, code: List<UInt8>, filename: String?, flags: UInt32): Int32
```

Compiles a script (nothing runs) into an envelope, in lfjs_text (binary: use its length).

### `lfjs_dom_source`

```froglet
fun lfjs_dom_source(ref length: UInt64): String?
```

The emulated DOM's source (JavaScript), for a host that wants to read it.

### `lfjs_engine_version`

```froglet
fun lfjs_engine_version(): String?
```

### `lfjs_error`

```froglet
fun lfjs_error(js: Lfjs, ref length: UInt64): String?
```

### `lfjs_eval`

```froglet
fun lfjs_eval(js: Lfjs, code: List<UInt8>, filename: String?, module: Int32): Int32
```

### `lfjs_free`

```froglet
fun lfjs_free(js: Lfjs)
```

### `lfjs_give_cached_script`

```froglet
fun lfjs_give_cached_script(js: Lfjs, code: List<UInt8>, module: Int32): Int32
```

Gives the world what lfjs_cache_script kept for this very source (the host's own path: the bytecode bound to the source by its keyed digest). 1 given, 0 none (the source is compiled), LFJS_BAD_BYTECODE refused, -1 (V8: none).

### `lfjs_load_bytecode`

```froglet
fun lfjs_load_bytecode(js: Lfjs, data: List<UInt8>): Int32
```

Gives the world a script's envelope, used when a script with that very source is evaluated.

### `lfjs_load_bytecode_file`

```froglet
fun lfjs_load_bytecode_file(js: Lfjs, path: String?): Int32
```

The same from the envelope's file (UTF-8 path), mapped: its pages are the file's (shared), not the world's own; the functions not yet called read their bodies from it (a site's .lily/bytecode files).

### `lfjs_memory_used`

```froglet
fun lfjs_memory_used(js: Lfjs): UInt64
```

### `lfjs_new`

```froglet
fun lfjs_new(host: Pointer?, user: Pointer?, memory_limit: UInt64, stack_size: UInt64, flags: UInt32): Lfjs?
```

A new world (memory_limit, stack_size in bytes, 0: QuickJS's defaults); NULL when it cannot start.

### `lfjs_new_in_port_hub`

```froglet
fun lfjs_new_in_port_hub(host: Pointer?, user: Pointer?, memory_limit: UInt64, stack_size: UInt64, flags: UInt32, hub: UInt64): Lfjs?
```

### `lfjs_pending`

```froglet
fun lfjs_pending(js: Lfjs): Int32
```

### `lfjs_port_hub`

```froglet
fun lfjs_port_hub(js: Lfjs): UInt64
```

A page and its iframes' pages, each in a world of its own, pass MessagePorts to each other in their messages (the host carries the text of `frame.post` and `frame.up`) when their worlds share one table of ports, as a page and its workers do: lfjs_port_hub gives the id of the page world's table (0 for no world), and lfjs_new_in_port_hub makes an iframe's world (as lfjs_new does) sharing it; null when that table is gone. Optional: a world made by lfjs_new has a table of its own, and a port posted to it from its page's world is never delivered (a messageerror).

### `lfjs_result`

```froglet
fun lfjs_result(js: Lfjs, text: List<UInt8>)
```

### `lfjs_run_bytecode`

```froglet
fun lfjs_run_bytecode(js: Lfjs, data: List<UInt8>): Int32
```

Runs an envelope's script now.

### `lfjs_run_jobs`

```froglet
fun lfjs_run_jobs(js: Lfjs): Int32
```

### `lfjs_set_budget`

```froglet
fun lfjs_set_budget(js: Lfjs, milliseconds: UInt32)
```

### `lfjs_set_capabilities`

```froglet
fun lfjs_set_capabilities(js: Lfjs, text: List<UInt8>): Int32
```

capability net https://marketplace.visualstudio.com https://*.vsassets.io idleTimeoutMs=60000 Returns 0 (taken), -1 (malformed: nothing taken) or -2 (too late: the host already ran something in the world, or its scripts read the grants; they never change after). Nothing declared: nothing granted (a page still reaches its own site through the host's fetch). The bridge enforces them itself and answers its own operations (lily.*, net.*) without the host. LFJS_CAPABILITIES in the environment (same text) may only narrow the host's declaration (it never adds; the host's "off" stands). net: fetch, XMLHttpRequest and WebSocket to http(s)/ws(s) origins other than the page's own, over the system's HTTP stack (WinHTTP; NSURLSession behind the net-apple feature, macOS refusing the network meanwhile), its TLS; the allow list stands in for CORS; no cookies. storage: IndexedDB (src/idb). {"storage": {"app": "<the application's name or folder>", "quota": <bytes>}} keeps it in the application's data folder (<LILYFRAME_DATA or %LOCALAPPDATA%\LilyFrame>/<app>-<hash>/IndexedDB); {"dir": "<absolute folder>"} in that folder; {"memory": true, "app": ...} in the process only, shared by that application's worlds; {"memory": true} or "capability storage" alone in the process only, the world's own. Each origin a folder under it (marked with its owner: a folder of another is refused); the quota is per origin (512 MB by default), the origin being the address the host loaded, never chosen by the page. Not granted, or malformed: the page's indexedDB.open throws SecurityError, as a browser's with storage blocked.

### `lfjs_set_wake`

```froglet
fun lfjs_set_wake(js: Lfjs, wake: Pointer?, user: Pointer?)
```

Workers run on threads of their own, each in a world of its own (never a realm of the page's world). A worker's request of the host (script.load, fetch, console...) waits for the thread of the world that made it, which serves it at its next entry (lfjs_call, lfjs_run_jobs): the host callback is only ever called on the world's own thread, lfjs_calling_realm saying a worker asks. lfjs_set_wake: `wake(user)` is called on a worker's thread when the world has news from its workers (a message, a request): it must only bring the host's loop back to the world (a posted message, glfwPostEmptyEvent), never call into it. lfjs_pending: whether the world has such news (messages for its realms, requests to serve).

### `lfjs_source_hash`

```froglet
fun lfjs_source_hash(code: List<UInt8>): UInt64
```

FNV-1a, 64 bits, of a script's UTF-8 source: what its bytecode is known by.

### `lfjs_source_stamp`

```froglet
fun lfjs_source_stamp(): String?
```

The build stamp (build.rs, src/stamp.rs): the last commit that touched native/lilyframe-jsbridge when this library was built (40 hex digits), the same followed by "-dirty" when that folder had uncommitted changes, or "unknown". Static. The library also carries it after the bytes "lilyframe-jsbridge-source-stamp:", for a tool that does not load it.

### `lfjs_text`

```froglet
fun lfjs_text(js: Lfjs, ref length: UInt64): String?
```

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `Lfjs` | `lfjs *` | `lfjs_free` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LFJS_ABI_VERSION` | `Int32` | `1` |
| `LFJS_BAD_BYTECODE` | `Int32` | `4` |
| `LFJS_BYTECODE_MODULE` | `UInt32` | `1` |
| `LFJS_BYTECODE_STRIP` | `UInt32` | `2` |
| `LFJS_DOM` | `UInt32` | `1` |
| `LFJS_EXCEPTION` | `Int32` | `1` |
| `LFJS_INTERRUPTED` | `Int32` | `2` |
| `LFJS_NO_FUNCTION` | `Int32` | `3` |
| `LFJS_OK` | `Int32` | `0` |
