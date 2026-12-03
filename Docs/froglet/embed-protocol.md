# froglet-embed/1 — running Froglet in a page

The contract between a **host page** and the **runtime frame** that runs Froglet code for it, and the code block the
host turns into its own editor. frogpkg's runnable examples use it; another site (a docs site such as frog-docs, a
course, a CodePen-like playground) could use the same frame, the same messages and the same block.
`Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js` is its only parser, used by both sides;
`test/embed-protocol.mjs` holds it to this page.

## The pieces

| File (served under `/run/`) | Role |
|---|---|
| `froglet-runnable.js` | The host side: wires `data-froglet-run` blocks, opens the runtime frame, shows output and values. A module. |
| `froglet-code.js`, `froglet-code.css` | **The code block.** The block's own highlighted `<pre>` becomes its editor: a transparent text area lies over it with the same font, colours and tokens. Line numbers, completion, underlined errors, the values of a run. No frame, no third-party code, a few kB. Knows nothing of frogpkg or the protocol. |
| `runtime.html`, `runtime-frame.js` | **Runtime frame.** Invisible, one per page and package version, shared by every example. Runs the code; its language server answers completion. |
| `froglet-embed.js` | The messages below: constants, parsers, `message(type, fields)`. |

**The runtime frame comes from the run origin**, another host than the registry's: `--run-origin` (ideally another
site, as CodePen uses cdpn.io), or `http://run.localhost:{port}` on a local registry, which browsers resolve to the
loopback. A real origin is what lets the frame start its worker and keep the runtime in the HTTP cache (Chrome refuses
a worker to an opaque origin and gives it a throw-away cache); another origin than the registry's keeps the
registry's cookies (host-only), storage and pages out of reach. The host refuses a frame on its own origin. The frame
is still sandboxed (`sandbox="allow-scripts allow-same-origin"` and the same in its CSP: no navigation of the page, no
popup, no form, no dialog, no style, font or image), framed by the registry only (`frame-ancestors`), and its requests
are anonymous (`credentials: "omit"`). The run host answers only `GET /run/…`, the runnable API and the archives;
anything else is a 404. The runtime frame fetches only the runnable API and the archives it names under
`/v1/packages/`, and the runtime checks each archive against its published SHA-256 before it unpacks anything.

The code block runs in the host page, but it only ever shows text: what a run or the language server sends (output,
values, error messages, completion labels) is put in the page with `textContent`, cut to a length, never as markup.

## What loads when

| Moment | Requests |
|---|---|
| Page view | None. The page carries `<meta name="froglet-run" content="/run/b/{build}/" data-frames="{run origin}/run/b/{build}/" data-size="1.8 MB">`; frogpkg's `app.js` reveals the Run bars. |
| First Run or Edit | `froglet-runnable.js`, `froglet-code.js` and its stylesheet (awaited, so the block does not move), the runtime frame, the .NET runtime and its worker, the package's closure (`/api/v2/packages/{name}/{version}/runnable` and its archives), in parallel. Edit fetches nothing more than Run: the editor is the block, the language server is the runtime's. |
| Next runs, other examples of the page | Nothing: the runtime is shared. A time limit or Stop replaces its worker, not the frame. |
| Next page, next visit | Nothing that has not changed: everything under `/run/b/{build}/` is `immutable` for a year (a new build is a new folder); archives are immutable by version. |

`/run/{path}` serves the same files at a stable address with five minutes of cache and validators (a 304 after that),
for sites that cannot follow the build id.

## Messages

Every message is a plain object `{ protocol: "froglet-embed/1", type, … }`, sent with `postMessage`. A receiver checks
`event.source` (the host: its frame's `contentWindow`, and the run origin; the frame: `window.parent`) and drops
whatever does not parse, without answering. The host posts to the run origin only. The frame learns the host's origin
from its first `init` and posts everything else to that origin only.

### Host → runtime frame

| Type | Fields | Meaning |
|---|---|---|
| `init` | `package?: { name, version }`, `surfaces?: ["console"]` | Load the runtime and the package's closure. Once per frame; a frame serves one package version. |
| `run` | `runId` (`[A-Za-z0-9_-]{1,64}`), `files: { "main.flet": source }`, `stdin?`, `trace?: true` | Run. A new `run` while one is running cancels it (run-on-edit). With `trace`, the run also reports the values its lines computed (a `values` event); it runs a little slower (the instructions the trace watches leave the VM's fast path), never differently. |
| `stop` | `runId?` | Stop the run in progress (all runs when no id). |
| `lsp` | `requestId`, `message` (JSON-RPC 2.0 object) | One request or notification for the language server. |

Limits: 64 KiB of source, one file (`main.flet`) in this version, 256 KiB per LSP message.

### Runtime frame → host

| Type | Fields | Meaning |
|---|---|---|
| `ready` | `surfaces` | The frame's script has loaded; nothing else is. The host answers with `init`. |
| `status` | `state: "loading" \| "loaded" \| "failed"`, `message?`, `packages?`, `ms?` | Loading progress; `ms` is the time from `init` to ready to run. |
| `event` | `runId`, `kind`, … | A run event, below. |
| `lsp` | `requestId`, `messages` or `error` | The language server's answer: the response, then its notifications (`publishDiagnostics`). |

Run events, in order: `started`; `stdout` (`text`, `truncated`); `stderr` (`text`); `values` (traced runs only:
`values`, `truncated`); `diagnostics` (`diagnostics`: `{ code, message, severity, line, column, endLine, endColumn }`,
1-based); `exit` (`code`, `wallMs`, `reason?`: `timeout`, `stopped`, `cancelled`, `failed`). Exit codes are the
playground's: 0 success, 1 compile error, 2 runtime error (budget: FLET5001), 70 playground failure, 124 time limit,
130 stopped. Budgets: 10 million instructions, 5 s, 64 KiB of output.

### Values

A traced run's `values` event lists what the example's lines (the entry file's, not the packages') computed:

| Field | Meaning |
|---|---|
| `line` | 1-based line of the statement. |
| `name` | The variable the line assigned (a declaration, an assignment, a loop variable), or `null` for the value of the line's expression: what a call returned, or, for a call that returns nothing, its single argument (`print(field("city", "Lyon"))` shows what `field` returned). |
| `count` | How many times the line produced it: a loop's passes. |
| `last` | The last value, as shown: at most 60 characters (cut with "…"), strings quoted, lists, maps, records and objects summarised. |
| `values` | The first values, in order (at most 50). |
| `more` | Whether there were values `values` does not hold. |

They come from the compiler and the VM, not from the output: the compiler records in its debug information where each
value sits on the stack (`FletDebugInfo.ValuePoints`, no instruction added), and `Froglet.Debugging.FletValueTrace`,
attached to the VM, reads the stack at those instructions only (they alone leave the VM's fast path), bounded in entries (400), values per entry (50) and characters (256 KiB), so a loop
cannot exhaust memory. The parser drops an entry whose line, name, count or texts do not fit (a name is an
identifier; a value is a string of at most 64 characters).

The code block shows them at the end of their lines, greyed, in the reading view and in the editor: `i = 9 ×10`,
`→ "city=Lyon"`. A line with a sequence is a button that lists its values. As soon as the code changes they are marked
stale; values of lines that did not change follow their line, the others go. The author of an example turns them off
with `values=off` on its fence (`data-values="off"` on the block).

## The code block (froglet-code.js)

```js
import { CodeBlock, loadStyles } from "./froglet-code.js";
await loadStyles();                                  // froglet-code.css, next to the module
const block = new CodeBlock(pre, { onChange, onRun, language: { complete: (source, offset) => items } });
block.edit({ point });                               // the text area appears; the caret where the reader clicked
block.showValues(values);                            // a traced run's values
block.showDiagnostics(diagnostics);                  // 1-based; the message shows on hover
```

Editing keeps the text area's own undo and redo (every change goes through the browser's editing), Tab and Shift+Tab
indent and unindent (the lines of a selection), Enter keeps the indent and opens a block between braces, brackets and
quotes close themselves, Ctrl+Enter (Cmd+Enter) runs, Ctrl+Space asks for completion (it also opens after a dot or two
letters). The completion list is drawn by the page from the language server's items, labels as text. Its colours are
the host's `tok-*` classes: `RunnableTests` holds its lexer to the server's `FrogletHighlighter`, character by
character. A host that does not want the code to move when the line numbers appear reserves their room on its static
blocks (`padding-left: var(--fc-gutter, 3.25rem)`; frogpkg's theme does).

## Output surfaces

A surface is where a run's events are shown. The host owns it; `froglet-runnable.js` exports
`registerSurface(name, factory)`, where `factory(block)` returns `{ element, start(runId), status(text), event(event),
dispose() }`. This version has one, `console` (text under the block, every piece set with `textContent`). An example
names its surface on its fence (`froglet run surface=…`); the registry and `frog publish` treat any surface other than
`console` as not runnable yet, and say so.

## Embedding elsewhere

```html
<div data-froglet-run data-package="json" data-version="1.0.0">
  <pre><code>import json.{field};
print(field("city", "Lyon"));</code></pre>
  <div class="run-bar" hidden><button data-run>Run</button><button data-edit>Edit</button></div>
</div>
<script type="module">
  import { enhance } from "https://registry.example/run/froglet-runnable.js";
  enhance(document, { frames: "https://run.registry.example/run/" });
</script>
```

Today this works only on the registry's own pages: the run host is served with `frame-ancestors` naming the registry. Opening them to
other sites is the user's decision, together with public hosting and a licence (see `DESIGN-FROGPKG.md`, *Later*).
