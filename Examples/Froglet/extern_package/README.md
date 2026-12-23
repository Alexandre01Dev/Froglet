# A native library behind a package

`tally` is a package that calls a small C library; `app` uses it and never calls C itself.

```sh
sh app/build-native.sh                                   # makes app/native/libtally.dylib (or .so)
cd app
frog install --allow-capability ffi                      # the project agrees that tally runs native code: frog.lock says so
frog run main.flet
```

- `tally/tally.flet` declares the C functions with `extern`, checks what C cannot check, and exports Froglet functions.
- `tally/project.pad` says that the package reaches native code (`capabilities ffi`) and names the library (`native
  tally`). It gives no file: a package read from a folder may not ship native code (`FLET1516`).
- `app/project.pad` names the package's folder, and the file of the library for each platform. The file is inside the
  project's folder: no `..`, no absolute path, no link that leaves it.
- Without the grant in `frog.lock`, the build stops with `FLET1737`.

Native programs only: a page, a bytecode file and a page received over `flet://` refuse an `extern`.
