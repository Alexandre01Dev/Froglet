# Froglet

Froglet is a statically checked, gradually typed scripting language with a Java/Haxe-shaped syntax. Source files use
the `.flet` extension. One front end feeds several back ends: a bytecode virtual machine, dynamic .NET IL, native C
(compiled with the system's C compiler) and JavaScript for the web. FrogEngine uses it for game scripts and LilyFrame
for page logic, but the language and its tools depend on neither.

`frog` is the one command-line tool: it creates, runs, checks, tests and builds projects, and manages packages.

## Repository layout

| Path | What it is |
|---|---|
| `Froglet/` | The compiler, the virtual machine, the IL and C back ends, hosting APIs and the standard library (NuGet package `Froglet`) |
| `Froglet.InterfaceModel/` | The `.fleti` interface model shared with the source generators (package `Froglet.InterfaceModel`) |
| `Froglet.Generators/` | Source generators for C# hosts (package `Froglet.Sdk`) |
| `Froglet.Js/` | The JavaScript back end (`frog build --target web`) |
| `Froglet.Fory/` | Apache Fory wire format and the JSON, binary and raw codecs |
| `Froglet.Packages/`, `Froglet.Packages.Native/` | Packages, the lock file, the supply-chain checks, native libraries per platform |
| `Froglet.DebugAdapter/` | The debugger: VM hooks and a Debug Adapter Protocol server |
| `Tools/FrogCli/` | `frog`, the command-line tool (`Tools/FrogletCli` is the old `froglet` name, forwarding to it) |
| `Tools/FrogletLanguageServer/` | `froglet-lsp`, the language server |
| `Tools/FrogletMcp/` | The MCP server for coding agents |
| `Tools/FrogletBenchmarks/`, `Tools/FrogletNativeCoverage/` | The benchmark suite (against C# and hand-written C) and the native back end's coverage report |
| `Editors/` | VS Code, JetBrains and Neovim support, and the language registry (`Editors/Languages`) |
| `Web/` | The WebAssembly playground |
| `Examples/` | Example programs, packages and libraries for other languages |
| `Tests/` | The test suites (`Froglet.Tests`, `Froglet.Js.Tests`, `Froglet.LanguageServer.Tests`, `Froglet.Mcp.Tests`) and the differential corpus |
| `Docs/`, `docs/` | The guide, the generated reference (`Docs/index.html`) and design notes |
| `EngineContracts/` | A snapshot of FrogEngine's `core` and `studio` contracts, read by the tooling ([README](EngineContracts/README.md)) |
| `FROGLET_SPEC.md` | The language specification |

## Building and testing

Requires the .NET 10 SDK. The native back end's tests also need a C compiler (`cc`, `gcc` or `clang`); the
JavaScript tests need Node.js.

```bash
dotnet build Froglet.sln
dotnet test Tests/Froglet.Tests
dotnet test Tests/Froglet.Js.Tests
dotnet test Tests/Froglet.LanguageServer.Tests
dotnet test Tests/Froglet.Mcp.Tests
```

The language server's MOSS support (`.moss` style sheets) comes from LilyFrame's style compiler,
`src/LilyFrame.Style` in the `lilyframe` repository. Point `LILYFRAME_ROOT` (or `-p:LilyFrameRoot=`) at a LilyFrame
checkout to build it in; without one, the server builds without MOSS (`.moss` files keep their grammar only).

```bash
LILYFRAME_ROOT=../lilyframe dotnet build Froglet.sln
```

Run a program:

```bash
dotnet run --project Tools/FrogCli -- run Examples/Froglet/hello.flet
```

## Packages

`Froglet`, `Froglet.InterfaceModel` and `Froglet.Sdk` are NuGet packages; hosts such as FrogEngine consume them
rather than the source. A local preview build:

```bash
mkdir -p ../froglet-feed
scripts/pack-local.sh --output ../froglet-feed --version 0.2.0-preview.1
```

`docs/froglet-packaging.md` describes the packages and how a host consumes them.

## License

Licensed under either of

- Apache License, Version 2.0 ([LICENSE-APACHE](LICENSE-APACHE) or <http://www.apache.org/licenses/LICENSE-2.0>)
- MIT license ([LICENSE-MIT](LICENSE-MIT) or <http://opensource.org/licenses/MIT>)

at your option.

### Contribution

Unless you explicitly state otherwise, any contribution intentionally submitted for inclusion in the work by you, as
defined in the Apache-2.0 license, shall be dual licensed as above, without any additional terms or conditions.
