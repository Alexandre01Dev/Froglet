// Written by .work/maquettes/make-languages.py from programs that the Interop session ran: nothing here is imagined.
export const FLET = "/// How far the tongue reaches.\nexport fun reach(body: Float): Float {\n    return body / 3.0;\n}"
export const LANGUAGES = [
 {
  "key": "java",
  "name": "Java",
  "ink": "java",
  "in": {
   "file": "Tongue.java",
   "code": "public class Tongue {\n    /** How far the tongue reaches. */\n    public static double reach(double body) {\n        return body / 3;\n    }\n}",
   "main": "using interop.java;\n\nimport Tongue.{reach}\nimport java \"org.apache.commons.math3.util.Precision\"\n\nprint(Precision.round(reach(10.0), 1));",
   "number": "10.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "3.3",
   "add": "frog add java org.apache.commons:commons-math3"
  },
  "out": {
   "file": "Main.java",
   "code": "import static tongue.Tongue.reach;\n\nvoid main() {\n    var cm = reach(10);\n    IO.println(\"Her tongue: %.1f cm\".formatted(cm));\n}",
   "word": "reach",
   "build": "frog build --lib --for java tongue.flet",
   "run": [
    "java -cp build/java/tongue.jar Main.java"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0
  }
 },
 {
  "key": "rust",
  "name": "Rust",
  "ink": "rust",
  "in": {
   "file": "tongue.rs",
   "code": "/// How far the tongue reaches.\npub fn reach(body: f64) -> f64 {\n    body / 3.0\n}",
   "main": "using interop.rust;\n\nimport tongue.{reach}\nimport rust \"libm\" as libm\n\nprint(libm.round(reach(10.0) * 10.0) / 10.0);",
   "number": "10.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "3.3",
   "add": "frog add rust libm"
  },
  "out": {
   "file": "main.rs",
   "code": "fn main() -> Result<(), tongue::Error> {\n    let cm = tongue::reach(10.0)?;\n    println!(\"Her tongue: {cm:.1} cm\");\n    Ok(())\n}",
   "word": "reach",
   "build": "frog build --lib --for rust tongue.flet",
   "run": [
    "cargo run --quiet"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "link": {
    "file": "Cargo.toml",
    "line": "tongue = { path = \"build/rust/tongue\" }"
   }
  }
 },
 {
  "key": "python",
  "name": "Python",
  "ink": "python",
  "in": {
   "file": "tongue.py",
   "code": "def reach(body: float) -> float:\n    \"\"\"How far the tongue reaches.\"\"\"\n    return body / 3",
   "main": "using interop.python;\n\nimport tongue.{reach}\nimport python \"numpy\" as np\n\nprint(np.round(reach(10.0), 1));",
   "number": "10.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "3.3",
   "add": "frog add python numpy"
  },
  "out": {
   "file": "main.py",
   "code": "from tongue import reach\n\nprint(f\"Her tongue: {reach(10):.1f} cm\")",
   "word": "reach",
   "build": "frog build --lib --for python tongue.flet",
   "run": [
    "PYTHONPATH=build/python python3 main.py"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "#",
   "importLine": 0
  }
 },
 {
  "key": "javascript",
  "name": "JavaScript",
  "ink": "js",
  "out": {
   "file": "main.mjs",
   "code": "import { reach } from \"tongue\";\n\nconsole.log(`Her tongue: ${reach(10).toFixed(1)} cm`);",
   "word": "reach",
   "build": "frog build --lib --for javascript tongue.flet",
   "run": [
    "npm install ./build/javascript/tongue && node main.mjs"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0
  }
 },
 {
  "key": "typescript",
  "name": "TypeScript",
  "ink": "js",
  "in": {
   "file": "tongue.ts",
   "code": "/** How far the tongue reaches. */\nexport function reach(body: number): number {\n  return body / 3;\n}",
   "main": "using interop.typescript;\n\nimport tongue.{reach}\n\nprint(reach(10.0));",
   "number": "10.0",
   "word": "reach",
   "soon": true
  },
  "out": {
   "file": "main.mts",
   "code": "import { reach } from \"tongue\";\n\nconst far: number = reach(10.0);\nconsole.log(`Her tongue: ${far.toFixed(1)} cm`);",
   "word": "reach",
   "build": "frog build --lib --for javascript tongue.flet",
   "run": [
    "npm install ./build/javascript/tongue && node main.mts"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0
  }
 },
 {
  "key": "csharp",
  "name": "C#",
  "ink": "cs",
  "in": {
   "file": "Tongue.cs",
   "code": "public static class Tongue\n{\n    /// <summary>How far the tongue reaches.</summary>\n    public static double Reach(double body)\n        => body / 3;\n}",
   "main": "using interop.csharp;\n\nimport Tongue.{Reach}\nimport csharp \"MathNet.Numerics.Precision\"\n\nprint(Precision.Round(Reach(10.0), 1));",
   "number": "10.0",
   "word": "Reach",
   "signature": "Reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "3.3",
   "add": "frog add csharp MathNet.Numerics"
  },
  "out": {
   "file": "Program.cs",
   "code": "using static Tongue.TongueLibrary;\n\nConsole.WriteLine($\"Her tongue: {Reach(10):F1} cm\");",
   "word": "Reach",
   "build": "frog build --lib --for csharp tongue.flet",
   "run": [
    "dotnet run --project pond"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0,
   "link": {
    "file": "Pond.csproj",
    "line": "<ProjectReference Include=\"../build/csharp/Tongue/Tongue.csproj\" />"
   }
  }
 },
 {
  "key": "c",
  "name": "C",
  "ink": "c",
  "in": {
   "file": "tongue.c",
   "code": "/** How far the tongue reaches. */\ndouble reach(double body) {\n    return body / 3;\n}",
   "main": "using interop.c;\n\nimport tongue.{reach}\nimport c \"math.h\" as math\n\nprint(math.round(reach(10.0) * 10.0) / 10.0);",
   "number": "10.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "3.3"
  },
  "out": {
   "file": "main.c",
   "code": "#include <stdio.h>\n#include \"tongue.h\"\n\nint main(void) {\n    tongue_runtime *froglet;\n    double reach;\n    tongue_runtime_create(&froglet);\n    tongue_reach(froglet, 10, &reach);\n    printf(\"Her tongue: %.1f cm\\n\", reach);\n}",
   "word": "tongue_reach",
   "build": "frog build --lib tongue.flet",
   "run": [
    "cc main.c -Ibuild build/libtongue.a -o main && ./main"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 1
  }
 },
 {
  "key": "cpp",
  "name": "C++",
  "ink": "c",
  "in": {
   "file": "tongue.cpp",
   "code": "#include \"tongue.h\"\n\ndouble reach(double body) {\n    return body / 3;\n}",
   "main": "using interop.c;\n\nimport tongue.{reach}\n\nprint(reach(12.0));",
   "number": "12.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "4",
   "header": "tongue.h"
  },
  "out": {
   "file": "main.cpp",
   "code": "#include <print>\n#include \"tongue.hpp\"\n\nint main() {\n    double cm = tongue::reach(10);\n    std::println(\"Her tongue: {:.1f} cm\", cm);\n}",
   "word": "reach",
   "build": "frog build --lib --for cpp tongue.flet",
   "run": [
    "c++ -std=c++23 -Ibuild/cpp/include main.cpp build/cpp/lib/libtongue.a -o main && ./main"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 1
  }
 },
 {
  "key": "go",
  "name": "Go",
  "ink": "go",
  "in": {
   "file": "tongue.go",
   "code": "package main\n\nimport \"C\"\n\n// How far the tongue reaches.\n//\n//export reach\nfunc reach(body float64) float64 {\n\treturn body / 3\n}\n\nfunc main() {}",
   "main": "using interop.c;\n\nimport tongue.{reach}\n\nprint(reach(12.0));",
   "number": "12.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "4",
   "make": "go build -buildmode=c-shared -o tongue.dylib tongue.go"
  },
  "out": {
   "file": "main.go",
   "code": "package main\n\nimport (\n\t\"fmt\"\n\n\t\"example.com/tongue\"\n)\n\nfunc main() {\n\tcm, _ := tongue.Reach(10)\n\tfmt.Printf(\"Her tongue: %.1f cm\\n\", cm)\n}",
   "word": "Reach",
   "build": "frog build --lib --for go tongue.flet",
   "run": [
    "go run ."
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 5,
   "link": {
    "file": "go.mod",
    "line": "replace example.com/tongue => ./build/go/tongue"
   }
  }
 },
 {
  "key": "swift",
  "name": "Swift",
  "ink": "swift",
  "in": {
   "file": "tongue.swift",
   "code": "/// How far the tongue reaches.\n@c public func reach(_ body: Double) -> Double {\n    body / 3\n}",
   "main": "using interop.c;\n\nimport tongue.{reach}\n\nprint(reach(12.0));",
   "number": "12.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "4",
   "make": "swiftc -parse-as-library -emit-library -emit-clang-header-path tongue.h tongue.swift -o libtongue.dylib"
  },
  "out": {
   "file": "main.swift",
   "code": "import Foundation\nimport Tongue\n\nlet cm = try reach(body: 10)\nprint(String(format: \"Her tongue: %.1f cm\", cm))",
   "word": "reach",
   "build": "frog build --lib --for swift tongue.flet",
   "run": [
    "swift run"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 1,
   "link": {
    "file": "Package.swift",
    "line": ".package(path: \"build/swift/Tongue\")"
   }
  }
 },
 {
  "key": "kotlin",
  "name": "Kotlin",
  "ink": "kotlin",
  "out": {
   "file": "Main.kt",
   "code": "import tongue.Tongue.reach\n\nfun main() {\n    println(\"Her tongue: %.1f cm\".format(reach(10.0)))\n}",
   "word": "reach",
   "build": "frog build --lib --for kotlin tongue.flet",
   "run": [
    "kotlinc -cp build/java/tongue.jar Main.kt -include-runtime -d main.jar && java -cp build/java/tongue.jar:main.jar MainKt"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0
  }
 },
 {
  "key": "php",
  "name": "PHP",
  "ink": "php",
  "out": {
   "file": "main.php",
   "code": "<?php\nrequire \"build/php/tongue/autoload.php\";\n\nuse function Tongue\\reach;\n\nprintf(\"Her tongue: %.1f cm\\n\", reach(10.0));",
   "word": "reach",
   "build": "frog build --lib --for php tongue.flet",
   "run": [
    "php main.php"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 1
  }
 },
 {
  "key": "ruby",
  "name": "Ruby",
  "ink": "ruby",
  "out": {
   "file": "main.rb",
   "code": "require \"tongue\"\n\nputs \"Her tongue: #{Tongue.reach(10.0).round(1)} cm\"",
   "word": "reach",
   "build": "frog build --lib --for ruby tongue.flet",
   "run": [
    "ruby -Ibuild/ruby/tongue/lib main.rb"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "#",
   "importLine": 0
  }
 },
 {
  "key": "zig",
  "name": "Zig",
  "ink": "zig",
  "in": {
   "file": "tongue.zig",
   "code": "/// How far the tongue reaches.\nexport fn reach(body: f64) f64 {\n    return body / 3;\n}",
   "main": "using interop.c;\n\nimport libtongue.{reach}\n\nprint(reach(12.0));",
   "number": "12.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "4",
   "make": "zig build-lib -dynamic -O ReleaseSafe tongue.zig",
   "header": "libtongue.h"
  },
  "out": {
   "file": "main.zig",
   "code": "const std = @import(\"std\");\nconst tongue = @import(\"tongue\");\n\npub fn main() !void {\n    std.debug.print(\"Her tongue: {d:.1} cm\\n\", .{try tongue.reach(10.0)});\n}",
   "word": "reach",
   "build": "frog build --lib --for zig tongue.flet",
   "run": [
    "zig fetch --save build/zig/tongue && zig build run"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 1
  }
 },
 {
  "key": "nim",
  "name": "Nim",
  "ink": "nim",
  "in": {
   "file": "tongue.nim",
   "code": "proc reach(body: cdouble): cdouble {.exportc, dynlib, cdecl.} =\n  ## How far the tongue reaches.\n  body / 3",
   "main": "using interop.c;\n\nimport libtongue.{reach}\n\nprint(reach(12.0));",
   "number": "12.0",
   "word": "reach",
   "signature": "reach(body: Float): Float",
   "doc": "How far the tongue reaches.",
   "run": "frog run main.flet",
   "prints": "4",
   "make": "nim c --app:lib -d:release tongue.nim",
   "header": "libtongue.h"
  },
  "out": {
   "file": "main.nim",
   "code": "import tongue\nimport std/strformat\n\necho &\"Her tongue: {reach(10.0):.1f} cm\"",
   "word": "reach",
   "build": "frog build --lib --for nim tongue.flet",
   "run": [
    "nim c -r --path:build/nim/tongue/src main.nim"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "#",
   "importLine": 0
  }
 },
 {
  "key": "lua",
  "name": "Lua",
  "ink": "lua",
  "out": {
   "file": "main.lua",
   "code": "local tongue = require(\"tongue\")\n\nprint((\"Her tongue: %.1f cm\"):format(tongue.reach(10.0)))",
   "word": "reach",
   "build": "frog build --lib --for lua tongue.flet",
   "run": [
    "LUA_CPATH=\"build/lua/?.so\" lua main.lua"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "--",
   "importLine": 0
  }
 },
 {
  "key": "dart",
  "name": "Dart",
  "ink": "dart",
  "out": {
   "file": "main.dart",
   "code": "import 'package:tongue/tongue.dart';\n\nvoid main() {\n  print('Her tongue: ${reach(10).toStringAsFixed(1)} cm');\n}",
   "word": "reach",
   "build": "frog build --lib --for dart tongue.flet",
   "run": [
    "dart pub get",
    "dart run main.dart"
   ],
   "prints": "Her tongue: 3.3 cm",
   "note": "//",
   "importLine": 0,
   "link": {
    "file": "pubspec.yaml",
    "line": "tongue: { path: build/dart/tongue }"
   }
  }
 }
]
