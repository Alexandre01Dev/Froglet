# The Froglet compiler written in Froglet, compared with the C# one

Tools/FletSelfHost ports the C# compiler of Froglet (Froglet/) to Froglet. It keeps the C# structure: one file per C#
file where Froglet allows it, the same algorithms, the same diagnostics and the same output. This file records how far
the port has gone, how close it is to the C# compiler, and how they compare in size and speed. GAPS.md lists what
Froglet could not express.

## Status

| Stage | C# | Ported | Parity |
|---|---|---|---|
| Text and diagnostics | Froglet/Text, Froglet/Diagnostics (Diagnostic, DiagnosticBag) | yes | through the lexer and parser dumps |
| Lexer | Froglet/Lexing | yes | identical tokens and diagnostics on every corpus below |
| Parser and syntax tree | Froglet/Parsing, Froglet/Syntax, Extensions/FletActiveSyntaxSet, FletPackageModel, FletPackageLimits | yes | identical trees and diagnostics on every corpus below |
| Bytecode compiler | Froglet/Compilation (BytecodeCompiler*), SourceModuleGraph, FletExternGlueSynthesis, Froglet/Bytecode | not yet | — |

Not ported from the front end: FletAnalyzerDiagnostic, FletProviderDiagnostic and FletProviderDiagnosticMapper (the
analyzer and module-provider plumbing), FletActiveSyntaxSet.Create (it needs the package reader, which comes with the
bytecode stage), and FletPackageNames. The parser's extension paths (`use`-activated syntax) are ported, but nothing
exercises them yet, because every corpus parses with no active extension.

## Parity

Both compilers print a canonical dump of each input. The C# side is Tests/Froglet.Tests/SelfHost/FletSelfHostDump.cs,
and the Froglet side is Dump/DumpWriter.flet and Dump/TreeDump.flet. Two dumps are equal exactly when the compilers
agree.

- **Lex dump:** one line per token (kind, position, length, text, value), with interpolation parts nested under their
  token. Then the diagnostics: code, span, line:column and message.
- **Parse dump:** the tree, one line per node (class, kind, span) and one line per public property, in the order C#
  reflection gives them. Then the diagnostics.

| Corpus | Files | Lex | Parse |
|---|---|---|---|
| Every .flet file of the repository (examples, corpus programs, the port itself) | 384 | 384 identical | 384 identical |
| Every string literal of Tests/Froglet.Tests, as a source file (regular, verbatim and raw literals; 8 characters or more; deduplicated) | 6,504 | 6,504 identical | 6,504 identical |
| Edge cases for the lexer, plus one file per line of them | 30 | 30 identical | 30 identical |
| FletSelfHostParityTests.MalformedSources: an input per error path of the lexer and the parser | 48 | 48 identical | 48 identical |

No divergence was left unexplained, because there was none at the end. The divergences found during the port were
mistakes in the port, fixed in the port.

`FletSelfHostParityTests` (xUnit) keeps the repository corpus, the malformed inputs and a check of the Unicode tables
(§7 of GAPS.md) in the test suite. It compiles a call of Driver.flet's `runList` and runs it in the test process on the
virtual machine.

## Size

Lines per file, comments and blank lines included, C# against Froglet. The port mostly keeps one file per C# file.
Where Froglet forced a merge (GAPS.md §13), the C# lines are summed.

| C# | Lines | Froglet | Lines | Ratio |
|---|---:|---|---:|---:|
| Text/TextSpan.cs | 14 | Text/TextSpan.flet | 23 | 1.64 |
| Text/TextPosition.cs | 3 | Text/TextPosition.flet | 11 | 3.67 |
| Text/SourceText.cs | 136 | Text/SourceText.flet | 168 | 1.24 |
| Diagnostics/Diagnostic.cs | 33 | Diagnostics/Diagnostic.flet | 48 | 1.45 |
| Diagnostics/DiagnosticBag.cs | 28 | Diagnostics/DiagnosticBag.flet | 31 | 1.11 |
| Lexing/Lexer.cs | 553 | Lexing/Lexer.flet | 535 | 0.97 |
| Lexing/UnitLiteralTokenValue.cs | 19 | Lexing/UnitLiteralTokenValue.flet | 13 | 0.68 |
| Lexing/InterpolatedStringTokenValue.cs | 16 | Lexing/InterpolatedStringTokenValue.flet | 36 | 2.25 |
| Syntax/SyntaxKind.cs | 192 | Syntax/SyntaxKind.flet | 184 | 0.96 |
| Syntax/SyntaxFacts.cs | 78 | Syntax/SyntaxFacts.flet | 92 | 1.18 |
| Syntax/SyntaxToken.cs | 24 | Syntax/SyntaxToken.flet | 21 | 0.88 |
| Syntax/SyntaxTree.cs | 47 | Syntax/SyntaxTree.flet | 43 | 0.91 |
| Syntax/*.cs, the 20 node files (SyntaxNodes.cs 1,271, AsyncLoweredSyntax.cs 182, ExtensionSyntaxNodes.cs 120, ExternBlockSyntax.cs 112, …) | 2,401 | Syntax/SyntaxNodes.flet | 2,909 | 1.21 |
| Parsing/Parser.cs and its 14 partial files | 3,442 | Parsing/Parser.flet | 3,286 | 0.95 |
| Extensions/FletActiveSyntaxSet.cs | 223 | Extensions/FletActiveSyntaxSet.flet (without Create) | 149 | — |
| Extensions/FletPackageModel.cs | 196 | Extensions/FletPackageModel.flet | 362 | 1.85 |
| Extensions/FletPackageLimits.cs | 276 | Extensions/FletPackageLimits.flet (without FletPackageNames) | 93 | — |
| **Ported files, comparable rows** | **7,182** | | **7,762** | **1.08** |

Code that exists only because Froglet lacks a library function, with no C# file to compare:

| Froglet | Lines | Stands in for |
|---|---:|---|
| Host/Chars.flet | 167 | `string[i]`, char.IsLetter / IsDigit, Encoding.UTF8 |
| Host/UnicodeTables.flet | 77 | System.Char's Unicode data (generated) |
| Host/Files.flet | 85 | File.ReadAllText / WriteAllText, Environment |
| Host/Numbers.flet | 64 | long.TryParse, double.TryParse |
| Host/StringBuilder.flet | 58 | StringBuilder, string.Join |
| Runtime/FletTypeFacts.flet | 109 | the part of Runtime/FletTypeFacts.cs the parser calls |
| Dump/*.flet, Driver.flet, main.flet | 277 | the test harness (FletSelfHostDump.cs on the C# side) |

The Froglet files are about as long as the C# ones. Three things make them longer:

- Every `if` body takes braces.
- Records with members become classes with constructors (GAPS.md §4).
- Every node lists its properties by hand (§20).

Two things make them shorter:

- Braces open on the same line rather than on their own.
- There are no `using` lines, though import lines replace some of them.

## Speed

Machine: AMD Ryzen 7 5700X3D (8 cores), 32 GB, Windows 11, .NET 10.0.102. These are first measurements, one run each,
taken from the parity harness. They are not medians. The timing pass, with medians on the VM, IL and native tiers,
will be run as one block once the bytecode compiler is ported.

| Work | C# compiler (in process) | Froglet compiler on the VM (`frog run`, compile included) |
|---|---:|---:|
| Lex the 383 repository files | 0.4 s | 8.7 s |
| Lex and parse the 383 repository files | 1.2 s | 40 s |
| Lex the 6,152 test literals | 2.8 s | 69 s |
| Lex and parse the 6,152 test literals | 3.7 s | 91 s |

## What was hard to express

- **Characters.** The lexer works on UTF-16 code units it decodes itself (GAPS.md §1). Every character comparison
  becomes an Int comparison, and each carries a comment naming the character.
- **No partial classes and no import cycles.** The parser's 15 files became one class, and the 19 node files became one
  file (§13).
- **Reflection.** The parse dump walks properties in reflection's order. 96 node classes list theirs by hand, checked
  against reflection over Froglet.dll (§20).
- **Typing empty collections and sibling branches.** `[]`, `{}` and `if` expressions over sibling node types needed
  typed locals (§22, §25).
- **Line breaks inside parameter lists** are an error, so every signature sits on one line (§21).
- **A bug in the Froglet VM.** Int `>` compares through `double`, so the 19-digit overflow check of `long.TryParse` had
  to compare digits.
