# Examples of `file_storage`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class FileStorage : Storage`

<!-- file_storage/file_storage.flet:22 -->
```froglet
import file_storage.{FileStorage};

var storage = FileStorage("/var/tmp/my-app/history");
List<UInt8> bytes = [1, 2, 3];
storage.write("a.bin", 0, bytes);
print(storage.size("a.bin"), storage.names());   // 3 [a.bin]
```

## `init(directory: String)`

<!-- file_storage/file_storage.flet:36 -->
```froglet
import file_storage.{FileStorage};

var storage = FileStorage("/var/tmp/my-app/history");
print(storage.usable);   // true
```

## `fun path(name: String): String`

<!-- file_storage/file_storage.flet:47 -->
```froglet
import file_storage.{FileStorage};

var storage = FileStorage("/var/tmp/my-app/history");
print(storage.path("a.bin"));   // /var/tmp/my-app/history/a.bin
```

## `fun removeDirectory(): Int`

<!-- file_storage/file_storage.flet:158 -->
```froglet
import file_storage.{FileStorage};

var storage = FileStorage("/var/tmp/my-app/history");
List<UInt8> bytes = [1, 2, 3];
storage.write("a.bin", 0, bytes);
print(storage.removeDirectory() < 0);   // true
storage.remove("a.bin");
print(storage.removeDirectory(), storage.usable);   // 0 false
```
