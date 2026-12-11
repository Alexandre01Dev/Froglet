# canon.all

Froglet Canon, the base library of Froglet: one pack that adds every member.

| Package | What it holds |
|---|---|
| `canon.text` | StringBuilder, StringView, split/join/format, integers and floats, Base64, hex |
| `canon.path` | paths in POSIX and Windows styles |
| `canon.fs` | files, streams, lines, folders, metadata, temporary files |
| `canon.process` | arguments, exit, environment, standard streams, clocks, child processes |
| `canon.cli` | flags, options, positional arguments, sub-commands, help |
| `canon.log` | levelled, structured logging in text or JSON |
| `canon.test` | assertions, snapshots, a suite runner |
| `canon.math` | integer helpers, BigInt, Decimal, seeded and system random numbers, UUIDs, bit operations |
| `canon.time` | dates, times of day, instants with an offset, durations, formats, stopwatches |
| `canon.data` | JSON, CSV, TOML, INI and XML read and written |
| `canon.regex` | regular expressions that never backtrack |
| `canon.crypto` | hashes, HMAC, PBKDF2, authenticated encryption, X25519, random bytes |
| `canon.compress` | DEFLATE, zlib, gzip, zstd, zip archives |
| `canon.db` | SQLite databases, statements with parameters, transactions |
| `canon.image` | pictures in memory, PNG read and written, JPEG read |
| `canon.i18n` | plural rules, numbers, lists and dates of a locale, ICU-style messages |
| `canon.net` | TCP and UDP sockets, IP addresses, TLS |
| `canon.http` | HTTP/1.1 client and server, URLs |
| `canon.ws` | WebSocket client and server |
| `canon.concurrent` | combinators over `Future` (all, first, retry, timeouts) |
| `canon.sys` | frogsys, the Rust layer under them (not imported directly) |

`frog add canon.all` adds them all; a program imports the members (`import canon.fs.{File};`), never the pack.

Errors are `Result` values with one enum per module (`FsError`, `ProcessError`, `TextError`, `CliError`), resources
are `Disposable`, functions that may find nothing have an `…OrNull` form.

```froglet
import canon.text.{split, join};
import canon.path.{extension};
import canon.crypto.{sha256, hex};
import canon.time.{Date};

// Four members of the pack in a few lines, each imported from its own module.
List<String> files = split("pond.png,notes.txt,lily.png", ",");
List<String> pictures = [];
for (file in files) {
    if (extension(file) == "png") {
        pictures.add(file);
    }
}
print(join(pictures, " + "));
print(Date(2024, 12, 10).plusDays(21).toString());
print(hex(sha256(toUtf8("abc"))).substring(0, 16));
```

```output
pond.png + lily.png
2024-12-31
ba7816bf8f01cfea
```
