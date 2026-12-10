# pond embed protocol, version 2

Version 2 adds one thing to [version 1](../protocol-v1/README.md): a **flow** the host sends for Tadpole to draw
(Kassina's agent flows), a graph of blocks the host made, not read from any file. Everything of version 1 holds
unchanged; its cases stay the cases of a version 1 editor (VS Code, JetBrains), which never sends a version 2 message.
Tadpole's page says how it draws a flow, and the flow's format: pond's `tadpole/app/EMBED.md`, "Flows (protocol 2)".
pond tests the page against these cases (`tadpole/app/tests/editor_test.flet`, `flow_test.flet`).

## 1. How the two versions meet

- The page's `ready` still says `"protocol": 1`, what a version 1 editor checks, and adds `"protocols": [1, 2]`, the
  versions it speaks (an extra field version 1 allows). A `ready` without `protocols` speaks version 1 only.
- A host speaks version 2 by saying `hello` with `"protocol": 2`. The page takes the messages of version 2 only after
  such a `hello`; after a version 1 `hello` they are unknown types, as they are to a version 1 page.
- A version 2 host never sends `show-flow` to a page whose `ready` did not list 2.

## 2. Messages

The envelope is version 1's (`"pond": 1`, a `type`). Version 2's messages, besides version 1's:

| from → to | `type` | fields |
|---|---|---|
| page → host | `ready` | as in version 1, plus `protocols`: the versions the page speaks, whole numbers 1 to 16, 1 to 8 of them, 1 among them |
| host → page | `hello` | `protocol`: 1 or 2; `host`: `vscode`, `jetbrains`, `kassina` or `lilyframe` |
| host → page | `show-flow` | `flow`: the flow, a JSON object or its JSON as text; `skin` (optional): `cards`, `wires`, or Kassina's `cartes`, `schema`; `select` (optional): `""` or a node's id |
| host → page | `theme` | as in version 1, plus `skin` (optional, as `show-flow`'s) and `colors.surface` (optional, a colour) |
| page → host | `flow-ready` | `nodes`: 1 to 200; `edges`: 0 to 1800 (edges and loops) |
| page → host | `flow-select` | `node`: `""` (none selected) or a node's id |
| page → host | `flow-error` | `error`: 1 to 1024 characters, no control character but none at all (the reason the flow is refused) |

An id is 1 to 64 letters, digits, `_` or `-`. Whether a flow keeps the format's rules is the page's to say, with
`flow-error`: the host checks only that `flow` is an object or a string.

## 3. What each side checks

As in version 1, with the same reasons in the same order, but for sizes: a message from the host is at most 65536
characters, `show-flow` 2097152 (a flow sent as text is escaped once more); a message from the page is at most 16384
characters, as in version 1.

## 4. Transport

Version 1's: the `pond` channel of Froglet's runtime, the envelope as a JSON string in `payload`. On the web, the page
is in an iframe of the host's page (`postMessage`, version 1's §2). Natively, in FrogLight, a page shown in an
`<iframe>` of the host's page gets the host page's `send(channel, payload)` through its `message` export, and its own
`send` reaches the host page's `message` instead of the standard output: the same messages, the same checks.

## 5. The cases

- `host-to-page.json`: the messages of a version 2 host, `hello` and `show-flow` and the `theme` additions.
- `page-to-host.json`: version 2's messages from the page.

A case has `name`, `message` (or `raw`), and `valid: true` or `reason`, as in version 1. Version 1's cases hold for
every message they cover except one: a version 2 host's `hello` with `"protocol": 2` is valid here.
