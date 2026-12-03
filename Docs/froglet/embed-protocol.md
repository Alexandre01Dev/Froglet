# froglet-embed/1 — running Froglet in a page

The contract between a **host page** and the **frames** that run or edit Froglet code for it. frogpkg's runnable
examples use it; another site (a docs site, a course, a CodePen-like playground) could use the same frames and the
same messages. `Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js` is its only parser, used by both sides;
`test/embed-protocol.mjs` holds it to this page.

## The pieces

| File (served under `/run/`) | Role |
|---|---|
| `froglet-runnable.js` | The host side: wires `data-froglet-run` blocks, opens the frames, shows output. A module. |
| `runtime.html`, `runtime-frame.js` | **Runtime frame.** Invisible, one per page and package version, shared by every example. Runs the code. |
| `editor.html`, `editor-frame.js` | **Editor frame.** Opened when the reader edits one example. Monaco if served, a text area otherwise. |
| `froglet-embed.js` | The messages below: constants, parsers, `message(type, fields)`. |

Both frames are served with `Content-Security-Policy: sandbox allow-scripts; …` and are created with
`sandbox="allow-scripts"`, **never** `allow-same-origin`. They have an opaque origin: no cookie, no storage, no access
to the host page, and every request they make is anonymous (`credentials: "omit"`). The runtime frame fetches only the
registry's runnable API and the archives it names under `/v1/packages/`, and the runtime checks each archive against
its published SHA-256 before it unpacks anything.

## What loads when

| Moment | Requests |
|---|---|
| Page view | None. The page carries `<meta name="froglet-run" content="/run/b/{build}/" data-size="1.4 MB">`; frogpkg's `app.js` reveals the Run bars. |
| First Run (or Edit) | `froglet-runnable.js`, the runtime frame, the .NET runtime and its worker, the package's closure (`/api/v2/packages/{name}/{version}/runnable` and its archives), in parallel. |
| First Edit | Also the editor frame and, when served, Monaco and the grammar. The language server is the runtime frame's. |
| Next runs, other examples of the page | Nothing: the runtime is shared. A time limit or Stop replaces its worker, not the frame. |
| Next page, next visit | Nothing that has not changed: everything under `/run/b/{build}/` is `immutable` for a year (a new build is a new folder); archives are immutable by version. |

`/run/{path}` serves the same files at a stable address with five minutes of cache and validators (a 304 after that),
for sites that cannot follow the build id.

## Messages

Every message is a plain object `{ protocol: "froglet-embed/1", type, … }`, sent with `postMessage`. A receiver checks
`event.source` (the host: its own frame's `contentWindow`; a frame: `window.parent`) and drops whatever does not parse,
without answering. The host posts to `"*"` (a sandboxed frame has no origin to name). A frame learns the host's origin
from its first `init` and posts everything else to that origin only.

### Host → runtime frame

| Type | Fields | Meaning |
|---|---|---|
| `init` | `package?: { name, version }`, `surfaces?: ["console"]` | Load the runtime and the package's closure. Once per frame; a frame serves one package version. |
| `run` | `runId` (`[A-Za-z0-9_-]{1,64}`), `files: { "main.flet": source }`, `stdin?` | Run. A new `run` while one is running cancels it (run-on-edit). |
| `stop` | `runId?` | Stop the run in progress (all runs when no id). |
| `lsp` | `requestId`, `message` (JSON-RPC 2.0 object) | One request or notification for the language server. |

Limits: 64 KiB of source, one file (`main.flet`) in this version, 256 KiB per LSP message.

### Runtime frame → host

| Type | Fields | Meaning |
|---|---|---|
| `ready` | `surfaces` | The frame's script has loaded; nothing else is. The host answers with `init`. |
| `status` | `state: "loading" \| "loaded" \| "failed"`, `message?`, `packages?`, `ms?` | Loading progress; `ms` is the time from `init` to ready to run. |
| `event` | `runId`, `kind`, … | A run event, below. |
| `lsp` | `requestId`, `messages` or `error` | The language server's answer: the response, then its notifications. |

Run events, in order: `started`; `stdout` (`text`, `truncated`); `stderr` (`text`); `diagnostics` (`diagnostics`:
`{ code, message, severity, line, column, endLine, endColumn }`, 1-based); `exit` (`code`, `wallMs`, `reason?`:
`timeout`, `stopped`, `cancelled`, `failed`). Exit codes are the playground's: 0 success, 1 compile error, 2 runtime
error (budget: FLET5001), 70 playground failure, 124 time limit, 130 stopped. Budgets: 10 million instructions, 5 s,
64 KiB of output.

### Host ↔ editor frame

| Direction | Type | Fields |
|---|---|---|
| editor → host | `ready` | — |
| host → editor | `init` | `source`, `theme: "light" \| "dark"`, `language` (whether to start the language client) |
| editor → host | `change` | `source` (debounced) |
| editor → host | `run` | — (Ctrl+Enter; a `change` with the current text comes first) |
| editor → host | `height` | `height` in pixels (the host clamps it) |
| editor → host | `lsp` | `requestId`, `message` — the host relays it to the runtime frame |
| host → editor | `lsp` | `requestId`, `messages` or `error` — the runtime frame's answer |
| host → editor | `set` | `source` (Reset) |
| host → editor | `markers` | `diagnostics` of the last run |

One editor is open at a time per page: the language server has one document (`file:///frogpkg/example/main.flet`).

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
  enhance(document, { base: "https://registry.example/run/" });
</script>
```

Today this works only on the registry's own pages: the frames are served with `frame-ancestors 'self'`. Opening them to
other sites is the user's decision, together with public hosting and a licence (see `DESIGN-FROGPKG.md`, *Later*).
