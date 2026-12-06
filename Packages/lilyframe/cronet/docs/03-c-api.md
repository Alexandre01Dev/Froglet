# The C API: `lfnet_raw`

`cronet/lfnet_raw.flet` is `include/lfnet.h` as `frog bind` bound it: 13 functions of the library `lfnet`, Froglet's names and types for C's. The package's own module wraps them; this page is for what it does not wrap yet. Import it beside the package's module:

```froglet
import lilyframe.cronet.lfnet_raw.*;
```

Every function here takes and gives what C does: statuses as numbers, handles that must be freed, buffers passed with their size. The comment under each one is the C header's. This page is written by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.

## Rules applied

Where `bind.rules` overrides what `frog bind` would do on its own:

```
param lfnet_engine_create options Pointer?
```

NULL options are every default (lfnet.h): Froglet cannot pass a struct by pointer yet.

## Functions

### `lfnet_abi_version`

```froglet
fun lfnet_abi_version(): UInt32
```

LFNET_ABI_VERSION as the library was built.

### `lfnet_chromium_version`

```froglet
fun lfnet_chromium_version(): String?
```

Chromium's version the library was built from, for example "159.0.8154.34".

### `lfnet_engine_create`

```froglet
fun lfnet_engine_create(options: Pointer?, ref engine: LfnetEngine, error: List<UInt8>): Int32
```

Starts an engine: one Chromium network context (connection pools, QUIC sessions, the cache), on the library's network thread. `options` NULL means every default. On failure, returns a net error and writes why into `error` (UTF-8, NUL-terminated, cut to `error_capacity`) when it is not NULL.

### `lfnet_engine_destroy`

```froglet
fun lfnet_engine_destroy(engine: LfnetEngine): Int32
```

Stops an engine. Every request it started must have been destroyed first: otherwise LFNET_BUSY, and nothing happens.

### `lfnet_error_name`

```froglet
fun lfnet_error_name(net_error: Int32): String?
```

Chromium's name of a net error without its "net::" prefix ("ERR_CONNECTION_REFUSED" for -102), or NULL for a number Chromium does not define.

### `lfnet_request_buffered`

```froglet
fun lfnet_request_buffered(request: LfnetRequest): UInt64
```

The body's bytes received and not read yet.

### `lfnet_request_cancel`

```froglet
fun lfnet_request_cancel(request: LfnetRequest)
```

Ends the request with ERR_ABORTED (-3) unless it already ended: waits in progress return. Any thread, any number of times, until lfnet_request_destroy.

### `lfnet_request_destroy`

```froglet
fun lfnet_request_destroy(request: LfnetRequest)
```

Cancels the request if it has not ended and frees it. Once, when no other call on it is in progress.

### `lfnet_request_head`

```froglet
fun lfnet_request_head(request: LfnetRequest): Pointer?
```

The head, once lfnet_request_wait_head returned LFNET_OK; NULL before. Lives as long as the request.

### `lfnet_request_read`

```froglet
fun lfnet_request_read(request: LfnetRequest, buffer: List<UInt8>, ref got: UInt64, timeout_ms: UInt32): Int32
```

Reads the body, decoded (gzip, br, zstd as Chromium announced them), waiting up to `timeout_ms` for bytes. Returns LFNET_OK with `*got` bytes, `*got` 0 meaning the end (a redirect's body is never read: its end comes at once); LFNET_PENDING when the time passed; or the net error that ended the request. Before the head: ERR_UNEXPECTED (-9). The library holds at most about 1 MiB the caller has not read: past it, it stops reading from the network.

### `lfnet_request_resume`

```froglet
fun lfnet_request_resume(request: LfnetRequest, result: Int32): Int32
```

Answers LFNET_CONNECTED: LFNET_OK sends the request; a net error ends it with that error (the caller's choice, for example ERR_BLOCKED_BY_CLIENT, -20). ERR_UNEXPECTED (-9) when the request is not waiting.

### `lfnet_request_upload_progress`

```froglet
fun lfnet_request_upload_progress(request: LfnetRequest, ref sent: UInt64, ref total: UInt64): Int32
```

How much of the body went out, of how much.

### `lfnet_request_wait_head`

```froglet
fun lfnet_request_wait_head(request: LfnetRequest, timeout_ms: UInt32): Int32
```

Waits up to `timeout_ms` (LFNET_WAIT_FOREVER, or 0 to look without waiting) for the response's head. Returns LFNET_OK once the head is here (lfnet_request_head), LFNET_CONNECTED, LFNET_UPLOAD_PROGRESS, LFNET_PENDING, or the net error that ended the request (ERR_ABORTED, -3, after lfnet_request_cancel). Progress not reported yet comes before the head, so the last LFNET_UPLOAD_PROGRESS says how much of the body went out before the answer (all of it, unless the server answered early). Once it returned LFNET_OK or an error, it returns the same again.

## Handles

| Handle | C type | Freed by |
|---|---|---|
| `LfnetEngine` | `lfnet_engine *` | `lfnet_engine_destroy` |
| `LfnetRequest` | `lfnet_request *` | `lfnet_request_destroy` |

## Constants

| Name | Type | Value |
|---|---|---|
| `LFNET_ABI_VERSION` | `UInt32` | `1` |
| `LFNET_BUSY` | `Int32` | `4` |
| `LFNET_CACHE_DISK` | `UInt32` | `2` |
| `LFNET_CACHE_MEMORY` | `UInt32` | `1` |
| `LFNET_CACHE_NONE` | `UInt32` | `0` |
| `LFNET_CONNECTED` | `Int32` | `2` |
| `LFNET_ENGINE_NO_BROTLI` | `UInt32` | `4` |
| `LFNET_ENGINE_NO_HTTP2` | `UInt32` | `1` |
| `LFNET_ENGINE_NO_QUIC` | `UInt32` | `2` |
| `LFNET_ENGINE_NO_ZSTD` | `UInt32` | `8` |
| `LFNET_OK` | `Int32` | `0` |
| `LFNET_PENDING` | `Int32` | `1` |
| `LFNET_PROXY_DIRECT` | `UInt32` | `1` |
| `LFNET_PROXY_FIXED` | `UInt32` | `2` |
| `LFNET_PROXY_PAC` | `UInt32` | `3` |
| `LFNET_PROXY_SYSTEM` | `UInt32` | `0` |
| `LFNET_REQUEST_BYPASS_CACHE` | `UInt32` | `2` |
| `LFNET_REQUEST_PAUSE_ON_CONNECT` | `UInt32` | `1` |
| `LFNET_UPLOAD_PROGRESS` | `Int32` | `3` |
| `LFNET_VIA_CACHE` | `UInt32` | `2` |
| `LFNET_VIA_CACHE_FROM_PROXY` | `UInt32` | `3` |
| `LFNET_VIA_DIRECT` | `UInt32` | `0` |
| `LFNET_VIA_PROXY` | `UInt32` | `1` |
| `LFNET_WAIT_FOREVER` | `UInt32` | `4294967295` |

## Not bound

What `frog bind` could not bind yet, and why:

- #define LFNET_EXPORT __attribute__((visibility("default"))): not a constant expression
- lfnet_bytes: its field 'data' is of type 'const char *', not a number or a bool (a record holds scalars only)
- lfnet_endpoint: its field 'address' is of type 'uint8_t[16]', not a number or a bool (a record holds scalars only)
- lfnet_engine_options: its field 'proxy_rules' is of type 'const char *', not a number or a bool (a record holds scalars only)
- lfnet_head: its field 'status_text' is of type 'lfnet_bytes', not a number or a bool (a record holds scalars only)
- lfnet_header: its field 'name' is of type 'const char *', not a number or a bool (a record holds scalars only)
- int lfnet_request_endpoint(lfnet_request *, lfnet_endpoint *): lfnet_endpoint passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
- lfnet_request_options: its field 'url' is of type 'const char *', not a number or a bool (a record holds scalars only)
- int lfnet_request_start(lfnet_engine *, const lfnet_request_options *, lfnet_request **, char *, size_t): lfnet_request_options passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)
