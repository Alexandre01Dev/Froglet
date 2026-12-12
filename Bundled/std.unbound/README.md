# std.unbound: Scalpel's line to unbound-electron

`std.unbound` lets Scalpel, running natively in FrogLight, start an Electron app's code on unbound-electron, read what
it says and stop it. Its answers are the host's JSON text, passed through: the program decodes them itself
(`std.json`).

```flet
include std.unbound as unbound;

if (unbound.available()) {
    const probed = unbound.probe("C:\\Apps\\Demo");
    unbound.start("{\"id\":1,\"bundle\":\"C:\\\\Apps\\\\Demo\",\"settings\":null,\"vscode\":false}");
    const events = unbound.poll();
    unbound.stop(1);
}
```

## Who answers

| Where | What answers | Without it |
|---|---|---|
| a native library (`frog build --lib`) attached to a page | the page host, operation 192 (`text` the verb, `text2` its argument, the answer as text; [c-abi.md](c-abi.md)); LilyFrame's host answers only an app launched with FrogLight's `--app --grant unbound` and `--unbound-launcher <absolute path of bin/unbound-electron.js>` | FLET3006 |
| the virtual machine and typed IL | the `IFletUnboundHost` the host installs on `NativeUnboundModule` (`std` registers one that refuses) | FLET3006 |
| a web build | nothing: a page in a browser cannot start a program | FLET3006 |

The module stands for the `process` capability (it has programs started): an application requests it with
`capability process "why"` (FLET4202 without it).

## Functions

| Function | Asks | Answers |
|---|---|---|
| `available(): Bool` | `available` | whether this program may run unbound-electron |
| `probe(bundle: String): String` | `probe <bundle>` | `{ "kind": "asar"\|"folder", "path", "resources", "files", "bytes" }` or `{ "problem": "<why>" }` |
| `start(request: String): String` | `start <request>` | `{"ok":true}` at once; the run's events come through `poll` |
| `poll(): String` | `poll` | a JSON list of the events since the last poll: `unbound-started`, `unbound-log`, `unbound-exit`, `unbound-failed` |
| `stop(id: Int)` | `stop <id>` (the id as its decimal text) | nothing: the run's process tree ends |

A call the host refused (not granted, unknown verb) fails with FLET3006 and the host's reason.
