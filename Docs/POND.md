# pond: how a Froglet project is linked

pond answers questions about a Froglet project — which module includes which, who calls a function, what a
change can break, which packages and native libraries it uses — from the compiler's own facts
([`frog facts`](PACKAGES.md#facts-for-tools)). It is a frog tool package, `frogengine.pond`, with one command,
`pond`. Every answer is text for people or, with `--json`, one JSON value for scripts and AI agents; `pond mcp` is
an MCP server. Its visual side is tadpole's page, the project as a graph, which `pond view` serves to a browser or
an editor.

## Running it

Three ways, the same command:

| How | When |
|-----|------|
| `pond …` | in a project whose `project.pad` declares the tool, or anywhere once it is installed for your account |
| `frog x pond …` | in a project that declares the tool, whatever your `PATH` says |
| `frog tool install frogengine.pond` | once, to have `pond` in every project |

Declaring it in a project locks it in that project's `frog.lock`, so everyone working on the project runs the same
pond:

```pad
project shop {
    include std
    tools {
        frogengine.pond = "^0.1"
    }
}
```

```frog
frog install
frog x pond map
```

pond is a **native tool**: its engine is a compiled library, so frog cannot sandbox it. frog lists its files with
their SHA-256 and asks once before the first run, on a terminal; elsewhere (an editor starting `pond mcp`), accept
it once with `frog x --allow-native-tool frogengine.pond pond` or `frog tool install … --allow-native-tool
frogengine.pond`. The yes is yours alone, recorded in `~/.frog/tools/native-consent.json` for these exact files:
a cloned repository brings none, and an update asks again. See
[Command-line tools](PACKAGES.md#command-line-tools).

## An example

With this project:

```froglet
// shop/price.flet
/// The price of n units, with the bulk discount.
export fun price(units: Int): Int {
    if (units >= 100) {
        return discounted(units)
    }
    return units * 3
}

fun discounted(units: Int): Int {
    return units * 2
}
```

```froglet
// main.flet
include shop.price as shop;

fun run(): Int {
    return shop.price(120)
}

print(run())
```

```text
$ pond map
main  (main.flet)
  includes shop.price
shop.price  (shop/price.flet)

$ pond uses price
function shop.price.price  shop/price.flet:3 — 1 use
  main.flet:5                  function main.run  main.flet:4 (call)

$ pond impact discounted
Changing function shop.price.discounted  shop/price.flet:10 can reach 3 declarations in 2 files:
  function shop.price.price  shop/price.flet:3
    function main.run  main.flet:4
      file main.flet  main.flet

$ pond show nothing_here
nothing in the project is called `nothing_here`
```

The last line of `pond impact` is `main.flet`'s top-level code, which calls `run`. A test file reached this way
is listed under "Tests to run" with the `frog test` command for it.

## Commands

| Command | Answers |
|---------|---------|
| `pond map` (`pond graph`) | modules and what each includes, packages and who uses them, host modules, native libraries; `--packages` adds the packages' own modules |
| `pond show <symbol>` | kind, place, signature, doc, members, counts of uses and calls; a file's compile status |
| `pond uses <symbol>` | who calls it, takes it as a value, or calls a method of that name; for a file, who includes it |
| `pond calls <symbol>` | what it calls: declarations, host functions, methods, natives; for a file, what it includes |
| `pond impact <symbol> [--depth n]` | what a change can reach, nearest first (4 steps by default, at most 12), the files, and the test files to run |
| `pond file <path\|module> [--deps \| --dependents]` | a file's links both ways; `pond deps` and `pond dependents` are the two halves |
| `pond ffi [symbol]` (`pond abi`) | extern functions by library: C symbol, the C prototype the compiler derives, callers, conflicts |
| `pond find "<words>" [--returns T] [--accepts T]` | declarations that may already do it, by name, doc and signature, in the project and its packages |
| `pond search <text>` | names, signatures, docs and file paths |
| `pond index [--full]` | updates the index now (every command does it first anyway) |
| `pond check` | files that do not compile, includes that resolve to nothing, externs declared with different prototypes; exits 1 when there is one |
| `pond stats` | the size of the index |
| `pond mcp [--allow-edits]` | the MCP server, below |
| `pond view [--serve] [--port n] [--allow-edits]` | tadpole's page in the browser, or served to an editor; below |

**Symbols.** A symbol is an id (`shop/price.flet#price`, `shop/price.flet#Cart.add`), a place
(`shop/price.flet:12`: the innermost declaration around that line), a qualified name (`shop.price.price`), a plain
name when only one declaration has it, or a file (`shop/price.flet`, `shop.price`). When the project and a package
both declare a name, the project's wins; otherwise an ambiguous name answers with every candidate and its id.

**Options** of every command: `--json`, `--project <dir>` (default: the current folder, or the project above it),
`--limit n` and `--offset n` for lists (50 by default), `--no-index` (answer from the index as it stands), `--db
<file>`.

**Exit codes:** `0` answered, `1` an error (or problems found by `pond check`), `3` nothing found or ambiguous (the
candidates are in the answer), `64` a wrong command line.

## JSON

Every answer starts with the same four fields, then the command's own:

```json
{
  "pond": 1,
  "command": "uses",
  "project": "/work/shop",
  "index": {"updated": true, "files": 2, "read": 0, "removed": 0, "frog_runs": 0, "ms": 2},
  "symbol": {"id": "shop/price.flet#price", "kind": "function", "name": "price", "module": "shop.price",
             "file": "shop/price.flet", "line": 3, "end_line": 8, "signature": "export fun price(units: Int): Int"},
  "results": [
    {"symbol": {"id": "main.flet#run", "kind": "function", "name": "run", "module": "main",
                "file": "main.flet", "line": 4, "end_line": 6, "signature": "fun run(): Int"},
     "edge": "call", "file": "main.flet", "line": 5}
  ],
  "total": 1, "offset": 0, "truncated": false
}
```

- A **symbol** always has `id`, `kind` and `name`; one in a file also `module`, `file`, `line`, `end_line`, and
  `signature` when it has one, `package` when it comes from one. Kinds are Froglet's (`function`, `method`,
  `class`, `interface`, `record`, `enum`, `type`, `extern`, `file`) and, for what is not a declaration of the
  project, `host` (`std.print`), `method_name` (a method call whose receiver is known only at run time), `library`,
  `package`, `unresolved`.
- An **edge** is `call`, `reference` (a function taken as a value), `host`, `method_by_name`, `include` or
  `native`.
- An **error** is `{"pond": 1, "command": …, "error": <code>, "message": …}`. Codes: `not-found`, `ambiguous`
  (with `candidates`), `not-a-project`, `frog-not-found`, `index-failed`, `usage`.
- `"pond": 1` changes only for a change that breaks a reader; a field may be added at any time.

## For AI agents

**The skill.** The package ships `ai-skills/pond.md` (see [AI skills](PACKAGES.md)). It tells agents to run
`pond impact` before changing a declaration, `pond find` before writing a new function, and `pond file` and
`pond check` after adding a module, with plain `pond` and `frog x pond` as the fallback. A tool declared in
`tools { }` gives its skills as a dependency does: `frog ai enable tool:frogengine.pond/pond` accepts the skill,
`frog.lock` pins its hash, and `frog ai skills` (or `frog ai export`) writes it for the agents
([Skills of a project's tools](PACKAGES.md#skills-of-a-projects-tools)). A tool installed only for your account
(`frog tool install`) never gives skills to a project, since there is no lock to pin them in.

**MCP.** The package declares its server in `ai-mcp.json` ([MCP servers of a project's tools](PACKAGES.md#mcp-servers-of-a-projects-tools)),
so in a project that declares pond, `frog ai skills` adds `"pond": { "type": "stdio", "command": "frog", "args":
["x", "pond", "mcp"] }` to `.mcp.json` and two lines to `AGENTS.md`: `pond impact <symbol>` before changing a
declaration, `pond find "<words>"` before writing a new function. pond runs native code, so it does that only once
you accepted it (above); until then it prints the command that asks, and writes neither. `pond mcp` serves, over
stdio, the tools `pond_map`, `pond_show`, `pond_uses`, `pond_calls`,
`pond_impact`, `pond_file`, `pond_ffi`, `pond_find`, `pond_search`, `pond_check` and `pond_stats`, all read-only,
answering with the JSON above. With Claude Code, in the project:

```text
claude mcp add pond -- frog x pond mcp
```

Accept the native tool once in a terminal first (above): an MCP server has no terminal to ask on. `pond mcp
--allow-edits` adds Tadpole's `tadpole_*` tools, which edit the code through its graph (each operation becomes the
smallest text edit, checked by the compiler, a dry run unless asked otherwise), when the Tadpole engine is installed
(`TADPOLE_ENGINE`).

## For editors: `pond view --serve`

`pond view` starts a local server for tadpole's page and opens it in the browser. An editor that shows the page
beside the code starts it with `--serve`, as the pond embed protocol (version 1, `Editors/PondEmbed/protocol-v1` in
this repository) says: no window opens, and one JSON line on stdout says where it is.

```text
$ pond view --serve --json --project /home/me/game
{"pond":1,"url":"http://127.0.0.1:52811/embed#token=3q2-7wAAAAAAAAAAAAAAAA","port":52811,"token":"3q2-7wAAAAAAAAAAAAAAAA","project":"/home/me/game","page":"http://127.0.0.1:52811/#token=3q2-7wAAAAAAAAAAAAAAAA","edits":false}
```

- `url` is the page for an editor's shell, `page` the whole page; the token (128 random bits, base64url) is in the
  fragment, so no log and no `Referer` ever sees it. A launch that fails prints one line instead and exits with a
  non-zero code: `{"pond":1,"error":"not-a-project","message":"…"}` (or `frog-not-found`).
- The server listens on 127.0.0.1 only and stops when its standard input closes, so it ends with the editor that
  started it.
- Every request's `Host`, and its `Origin` when it has one, must name 127.0.0.1, localhost or [::1] (any port: an
  editor may reach pond through a forwarded port); anything else is refused (403), so another site cannot reach it
  by rebinding its name.
- The page and its files need no token; every API request carries it in `X-Pond-Token` (401 without).
- `/embed?host=<origin>` is the page for a shell whose origin is `vscode-webview://<id>` or
  `http://froglet-host.localhost`, and only those may frame it.
- The page posts to `/api/message` (JSON, at most 1 MiB): `{"channel": "api", "payload": "<request>"}`, the
  request `{"id": 1, "op": "file", "file": "shop/price.flet"}`. The answer is `{"channel": "api", "payload":
  "<answer>"}`, the answer `{"id": 1, "ok": …}` or `{"id": 1, "error": "…", "code": "…"}`.
- The ops are `info` (what this server can do), pond's commands (`map`, `show`, `uses`, `calls`, `impact`, `file`,
  `ffi`, `find`, `search`, `check`, `stats`, with the arguments of the MCP tools, answering as `pond <op> --json`),
  and, when the Tadpole engine is installed, its graph (`files`, `graph`, `node`, `palette`; `apply` and `layout`
  change the code and need `--allow-edits`).

The editor's question at each change of file is `file`: what that file includes and uses, and what includes and
uses it. It reads nothing again when no file changed (pond keeps each file's size and time and hashes only the
files whose size or time moved): about 30 ms on a project of 500 files, about 350 ms after an edit, which starts
frog once.

## How it works

pond asks frog for the facts (`frog facts --json`, run by the frog that runs pond, or `POND_FROG`): each file's
declarations, the file each `include` resolves to, and the calls, function values, host calls and method calls read
from the compiled code, so an alias or a function passed as a value is followed as the compiler follows it. They go
into an index, one per project, in your cache folder: `POND_CACHE`, else `%LOCALAPPDATA%\pond` on Windows,
`~/Library/Caches/pond` on macOS, `$XDG_CACHE_HOME/pond` or `~/.cache/pond` elsewhere. Never in the project.

Before each answer, pond compares every `.flet` file with what it read last (a BLAKE3 hash; a server, `pond mcp` or
`pond view`, hashes again only the files whose size or modification time moved since it last hashed them):

- nothing changed: no frog run, the answer comes from the index (a few milliseconds);
- some files changed: frog reads those files, and also the files that use a declaration whose signature changed
  (a body edit leaves the others alone);
- half of the project or more changed, or another frog: frog reads the whole project at once;
- the installed packages' files are read without compiling (their declarations, for `find` and `map`), and
  `frog.lock` gives the packages and their versions.

A file that does not compile keeps its declarations and includes and loses its uses until it compiles again;
`pond check` and `pond map` show it.

## Troubleshooting

| Message | What to do |
|---------|------------|
| `no project.pad in … or above it` | run pond in a project, or pass `--project <dir>` |
| `frog-not-found` | pond reads the project through frog: put frog on `PATH`, or set `POND_FROG` |
| `… runs native code and needs your approval` | accept it once in a terminal (`frog x pond`), or with `--allow-native-tool frogengine.pond` |
| a file `does not compile` in `pond check` | `frog check <file>` shows the diagnostic; its uses come back once it compiles |
