# Froglet documentation site: map of the parts

2026-12-06. Each part is a book of its own, like doc.rust-lang.org. Page ids are the paths under `Site/content/`
without the extension; the coverage matrix (`Site/coverage/`) points every feature at one of them.

Every page states its level (beginner, intermediate, advanced, internals) and its prerequisites. Every code block
runs: on the page through the `<CodeRun>` component (frogpkg package from the code-runner work, contract
markup `data-coderun="2"`, see `coderun-design.md` §4; expectations are stdout, or an exit status and diagnostic
codes such as `expect=FLET1739 exit=1`), and in the site's build through that component's C# runner core (`frog coderun check`), so the
page and the build share one semantics; a broken example fails the build.

| Part | Path | Rust's counterpart | Content |
|---|---|---|---|
| The Froglet Book | `book/` | The Rust Programming Language | A tutorial from zero: install, first program, a project, the language chapter by chapter, two full projects (a command-line tool, a fletx app), appendices |
| By Example | `by-example/` | Rust by Example | Short runnable programs, one topic per page, every value shown |
| Cookbook | `cookbook/` | Rust Cookbook | Tasks: read a file, parse JSON, serve HTTP, run a process, measure time, call C, draw a UI, publish a package |
| Language Reference | `reference/` | The Rust Reference | Lexical structure, items, expressions, statements, patterns, types, modules, memory model, attributes, events, concurrency, grammar; semantics per tier |
| Diagnostics index | `reference/diagnostics/` | Rust error codes index | One page per code family, one entry per code (FLET*, FLETC*, FLW*), generated from `frog explain --json`; the failing and fixed programs run |
| Standard library | `std/` | std docs | Every `std.*` module, rendered from the bundled std packages' frogdoc packages |
| Toolchain | `tools/` | The Cargo Book, rustup, rustdoc | `frog` (every command and flag), `project.pad`, frogpkg, packages and packs, private registries, tool commands, installers, editors (VS Code, JetBrains, Neovim), the language server, the debugger, `frog explain`, `frog trace`, frog-docs, Tadpole |
| FFI and embedding | `ffi/` | The Rustonomicon | `extern` blocks, type mapping, ownership across the boundary, callbacks, `frog bind`, `frog build --lib` and the C ABI, embedding Froglet in C, C#, Rust hosts, what can go wrong |
| Backends | `backends/` | rustc book (targets) | VM bytecode, IL (.NET), native (Froglet to C), JavaScript, WebAssembly: what each runs, limits, codes, performance |
| UI | `ui/` | (none) | `.fletx`, MOSS, `std.ui`, signals and stores, LilyFrame and FrogLight, site mode, `lilyframe.*` packages, Scalpel as a case study |
| Web | `web/` | wasm-bindgen guide | The DOM API, the web target, the playground, embedding protocol |
| Security | `security/` | (none) | Capabilities, `forbid`, runtime grants, supply chain (lock, signatures, cooldown, look-alikes), mods (`.fletmod`), sandboxes |
| Platforms | `platforms/` | rustc platform support | Windows, macOS, Linux, Android, iOS, web; `platforms`, `expect`/`actual`, `when platform`, `lily-mp-*` packs |
| Language workbench | `workbench/` | (none) | `.fgram` grammars, `use syntax`, lowering, `frog lower`, editor support for new languages |
| Performance and memory | `perf/` | The Rust Performance Book | The memory model in practice, allocators, benchmarks, Tracy, the black box, frog-memory, GPU (`@gpu`) |
| Self-hosting | `selfhost/` | rustc dev guide | The stages of the compiler written in Froglet |
| LilyFrame | `lilyframe/` | (none) | The engine under Froglet's UI: architecture, its C APIs (the `lilyframe.*` packages), the page compiler, rendering, the web platform for page scripts, security, performance, testing, history |
| Learn Froglet (beginners) | `learn/` | (none) | For people who have never programmed: plain language, progressive lessons, exercises whose solutions run, every term in the glossary |
| Coming from… | `from/` | (none) | Froglet for Python, JavaScript, C#, Rust and C++ programmers: what maps to what, what differs |
| Learn by building | `build/` | (none) | Four projects end to end: a small game on FrogEngine, a desktop app in fletx and MOSS, a command-line tool, a library published on frogpkg |
| How Froglet works | `internals/` | rustc dev guide | The pipeline end to end (loading, lexer and markup lowering, parser, checker, lowering, bytecode and VM, IL, native C and its runtime, web build), value representation and memory, capability enforcement, resolver and lock, frogpkg, the language server, the workbench, self-hosting, FFI glue, how LilyFrame hosts fletx and MOSS; diagrams and links into the source |
| How Froglet was made | `history/` | (none) | The story and the decisions, with dates, from the commit history, plans, handovers and the decision log: why each big choice, what was tried and dropped. No private data |
| Changelog | `changelog/` | RELEASES.md | One page per Froglet version, from the commit history |
| Glossary | `glossary` | (none) | Every term the site uses |
| Search | `search` | mdBook search | Offline index of every page and every std symbol |
