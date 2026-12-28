# lilyframe.cronet

Chromium's network stack as LilyFrame packages it (`native/lilyframe-cronet`, C API `include/lfnet.h`), from Froglet.
This version gives the library's versions, Chromium's names of its net errors, and engines started and stopped.
**It fetches nothing yet**: see "Not bound yet".

```sh
frog add lilyframe.cronet       # the project grants it the ffi capability (frog add asks)
```

## Example

```froglet
import lilyframe.cronet.{Engine, startEngine, errorName, chromiumVersion};

print(chromiumVersion());           // 159.0.8154.34, for example
print(errorName(-102) ?? "?");      // ERR_CONNECTION_REFUSED
match (startEngine()) {
    Ok(started) => {
        using var engine = started {
            print("an engine runs");
        }
    },
    Err(message) => { print(message); }
}
```

## What it gives

| | |
|---|---|
| `startEngine()` | an engine with every default: HTTP/2, QUIC, Brotli and zstd, the system's proxy, a cache in memory |
| `errorName(netError)` | Chromium's name of a net error, or null |
| `abiVersion()`, `chromiumVersion()` | what library is loaded |

## Not bound yet

`lfnet_request_start` takes its options (url, method, headers, body) as a struct by pointer with text fields, and the
engine's own options are the same kind of struct: `frog bind` cannot bind either yet, so no request can start and an
engine takes the defaults. The request functions that follow a start (`wait_head`, `read`, `resume`, `cancel`) are in
`lilyframe.cronet.lfnet_raw` (the page "The C API"), ready for then.

## Native library

The real library is `liblfnet`, built from Chromium's `//net` by LilyFrame: **no build of it exists yet**, on any
platform. LilyFrame's stand-in (`cargo build --release --example lfnet-stand-in` in `native/lilyframe-cronet`, plain
HTTP/1.1, no Chromium, "0.0.0.0-lilyframe-testing" as its version) exports the same functions; the tests run against
it, renamed to `liblfnet.so` / `lfnet.dll` in `native/<platform>/`. It is not to be published: a package carries
Chromium's library.

## Licences

For LilyFrame's own files, choose [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt),
[Community](LICENSES/Community.md) if eligible, or [Enterprise](LICENSES/Enterprise.md) by written agreement.
See the [licence notice](LICENSE) and [exclusions](LICENSES/EXCLUSIONS.md) for what each route covers.
