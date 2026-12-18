# Choose code for the web build or the native build

`platform.isWeb()`, `platform.isNative()` and `platform.target()` ("web" or "native") say what the build runs on, and are fixed by the build. `platform.name()` is the system, never "native".

Signatures:
```froglet
module std.platform
export fun target(): String
export fun isNative(): Bool
export fun isWeb(): Bool
```

Output:
```text
files on disk native true false
```

Not: `if (platform.name() != "native")` — prints `browser storage native true false` instead of `files on disk native true false`.

Keywords: platform, isWeb, isNative, target, web build, conditional compilation, #if, std.platform
