# canon.path

Paths as text, in plain Froglet, for both styles: `PathStyle.Posix` (`/`) and `PathStyle.Windows` (`\\`, `/`,
drives, UNC). Every function takes an optional style; without one it uses the running platform's.

`join`, `joinAll`, `normalize`, `segments`, `root`, `isAbsolute`, `parent`, `fileName`, `stem`, `extension`,
`withExtension`, `relativeTo`, `toPortable`.

```froglet
import canon.path.{join, extension, normalize};

print(join("src", "main.flet"));             // src/main.flet (src\main.flet on Windows)
print(extension("archive.tar.gz"));          // gz
print(normalize("a/./b/../c"));              // a/c
```
