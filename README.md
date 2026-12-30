# Froglet

Froglet is a statically checked, gradually typed scripting language with a Java/Haxe-shaped syntax. Source files use
the `.flet` extension. One front end feeds several back ends: a bytecode virtual machine, dynamic .NET IL, native C
(compiled with the system's C compiler) and JavaScript for the web. FrogEngine uses it for game scripts and LilyFrame
for page logic, but the language and its tools depend on neither.

Froglet calls C, C++, Rust, Python, Java, C#, Go, Swift, Zig and Nim, and is made into a package for them and for Kotlin, JavaScript, TypeScript, Ruby, PHP
and Lua: [every language and format](Docs/froglet/languages.md).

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

## The public copy

`Tools/PublicCopy/public-copy.sh` rebuilds, in a local folder, the copy of this repository that would be published:
the tracked files of one commit, without history, minus the judges and blind material, the private libraries, the
Froglet code that is not verified, and the examples that use a trap of the AI-first plan that is not ruled "keep".
It publishes nothing: publishing waits for the author's decision on where, under which licence and which libraries
stay private. The rulings are `Tools/PublicCopy/rulings.txt`; `Tools/PublicCopy/README.md` has the details.

```bash
FROG=/tmp/natfrog/frog-74359c53 bash Tools/PublicCopy/public-copy.sh --out /tmp/public-copy/copy
FROG=/tmp/natfrog/frog-74359c53 bash Examples/public-copy/run.sh      # the same on a small repository
FROG=/tmp/natfrog/frog-74359c53 bash Tools/PublicCopy/tests/public_copy.sh /tmp/public-copy-test
```

On the agents machine (2026-12-19) a run takes 100 s and keeps 11,178 of 15,833 files; the test passes 20 of 20
checks. `HANDOVER-public-copy.md` has the counts and what is not done.

## License

Froglet is licensed in two parts (the author's decision of 2026-12-19). [LICENSE](LICENSE) lists which path is under
which licence; a `LICENSE` file inside a folder says the same for that folder.

- **The tools** that build, check, edit or analyse programs (the compilers, `frog`, the language server, the debug
  adapter, the MCP server, the editor extensions, the evals and benchmarks, the installers' tooling, the scripts):
  the Mozilla Public License, Version 2.0 ([LICENSE-MPL](LICENSE-MPL) or <https://mozilla.org/MPL/2.0/>),
  `SPDX-License-Identifier: MPL-2.0`.
- **What ends up inside a user's program or is needed to run it** (the runtimes and virtual machines, the standard
  library, Froglet’s own packages), and the examples, starters, documentation and site: either of
  - Apache License, Version 2.0 ([LICENSE-APACHE](LICENSE-APACHE) or <http://www.apache.org/licenses/LICENSE-2.0>)
  - MIT license ([LICENSE-MIT](LICENSE-MIT) or <http://opensource.org/licenses/MIT>)

  at your option, `SPDX-License-Identifier: MIT OR Apache-2.0`.

The [LilyFrame packages](Packages/lilyframe/README.md#licences) have separate terms. The current packages offer
AGPL-3.0-only, Community or Enterprise. The two packages in `Packages/lilyframe/legacy/` retain their MIT terms.
Third-party components keep their own licences.

### Contribution

Froglet's code does not take outside changes for now. Syntax suggestions, reports, ideas and packages of your own are
welcome: [CONTRIBUTING.md](CONTRIBUTING.md) says how. For the changes that the author asks for, the rules are these.

For a contribution to one of the seven current LilyFrame packages, read the
[LilyFrame CLA 2.1](Packages/lilyframe/CLA.md) and the [submission instructions](Packages/lilyframe/README.md#contributing-to-the-shared-code).
This agreement applies only to those LilyFrame contributions here.

For other paths, unless you explicitly state otherwise, a contribution intentionally submitted for inclusion
is licensed under the licence of the path it changes, as above, without any additional terms or conditions.
