# canon.fs

Files and folders. Every operation returns a `Result` whose error, `FsError`, names the kind of failure and the
path.

- `File.readText` / `readBytes` / `readLines`, `File.writeText` / `writeBytes` / `appendText`, `File.copy`.
- `File.open(path, mode)` gives a `FileStream` (`read`, `write`, `seek`, `flush`; disposable). `TextReader` reads
  it line by line, `TextWriter` writes text.
- `stat`, `exists`, `isFile`, `isDir`, `canonical`, `rename`, `remove`, `removeAll`.
- `Dir.list` (sorted names), `Dir.walk` (every file under a folder), `Dir.create(path, parents)`.
- `tempDir`, `createTempFile`, `createTempDir`.

```froglet
import canon.fs.{File, Dir};

fun countLines(folder: String): Result<Int, FsError> {
    Int total = 0;
    for (path in Dir.walk(folder, false)?) {
        total = total + File.readLines(path)?.length;
    }
    return Ok(total);
}
```
