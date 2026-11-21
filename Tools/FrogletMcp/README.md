# Froglet MCP server (`frog mcp`) and `frog ai skills`

The tools that let an AI agent write Froglet with the same feedback an editor gets
(LILLYFRAME_PLAN.md, Part F4).

- **`frog mcp`** serves the [Model Context Protocol](https://modelcontextprotocol.io) on standard input and
  output. An MCP client (Claude Code, for one) starts it; nobody runs it by hand.
- **`frog ai skills`** writes `.agents/skills/froglet/SKILL.md` (how to write Froglet in this project) and a
  `.mcp.json` that registers the server.

## One engine

This library (`Froglet.LanguageServer.Mcp`) compiles the language server's analysis core from the server's own
sources — `Language/`, `Documents/`, `Engine/`, `Analysis/FrogletAnalyzer.cs`, `Workspace/WorkspaceIndex.cs` — as
the WASM playground does. There is no second compiler: `frog_check` is `FrogletAnalyzer.Analyze`, navigation is
`LanguageFeatures` and `WorkspaceIndex`, and the tools that run code (`frog_test`, `frog_verify_snippet`) compile with
`FletCompilation` and run on `FletVirtualMachine`. The OmniSharp protocol layer is not linked; the one OmniSharp
call of `WorkspaceIndex` is compiled out by `FROGLET_LSP_PROTOCOL_FREE`. The analysis host allows native
libraries as `frog` does, so an `extern` declared with a `native` line checks as `frog run` compiles it; checking never
loads a library (loading happens only when code runs).

Only `frog_test` and `frog_verify_snippet` run code, on the VM, under an instruction budget, with the standard library
alone (it prints into a captured buffer; no file, network or process access). `frog_test` refuses native libraries
unless the server was started with `frog mcp --allow-native`: an agent asked to test a cloned repository would
otherwise load whatever library the repository names. A test file that declares an `extern` then does not compile
(`FLET1850`). With `--allow-native` the tool says so in its description and drops `readOnlyHint`. A project's
`.mcp.json` can ask for the flag; clients ask you to approve a project's MCP servers, so read the command line first.
[`Docs/froglet/security.md`](../../Docs/froglet/security.md) has the whole audit, proved by
`Tests/Froglet.Mcp.Tests/HostileProjectTests.cs`.

The protocol layer (`Protocol/`) is written against the specification, not an SDK, so the single-file `frog`
takes no dependency: JSON-RPC 2.0, one message per line; `initialize` (versions 2025-11-25, 2025-06-18,
2025-03-26, 2024-11-05: the client's is echoed when known, the newest proposed otherwise), `ping`, `tools/list`,
`tools/call`; arguments checked against each tool's input schema (`additionalProperties: false`), an input error
reported as a tool error (`isError: true`) the model can read; `structuredContent` with its JSON copy as text,
and an `outputSchema` per tool; `notifications/cancelled` stops the call and sends no response;
`notifications/progress` for calls with a `progressToken` (project checks, test runs). Standard output carries
nothing but the protocol: programs print into a capture, the log goes to standard error.

## Tools

Positions are 1-based lines and columns; paths are absolute in answers, and relative paths in arguments start
in the folder the server was started in.

| Tool | What it does | Example call → answer (abridged) |
|---|---|---|
| `frog_check` | Diagnostics of a file or folder: code, severity, message, span, line text, help, notes, fixes. `source` checks unsaved text. | `{"path": "main.flet"}` → `{"ok": false, "summary": "1 error, 0 warnings in 1 file.", "diagnostics": [{"code": "FLET1202", "message": "Undefined name 'count'.", "line": 4, "column": 7, "endLine": 4, "endColumn": 12, "lineText": "print(count)"}]}` |
| `frog_explain` | A code's cause, help, a failing and a fixed program (verified), and the spec's paragraphs citing it. | `{"code": "1202"}` → `{"code": "FLET1202", "known": true, "cause": "A name is used that is not declared…", "failingExample": "print(count)\n", "fixedExample": "var count = 3\nprint(count)\n"}` |
| `frog_fix` | The first fix of each diagnostic as edits plus a unified diff; written only with `apply: true`, then re-checked. Overlapping fixes are skipped. | `{"path": ".", "apply": true}` → `{"applied": true, "fixes": [{"code": "FLET2790", "title": "Rename to newName"}], "files": [{"diff": "--- a/names.flet…"}], "remainingErrors": 0}` |
| `frog_definition` | Where the symbol at a position is declared, in the editors' own order (`SymbolNavigation`, shared with the language server): this file's declaration in scope; an imported name's real source, installed packages included; a native's declaration line in its `.fleti` contract (`origin: "contract"`, with `native: {module, kind, name, type}`; `rendered: true` for a read-only copy rendered from the host under `obj/Froglet/language-server`); a declaration of that name elsewhere in the project; for a member whose receiver is untyped, every native type declaring it (`ambiguous: true`). Also accepts a position in a `.fleti` contract. | `{"file": "main.flet", "line": 3, "column": 2}` → `{"symbol": "print", "definitions": [{"file": "…/obj/Froglet/language-server/std.fleti", "line": 62, "column": 12, "lineText": "native fun print(values?: Any...): Void;", "origin": "contract", "native": {"module": "std", "kind": "function", "name": "print"}, "rendered": true}], "ambiguous": false}` |
| `frog_references` | Every occurrence of the symbol across its project. A native is matched by resolution (`matchedBy: "resolution"`: `xs.add` on a List is not a use of `Set.add`), its contract declaration first; a position on a declaration in a `.fleti` contract lists its uses. Anything else is matched by name (`matchedBy: "name"`). | `{"file": "main.flet", "line": 3, "column": 7}` → `{"symbol": "isOdd", "count": 3, "references": [ … ], "matchedBy": "name"}` |
| `frog_hover` | The signature and documentation an editor shows on hover. | `{"file": "game/math.flet", "line": 2, "column": 13}` → `{"found": true, "signature": "fun isOdd(value: Int): Bool"}` |
| `frog_test` | Runs `*_test.flet` (`test…` functions, fresh VM each, throw = failure); outputs, errors, compile errors. Budget 1 000 000 000 instructions per test (at most 10 000 000 000); no native libraries unless `--allow-native`. | `{}` → `{"ok": true, "summary": "1 test passed, 0 failed (1 test file).", "tests": [{"name": "testIsOdd", "passed": true}]}` |
| `frog_verify_snippet` | Compiles and runs a standalone program on the VM: no file system, no network, no native code, an instruction budget (default 10 000 000). | `{"source": "fun square(n: Int): Int {\n    return n * n\n}\nprint(\"9 squared is\", square(9))\n"}` → `{"ok": true, "output": "9 squared is 81\n", "instructionsExecuted": 10}` |

## `frog ai skills`

`frog ai skills [folder] [--force] [--server-command <command>]`, run in a project (the folder holding
`froglet.fletproj`, found upward from the current folder):

- **SKILL.md** — front matter (`name: froglet`, a description), then sections: `language` (the essentials;
  every `froglet` block is compiled and run by the tests), `project` (manifest, edition and what it enforces,
  startup, includes, features, dependencies, native libraries, the compiler's rules and `@allow`), `modules`
  (std, installed packages with their exported types and functions, the `.fleti` modules the analysis sees) and
  `workflow` (the MCP tools, and only the `frog` commands this frog has).
- **.mcp.json** — `mcpServers.froglet = { "type": "stdio", "command": "frog", "args": ["mcp"] }`. The command is
  `frog` when the frog on PATH is the one running, else this frog's full path; `--server-command` overrides.

Idempotent: nothing is written when nothing changed. Each section sits between
`<!-- frog:begin ID sha256:HASH -->` and `<!-- frog:end ID -->`; a section whose content no longer matches its
hash was edited by hand and is kept as it is, text outside the markers is never touched, and a missing section
is added back after the ones before it (empty a section, keeping its markers, to drop it). The front matter is
kept the same way. In `.mcp.json`, other servers and keys are kept; a `froglet` entry that differs from what
frog writes is kept unless `--force`.

## Decisions

- **Explanations.** The A17 catalogue (lf/A17-ai-diagnostics) and the one-CLI catalogue (lf/frog-one-cli) were not
  on lillyframe/main. `frog_explain` therefore reads an `IFrogletExplanationSource`; the built-in one is derived
  from the compiler: every code it can report is read from the compiler's own metadata (the string literals of
  `Froglet.dll`, so the list cannot fall behind), the cause comes from the specification's paragraphs that cite
  the code, and 14 common codes have a failing and a fixed program the tests prove. Once either catalogue is
  merged, an adapter replaces the built-in source in one line (`FrogletMcpOptions.Explanations`).
- **Tests.** `frog_test` follows the conventions of one-CLI's `FrogTestRunner` (not merged); `Engine/ProjectTests.cs`
  should give way to it.
- **Fixes.** On main only host analyzers offer fixes, and frog registers none, so `frog_fix` has nothing to apply on
  a plain project yet; it applies whatever `Diagnostic.Fixes` the engine reports (tested with a host analyzer).
- **Snippets** are compiled as a loose file in a temporary folder, exactly as `frog run snippet.flet` would treat
  it, and reported as `<snippet>`.
