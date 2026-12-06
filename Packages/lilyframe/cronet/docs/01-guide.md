# Guide

`lilyframe.cronet` is Chromium's network stack as LilyFrame packages it: `//net` built into one library, `liblfnet`,
behind a small C API (`lfnet.h`): engines (Chromium's network contexts: connection pools, HTTP/2 and QUIC sessions,
the cache), and requests on them. LilyFrame's hosts use it so that pages fetch the way Chrome does.

## What this version gives

| | |
|---|---|
| `startEngine()` | an engine with every default: HTTP/2, QUIC, Brotli and zstd on, the system's proxy, a cache in memory; `Err` with the net error's name and the library's reason when it does not start |
| `Engine.dispose()` | stops it: its requests are cancelled, its connections closed |
| `errorName(netError)` | Chromium's name of a net error (`ERR_CONNECTION_REFUSED` for -102), null for a number Chromium does not define |
| `chromiumVersion()`, `abiVersion()` | which library is loaded |

**It fetches nothing yet.** `lfnet_request_start` takes its options (url, method, headers, body, flags) as a struct by
pointer whose fields are text, and the engine's own options (proxy, cache, storage, protocols) are the same kind of
struct: `frog bind` cannot bind either yet. The functions that follow a request's start (`wait_head`, `read`,
`resume`, `upload_progress`, `cancel`) are bound in [the C API](03-c-api.md), ready for then.

## The library

The real `liblfnet` is built from Chromium's sources by LilyFrame (`native/lilyframe-cronet`, `docs/cronet.md` in
LilyFrame), a build of its own that no machine has made yet. LilyFrame also has a stand-in with the same functions
(plain HTTP/1.1, no Chromium, version `0.0.0.0-lilyframe-testing`), built from `lilyframe-cronet`'s example
`lfnet-stand-in`; this package's tests run against it. The stand-in is never published: until `liblfnet` is built,
this package is not published either.

## Threads

The library runs its own network thread. An engine and its requests may be used from any thread.
