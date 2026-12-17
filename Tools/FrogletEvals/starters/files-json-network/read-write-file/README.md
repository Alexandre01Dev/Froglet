# files-json-network/read-write-file

Writes a file, reads it back and lists its folder with `std.fs`. Paths are relative to the project; the program
may touch only the folders `project.pad` grants (`capability fs "saves"`; `fs-read` for reading only).

Run: frog run main.flet

Change first: the grant in `project.pad` when you use another folder; a path outside it fails at run time.
