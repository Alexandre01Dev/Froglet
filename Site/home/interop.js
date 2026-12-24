// Ecrit par ../fais-interop.py : des programmes lances sur ce Mac, avec le frog de claude/interop-zero-config-e4e5f1
export const ROUE_FLET = "import std.math.{PI}\n\n/// How far a wheel rolls in one turn.\nexport fun turn(radius: Float): Float {\n    return 2.0 * PI * radius;\n}"
export const INTEROP = [
 {
  "cle": "java",
  "nom": "Java",
  "langue": "java",
  "in": {
   "fichier": "Wheel.java",
   "code": "public class Wheel {\n    /** How far a wheel goes in one turn. */\n    public static double turn(double radius) {\n        return 2 * Math.PI * radius;\n    }\n}",
   "main": "import Wheel.{turn}\n\nprint(turn(0.3));",
   "faux": "import Wheel.{turn}\n\nprint(turn(\"0.3\"));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel goes in one turn.",
   "origine": "public static double turn(double radius)",
   "faute": "Ligne 3 : Argument for parameter 'radius' expects 'Float', but received 'String'.",
   "mot": "turn"
  },
  "out": {
   "fichier": "Main.java",
   "code": "import static wheel.Wheel.turn;\n\nvoid main() {\n    IO.println(\"One turn: %.2f m\".formatted(turn(0.3)));\n}",
   "commande": "frog build --lib --for java wheel.flet",
   "lance": "java -cp build/java/wheel.jar Main.java",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 },
 {
  "cle": "rust",
  "nom": "Rust",
  "langue": "rust",
  "in": {
   "fichier": "wheel.rs",
   "code": "use std::f64::consts::PI;\n\n/// How far a wheel goes in one turn.\npub fn turn(radius: f64) -> f64 {\n    2.0 * PI * radius\n}",
   "main": "import wheel.{turn}\n\nprint(turn(0.3));",
   "faux": "import wheel.{turn}\n\nprint(turn(\"0.3\"));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel goes in one turn.",
   "origine": "pub fn turn(radius: f64) -> f64",
   "faute": "Ligne 3 : Argument for parameter 'radius' expects 'Float', but received 'String'.",
   "mot": "turn"
  },
  "out": {
   "fichier": "src/main.rs",
   "code": "fn main() -> Result<(), wheel::Error> {\n    println!(\"One turn: {:.2} m\", wheel::turn(0.3)?);\n    Ok(())\n}",
   "commande": "frog build --lib --for rust wheel.flet",
   "lance": "cargo run --quiet",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 },
 {
  "cle": "python",
  "nom": "Python",
  "langue": "python",
  "in": {
   "fichier": "wheel.py",
   "code": "from math import pi\n\n\ndef turn(radius: float) -> float:\n    \"\"\"How far a wheel goes in one turn.\"\"\"\n    return 2 * pi * radius",
   "main": "import wheel.{turn}\n\nprint(turn(0.3));",
   "faux": "import wheel.{turn}\n\nprint(turn(\"0.3\"));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel goes in one turn.",
   "origine": "def turn(radius: float) -> float:",
   "faute": "Ligne 3 : Argument for parameter 'radius' expects 'Float', but received 'String'.",
   "mot": "turn"
  },
  "out": {
   "fichier": "main.py",
   "code": "from wheel import turn\n\nprint(f\"One turn: {turn(0.3):.2f} m\")",
   "commande": "frog build --lib --for python wheel.flet",
   "lance": "PYTHONPATH=build/python python3 main.py",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 },
 {
  "cle": "javascript",
  "nom": "JavaScript",
  "langue": "js",
  "out": {
   "fichier": "main.mjs",
   "code": "import { turn } from \"wheel\";\n\nconsole.log(`One turn: ${turn(0.3).toFixed(2)} m`);",
   "commande": "frog build --lib --for javascript wheel.flet",
   "lance": "npm install ./build/javascript/wheel && node main.mjs",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 },
 {
  "cle": "csharp",
  "nom": "C#",
  "langue": "cs",
  "in": {
   "fichier": "Wheel.cs",
   "code": "public static class Wheel\n{\n    /// <summary>How far a wheel goes in one turn.</summary>\n    public static double Turn(double radius) => 2 * Math.PI * radius;\n}",
   "main": "import Wheel.{Turn}\n\nprint(Turn(0.3));",
   "faux": "import Wheel.{Turn}\n\nprint(Turn(\"0.3\"));",
   "sortie": "1.8849555921538759",
   "signature": "Turn(radius: Float): Float",
   "doc": "How far a wheel goes in one turn.",
   "origine": "public static double Turn(double radius) => 2 * Math.PI * radius;",
   "faute": "Ligne 3 : Argument for parameter 'radius' expects 'Float', but received 'String'.",
   "mot": "Turn"
  },
  "out": {
   "fichier": "ride/Program.cs",
   "code": "using static Wheel.WheelLibrary;\n\nConsole.WriteLine($\"One turn: {Turn(0.3):F2} m\");",
   "commande": "frog build --lib --for csharp wheel.flet",
   "lance": "dotnet run --project ride",
   "sortie": "One turn: 1.88 m",
   "mot": "Turn"
  }
 },
 {
  "cle": "c",
  "nom": "C",
  "langue": "c",
  "in": {
   "fichier": "wheel.c",
   "code": "#include <math.h>\n\n/** How far a wheel goes in one turn. */\ndouble turn(double radius) {\n    return 2 * M_PI * radius;\n}",
   "main": "import wheel.{turn}\n\nprint(turn(0.3));",
   "faux": "import wheel.{turn}\n\nprint(turn(\"0.3\"));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel goes in one turn.",
   "origine": "double turn(double radius)",
   "faute": "Ligne 3 : Argument for parameter 'radius' expects 'Float', but received 'String'.",
   "mot": "turn"
  },
  "out": {
   "fichier": "main.c",
   "code": "#include <stdio.h>\n#include \"wheel.h\"\n\nint main(void) {\n    wheel_runtime *froglet;\n    double meters;\n    wheel_runtime_create(&froglet);\n    wheel_turn(froglet, 0.3, &meters);\n    printf(\"One turn: %.2f m\\n\", meters);\n}",
   "commande": "frog build --lib wheel.flet",
   "lance": "cc main.c -Ibuild build/libwheel.a -o main && ./main",
   "sortie": "One turn: 1.88 m",
   "mot": "wheel_turn"
  }
 },
 {
  "cle": "cpp",
  "nom": "C++",
  "langue": "c",
  "in": {
   "fichier": "wheel.cpp",
   "code": "#include <cmath>\nextern \"C\" {\n#include \"wheel.h\"\n}\n\ndouble turn(double radius) {\n    return 2 * M_PI * radius;\n}",
   "main": "import wheel.{turn}\n\nprint(turn(0.3));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel rolls in one turn.",
   "mot": "turn",
   "entete": "wheel.h"
  },
  "out": {
   "fichier": "main.cpp",
   "code": "#include \"wheel.hpp\"\n#include <cstdio>\n\nint main() {\n    std::printf(\"One turn: %.2f m\\n\", wheel::turn(0.3));\n}",
   "commande": "frog build --lib --for cpp wheel.flet",
   "lance": "c++ -std=c++17 -Ibuild/cpp/include main.cpp build/cpp/lib/libwheel.a -o main && ./main",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 },
 {
  "cle": "go",
  "nom": "Go",
  "langue": "go",
  "in": {
   "fichier": "wheel.go",
   "code": "package main\n\nimport (\"C\"; \"math\")\n\n// How far a wheel rolls in one turn.\n//export turn\nfunc turn(radius float64) float64 { return 2 * math.Pi * radius }\nfunc main() {}",
   "main": "import libwheel.{turn}\n\nprint(turn(0.3));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel rolls in one turn.",
   "mot": "turn",
   "prepare": "go build -buildmode=c-shared -o libwheel.dylib wheel.go"
  },
  "out": {
   "fichier": "main.go",
   "code": "package main\n\nimport (\n\t\"fmt\"\n\n\t\"example.com/wheel\"\n)\n\nfunc main() {\n\tmeters, _ := wheel.Turn(0.3)\n\tfmt.Printf(\"One turn: %.2f m\\n\", meters)\n}",
   "commande": "frog build --lib --for go wheel.flet",
   "lance": "go run .",
   "sortie": "One turn: 1.88 m",
   "mot": "Turn"
  }
 },
 {
  "cle": "swift",
  "nom": "Swift",
  "langue": "swift",
  "in": {
   "fichier": "wheel.swift",
   "code": "/// How far a wheel rolls in one turn.\n@c public func turn(_ radius: Double) -> Double {\n    2 * .pi * radius\n}",
   "main": "import libwheel.{turn}\n\nprint(turn(0.3));",
   "sortie": "1.8849555921538759",
   "signature": "turn(radius: Float): Float",
   "doc": "How far a wheel rolls in one turn.",
   "mot": "turn",
   "prepare": "swiftc -parse-as-library -emit-library -emit-clang-header-path libwheel.h wheel.swift -o libwheel.dylib"
  },
  "out": {
   "fichier": "Sources/Ride/main.swift",
   "code": "import Wheel\n\nlet meters = try turn(radius: 0.3)\nprint(\"One turn: \\((meters * 100).rounded() / 100) m\")",
   "commande": "frog build --lib --for swift wheel.flet",
   "lance": "swift run --quiet",
   "sortie": "One turn: 1.88 m",
   "mot": "turn"
  }
 }
]
