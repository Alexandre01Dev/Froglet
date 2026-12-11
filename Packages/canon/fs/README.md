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
import canon.fs.{File, Dir, FsError, createTempDir, removeAll, describeError};
import canon.path.{join, relativeTo, toPortable};

fun countLines(folder: String): Result<Int, FsError> {
    Int total = 0;
    for (path in Dir.walk(folder, false)?) {
        List<String> lines = File.readLines(path)?;
        print(toPortable(relativeTo(path, folder) ?? path), lines.length);
        total = total + lines.length;
    }
    return Ok(total);
}

fun pond(): Result<Int, FsError> {
    String folder = createTempDir("pond")?;
    Dir.create(join(folder, "src/deep"), true)?;
    File.writeText(join(folder, "README.md"), "# pond\n\nfrogs live here\n")?;
    File.writeText(join(folder, "src/main.flet"), "print(1);\nprint(2);\n")?;
    File.writeText(join(folder, "src/deep/lily.flet"), "print(3);")?;
    Int total = countLines(folder)?;
    removeAll(folder)?;
    return Ok(total);
}

match (pond()) {
    Ok(total) => print("total", total),
    Err(error) => print(describeError(error))
}
```

```output
README.md 3
src/main.flet 2
src/deep/lily.flet 1
total 6
```
