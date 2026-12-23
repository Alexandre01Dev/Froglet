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
   "code": "from wheel import turn\n\nprint(f\"One turn: {turn(0.35):.2f} m\")",
   "sortie": "One turn: 2.20 m",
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
   "code": "#include <stdio.h>\n#include \"wheel.h\"\n\nint main(void) {\n    wheel_runtime *froglet;\n    double meters;\n    wheel_runtime_create(&froglet);\n    wheel_turn(froglet, 0.35, &meters);\n    printf(\"One turn: %.2f m\\n\", meters);\n}",
   "sortie": "One turn: 2.20 m",
   "mot": "wheel_turn"
  }
 }
]
