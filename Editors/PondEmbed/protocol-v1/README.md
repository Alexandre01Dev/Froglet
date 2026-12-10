# pond embed protocol, version 1

How an editor shows Tadpole, pond's graph, beside the code: VS Code (`Editors/VSCode/src/pond-*.js`) and JetBrains
(`Editors/JetBrains/src/main/java/com/frogengine/froglet/pond/`). Agreed between the editors, pond (`pond view
--serve`) and Tadpole's embed page. The JSON files here are the cases every side tests against. pond keeps a copy with
their SHA-256 pinned, so a change here must reach it too.

Version 2 (`../protocol-v2`) adds the flows a host sends Tadpole to draw (Kassina); it keeps every rule here.

## 1. Starting the server

```text
pond view --serve --json --project <project root>
```

The editor starts it from the user's home folder, keeps its stdin open, and reads **one** JSON line from stdout as soon
as the server listens. Nothing else comes on stdout; logs go to stderr. The server stops when its stdin reaches EOF,
so it never outlives the editor.

```json
{"pond":1,"url":"http://127.0.0.1:52811/embed#token=3q2-7wAAAAAAAAAAAAAAAA","port":52811,"token":"3q2-7wAAAAAAAAAAAAAAAA","project":"/home/me/game"}
```

- `url` is `http://127.0.0.1:<port>/…` with the same `port`; the token is in the fragment, so it is never sent to the
  server in a URL. `token` is at least 128 bits in base64url (22 characters or more). `project` is absolute.
- A launch that fails writes one line and exits with a non-zero code:
  `{"pond":1,"error":"<code>","message":"<for the user>","command":"<what to run in a terminal, optional>"}`.
  Codes: `not-a-project`, `frog-not-found`, `native-consent` (frog's question about native code needs an answer: the
  editor offers a terminal running `command`, and never passes `--allow-native`), `index-failed`. Other codes are
  shown with their message.

The server listens on 127.0.0.1 only. Every API request carries the token in `X-Pond-Token`; only the page document
does without (it reads the token from the fragment). Host and Origin (when present) must name `127.0.0.1`,
`localhost` or `[::1]`, any port: VS Code reaches a remote pond (Remote-SSH, WSL) through a forwarded port with
another number. The page's CSP has `frame-ancestors` for the editors' shells in `--serve` mode (below).

## 2. Messages

JSON objects, each with `"pond": 1` and a `type`. Lines and columns count from 1. A `file` is relative to the
project root, with `/` between folders: no leading `/`, no drive letter, no `\`, no empty, `.` or `..` segment, no
control character, at most 1024 characters. Extra fields are ignored (a later version may add some); an unknown
`type` is not.

| from → to | `type` | fields |
|---|---|---|
| page → editor | `ready` | `protocol`: 1; `views`: the views the page offers |
| editor → page | `hello` | `protocol`: 1; `host`: `vscode` or `jetbrains` |
| editor → page | `view` | `view` |
| editor → page | `theme` | `kind`: `dark`, `light`, `hc-dark`, `hc-light`; `colors`: `background`, `foreground`, `accent`, `border`, `muted` (CSS hex colours); `font` (optional); `fontSize` (optional, 6 to 72) |
| editor → page | `follow` | `file` (absent when the active file is outside the project), `line`, `column` |
| page → editor | `open` | `file`, `line`, `column` (optional) |
| page → editor | `viewChanged` | `view` |

A view is a short name: `function` (the function under the cursor: that function, who calls it and what it calls, or
its statements when the cursor is in its body; it uses `follow`'s `line` and `column`), `file` (the wires of the
current file), `module`, `map` (the project map), `symbol` (the symbol under the cursor, kept for an editor that
remembers it); other names match `^[a-z][A-Za-z0-9-]{0,31}$`, at most 16 of them. Which view an editor starts on is its
own choice, made with its first `view` message: VS Code and JetBrains start on `function`.

Order: the page sends `ready` once it listens. The editor answers `hello`, then `view` (the one kept for the
workspace), `theme`, and `follow` for the active editor; then `follow` on every editor or cursor change (debounced) and
`theme` on every theme change. The page ignores everything before `hello`. An editor that gets a `ready` whose
`protocol` it does not speak says the page and the extension do not match, and sends nothing.

### Transport

The page is Tadpole's web build (Froglet compiled to JavaScript, run by `froglet-page.js`); both editors show it in an
iframe of a small **shell** page of their own, which relays messages between the page and the editor:

- VS Code: the shell is the webview's document (origin `vscode-webview://<id>`); the editor reaches pond through
  `vscode.env.asExternalUri`, so the iframe's origin may be another port, or another host name, than pond's.
- JetBrains: the IDE serves the shell itself, at `http://froglet-host.localhost/shell.html`, through a JCEF request
  handler (nothing goes to the network); it relays to the IDE through `JBCefJSQuery`. A page loaded with `loadHTML`
  would have the origin `null`, which tells nothing about who sent a message.

The shell loads `<pond url path>?host=<the shell's origin, URL-encoded>#token=<token>`. pond accepts `host` only when it
is `vscode-webview://<id>` or exactly `http://froglet-host.localhost`, writes it into the page's `data-origin`, and
sets `frame-ancestors 'self' vscode-webview: vscode-file://vscode-app http://froglet-host.localhost`. `frame-ancestors`
holds for **every** ancestor of the page, not only its parent: in VS Code the shell is itself framed by the webview host
and by the workbench (`vscode-file://vscode-app`), so listing `vscode-webview:` alone blocks the page in a real window
(Chrome: "Framing ... violates the following Content Security Policy directive").

Messages travel as Froglet's runtime `post` channel `pond`, the envelope as a JSON **string** in `payload`:

- page → shell: `parent.postMessage({froglet: "send", channel: "pond", payload: "<envelope JSON>"}, <host origin>)`;
- shell → page: `iframe.contentWindow.postMessage({froglet: "message", channel: "pond", payload: "<envelope JSON>"},
  <the page's origin>)`; the runtime takes only messages whose origin is its `data-origin`.

The shell keeps only messages whose `event.source` is the iframe, whose `event.origin` is the page's origin, with
`froglet` `send`, `channel` `pond` and a string `payload`, and hands the payload to the editor, which checks it as §3
says. The page's data (the graph) does not go through the shell: the page asks pond directly, with the token.

## 3. What the editor checks

A message from the page (the `payload` string) is refused, and nothing happens, when it is longer than 16384
characters, is not JSON, is not an object, has
no `"pond": 1`, has a `type` the direction does not have, or a field out of its rules. The reasons, the same on every
side and named in the cases: `too-large`, `not-json`, `not-an-object`, `bad-envelope`, `unknown-type`,
`unsupported-protocol`, `bad-field:<name>`, `bad-path`. They are checked in that order, and the fields of a type in
the order of the table; the first failure is the reason. `bad-path` is a `file` that breaks the path rules; any other
wrong field, `file` of the wrong type included, is `bad-field:<name>`.

`open` then opens the file only if, once links are resolved, it is a file inside the project root and inside the
workspace. Nothing from the page ever runs a command or opens a URL.

## 4. The cases

- `page-to-host.json`: messages from the page; `valid`, or the `reason` it is refused for.
- `host-to-page.json`: messages an editor sends; every editor's builder must make messages that pass.
- `serve.json`: lines `pond view --serve --json` may print; `valid` (a server or an error line) or the `reason`.

A case has `name`, `message` (or `raw` for text that is not JSON), and `valid: true` or `reason`.
