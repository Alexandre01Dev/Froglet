# Working on Froglet's sources

This page is for people who open the sources: where things are, and how to build and check them. To write programs in
Froglet, install `frog` instead: the [README](../README.md) shows how in five steps.

Froglet is a statically checked, gradually typed scripting language with a Java/Haxe-shaped syntax. Source files use
the `.flet` extension. The Froglet compiler, command line and virtual machine are built here from Froglet.
The archived .NET solution and its tests are recoverable from the
[pinned bootstrap commit](../Tools/FrogCliSelfHost/bootstrap/managed.rev).
See [native build, limitations and recovery](../HANDOVER-native.md) before choosing a toolchain.

Froglet calls C, C++, Rust, Python, Java, C#, Go, Swift, Zig and Nim, and is made into a package for them and for Kotlin,
JavaScript, TypeScript, Ruby, PHP and Lua: [every language and format](froglet/languages.md).

`frog` is the one command-line tool: it creates, runs, checks, tests and builds projects, and manages packages.

## Repository layout

| Path | What it is |
|---|---|
| `Tools/FletSelfHost/`, `Tools/Ccmel/` | Compiler, standard modules and compiler driver |
| `Tools/FrogCliSelfHost/` | CLI, language server, debugger, MCP and package client |
| `Tools/FletVm/` | Bytecode virtual machine and companion libraries |
| `Tools/FletLlvm/`, `Tools/FletJvm/`, `Froglet/Native/` | Back ends and native runtime |
| `Editors/` | VS Code, JetBrains and Neovim support, and the language registry (`Editors/Languages`) |
| `Web/` | The WebAssembly playground |
| `Examples/` | Example programs, packages and libraries for other languages |
| `Tests/` | Conformance data, differential corpus and fixtures. Managed test runners live at aa94f6bcfba4. |
| `Docs/`, `docs/` | The guide, the generated reference (`Docs/index.html`) and design notes |
| `EngineContracts/` | A snapshot of FrogEngine's `core` and `studio` contracts, read by the tooling ([README](../EngineContracts/README.md)) |
| `FROGLET_SPEC.md` | The language specification |

## Building and testing

Use a native seed (a `frog` that already works), Clang, a full Git clone, Bash, Node, Python 3 and GNU timeout
(gtimeout works). Choose a new absolute output directory and keep it outside this tree.

```bash
export FROG=/absolute/path/to/native/frog
export OUT="$(mktemp -d)/check"
bash scripts/check.sh
```

The check reports each stage, including any unresolved CLI differences. Read `$OUT/results.tsv` and the logs.
See [recovery](../HANDOVER-native.md) for NuGet hosts, the managed registry and the original playground.
If no seed is available, follow the [C# bootstrap instructions](../Tools/FrogCliSelfHost/bootstrap/README.md).
See [profiling](froglet/profiling.md), [optional packages](froglet/optional-packages.md)
and [application exports](froglet/application-exports.md).

Packaging the native compiler and VM uses `installer/release/build-release.sh`.

## Licences of a change

[LICENSE](../LICENSE) lists which path is under which licence, and [CONTRIBUTING.md](../CONTRIBUTING.md) says what can be
sent today. For a contribution to one of the seven current LilyFrame packages, read the
[LilyFrame CLA 2.1](../Packages/lilyframe/CLA.md) and the
[submission instructions](../Packages/lilyframe/README.md#contributing-to-the-shared-code). This agreement applies only to
those LilyFrame contributions here. For other paths, unless you explicitly state otherwise, a contribution intentionally
submitted for inclusion is licensed under the licence of the path it changes, without any additional terms or conditions.
