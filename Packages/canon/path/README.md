# canon.path

Paths as text, in plain Froglet, for both styles: `PathStyle.Posix` (`/`) and `PathStyle.Windows` (`\\`, `/`,
drives, UNC). Every function takes an optional style; without one it uses the running platform's.

`join`, `joinAll`, `normalize`, `segments`, `root`, `isAbsolute`, `parent`, `fileName`, `stem`, `extension`,
`withExtension`, `relativeTo`, `toPortable`.

```froglet run
import canon.path.{join, extension, normalize, relativeTo, toPortable, PathStyle};

print(toPortable(join("src", "main.flet")));   // join gives src\main.flet on Windows; toPortable writes `/`
print(join("src", "main.flet", PathStyle.Posix), join("C:\\src", "main.flet", PathStyle.Windows));
print(extension("archive.tar.gz"), normalize("a/./b/../c", PathStyle.Posix));
print(relativeTo("/home/frog/pond/lily.txt", "/home/frog", PathStyle.Posix) ?? "unrelated");
```

```output
src/main.flet
src/main.flet C:\src\main.flet
gz a/c
pond/lily.txt
```
