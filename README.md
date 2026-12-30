# Froglet

Froglet is a statically checked, gradually typed scripting language with a Java/Haxe-shaped syntax. Source files use
the `.flet` extension. This branch builds the Froglet compiler, CLI and virtual machine from Froglet.
The archived .NET solution and its tests are recoverable from the [pinned bootstrap commit](Tools/FrogCliSelfHost/bootstrap/managed.rev).
See [native build, limitations and recovery](HANDOVER-native.md) before choosing a toolchain.

Froglet calls C, C++, Rust, Python, Java, C#, Go, Swift, Zig and Nim, and is made into a package for them and for Kotlin, JavaScript, TypeScript, Ruby, PHP
and Lua: [every language and format](Docs/froglet/languages.md).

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
| `EngineContracts/` | A snapshot of FrogEngine's `core` and `studio` contracts, read by the tooling ([README](EngineContracts/README.md)) |
| `FROGLET_SPEC.md` | The language specification |

## Building and testing

Use a native seed, Clang, a full Git clone, Bash, Node, Python 3 and GNU timeout (gtimeout works).
Choose a new absolute output directory and keep it outside this tree.

```bash
export FROG=/absolute/path/to/native/frog
export OUT="$(mktemp -d)/check"
bash scripts/check.sh
```

The check reports each stage, including any unresolved CLI differences. Read `$OUT/results.tsv` and the logs.
See [recovery](HANDOVER-native.md) for NuGet hosts, the managed registry and the original playground.
If no seed is available, follow the [C# bootstrap instructions](Tools/FrogCliSelfHost/bootstrap/README.md).
See [profiling](Docs/froglet/profiling.md), [optional packages](Docs/froglet/optional-packages.md)
and [application exports](Docs/froglet/application-exports.md).

Packaging the native compiler and VM uses `installer/release/build-release.sh`.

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
