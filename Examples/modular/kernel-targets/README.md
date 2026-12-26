# One operation, three channels

`example.notice` contains `send 42`. The grammar maps it to
`notice.message(id)` from `channels.flet`. The library exports one signature
with a portable body and two more specific bodies. Froglet selects the
implementation when compiling the program. No extension runs during compilation.

| Command | Result |
|---|---|
| `frog run example.notice` | `console: 42` |
| `frog build --target web example.notice -o web` | `browser: 42` when the bundle runs |
| `frog build --target jvm --java-release 8 example.notice -o messenger.jar` then `java -jar messenger.jar` | `JVM: 42` |

Replace the first exported function with `export abstract fun message(id: Int): String;`
to require a matching implementation. A native check then reports `FLET4122`
and names the missing function and platform.

For static tools, `frog doc notice.fgram --json` lists the three declarations.
The [target query](../kernels/froglet.kernel/TARGETS.md) uses the explicit
file header to identify the fallback. It never loads `channels.flet`.

[Kernel interop](../kernel-interop/README.md) uses the same mechanism to
call Rust, TypeScript and Java for one operation.
