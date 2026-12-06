# The graph beside the code: pond in VS Code and JetBrains IDEs

pond (the frog tool `frogengine.pond`) understands a project's structure: its modules, files, symbols and the wires
between them. Tadpole is its graph. The Froglet extension for VS Code and the plugin for JetBrains IDEs show that graph
beside the code, so that a developer, or someone guiding an AI, can see what a file is connected to while reading it.

## Using it

- **VS Code.** Open a Froglet file and run **Pond: Open Graph to the Side** (the graph button in the editor's title
  bar, or the Command Palette). One panel opens beside the editors and follows whichever Froglet file is active, and
  its cursor.
- **Rider, IntelliJ IDEA and the other JetBrains IDEs.** Froglet files open in a split editor, as Markdown files do,
  with the graph hidden. The layout buttons at the top right of the editor, or **Pond: Open Graph to the Side**, show
  it beside that file; the project remembers the layout you chose last.

The graph starts on the **wires of the current file**. Its own picker switches to the **module**, the **project map**
or the **symbol under the cursor**; the editor remembers the choice for the workspace or project. Clicking a node
opens its file at its line. The graph takes the editor's colours and font, and changes with them.

## What it needs

pond itself, which the editor looks for in this order:

| | VS Code | JetBrains |
|---|---|---|
| 1 | the setting `froglet.pond.path` (a folder's own value only in a trusted folder, asked about once) | the property `-Dfroglet.pond.path=…` in the IDE's VM options |
| 2 | `pond` on the PATH, then on the login shell's PATH | `pond` on the PATH |
| 3 | `frog x pond`, when the project declares the tool | `frog x pond`, when the project declares the tool |

When none is found, the editor says how to get it: **Install pond** runs `frog tool install frogengine.pond` where
you can see it and answer frog; or add pond to the project (`frog add --tool frogengine.pond`), after which
`frog x pond` runs the version the project's lock pins.

pond is built on native code, so frog asks you once whether to run it (see frog's documentation on native tools). If
the graph says frog is waiting for that answer, **Answer in a Terminal** (VS Code) or **Answer in a Console**
(JetBrains) runs pond where you can read the question and answer it; the graph starts once it ends. The editors never
answer for you and never pass `--allow-native`.

## What it does on your machine

- One `pond view --serve --json --project <project root>` per project, started when a graph first needs it, from your
  home folder, never through a shell. pond listens on `127.0.0.1` only and answers only requests that carry the
  random token it made at its start. It stops when the editor closes (its standard input reaches its end), or five minutes after the last graph
  of that project closed.
- **Only in folders you trust.** Starting pond compiles the project, so it never starts in a VS Code folder in
  Restricted Mode or a JetBrains project you have not trusted, whichever pond was found.
- **The page cannot act on its own.** The graph is a web page served by pond, shown in a frame of a small page of the
  editor's own. It can ask the editor for one thing: to open a file at a line. The editor opens it only if, once
  links are resolved, it is a file inside the project and inside the workspace (VS Code) or the content roots
  (JetBrains). Nothing from the page runs a command or opens a URL; every message is checked against the protocol
  first, and the page cannot load anything but pond's own address.
- VS Code reaches pond through its port forwarding, so the graph works in Remote-SSH, WSL and dev containers, where
  pond runs beside the code.

The protocol between the editors, pond and Tadpole, with the cases every side tests against, is
[`Editors/PondEmbed/protocol-v1`](../../Editors/PondEmbed/protocol-v1/README.md). The audit of what each tool may do
in a folder you did not write is [`security.md`](security.md).
