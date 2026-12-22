# `frog lsp`: the language server of the frog written in Froglet

`frog lsp` serves the Language Server Protocol over its standard input and output, for any editor that speaks it.
Its diagnostics are those of `frog check --no-fix`: same compiler, codes, places and messages. It reads
`project.pad`, packages, and the `include` of `.html`, `.css`, `.moss` and `.fletx` files, so it does not report the
errors the C# server reports on code the newer compiler accepts. It never writes a file.

```
frog lsp [--stdio] [--verbose]
```

`--stdio` is accepted and ignored: standard input and output are the only transport. The other arguments an editor
adds, such as `--clientProcessId=…`, are ignored too. `--verbose` writes each check and its time to the standard
error.

## What it answers

| Request | Answer |
|---|---|
| `textDocument/didOpen`, `didChange` (ranges or the whole text), `didSave`, `didClose` | diagnostics in `textDocument/publishDiagnostics` |
| `textDocument/hover` | the declaration, with the type a test narrows a variable to; the library's signatures |
| `textDocument/definition`, `typeDefinition` | in the file, then across the project |
| `textDocument/references`, `prepareRename`, `rename` | across the project, open buffers first; a library name is not renamed |
| `textDocument/documentSymbol`, `foldingRange`, `semanticTokens/full` | from the syntax tree, also while the file does not compile |
| `textDocument/completion` | by context, also on Ctrl+Space without a trigger character. After a dot: the members of the receiver's type, read from the syntax trees, so `page.` lists a page's ids and `page.more.` its element's methods while the file does not compile. At statement start: locals, parameters, globals, imported names, the library, keywords and snippets (`for`, `fun`, `if`, `match`, …). Inside an expression: the same without statement snippets. Where a type goes: types. After `import` or `include`: module names; inside `include "…"`: the files an include can name. Nothing in a comment or a string. Trigger characters: `.` `:` `<` `"` `/` |
| hover, definition, completion in an included `.html`, `.css` or `.moss` file | an id's member and handle type, a class's rule in the linked style sheet, a MOSS property's kind and keywords, a token's declaration; the classes the linked sheets style inside `class="…"`; MOSS properties, their keywords and the sheet's tokens |
| `textDocument/signatureHelp` | the function a call names and the argument the caret is in |
| `textDocument/codeAction` | `frog fix`'s repairs, the certain ones preferred, and `import` of a name another project file exports |
| `froglet/introspect/document`, `froglet/introspect/analysis`, `froglet/contractAccess` | as the C# server answers them |

Positions are UTF-16 (`positionEncoding: "utf-16"`).

A file an editor holds open is read from the editor, not from the disk, by every check: an unsaved `counter.html`
changes the diagnostics of the `.flet` that includes it. Saving or closing a file checks the open Froglet files again,
except those whose last check read nothing that changed since (their text, the other open texts, the settings): a save
right after the check of an edit costs nothing. `workspace/didChangeWatchedFiles`, a file changed outside the editor,
checks every open file again.

An open `.html`, `.css` or `.moss` file has its own diagnostics, from the compiler's own reader of includes: a MOSS
sheet always, a page or a style sheet once an open Froglet file includes it (an HTML file of another kind of project is
left alone). Editing it checks again only the open Froglet files that include it.

The project of a file is the nearest folder above it holding a `project.pad` (or a `.frogproj`); without one, the
file's own folder. References and rename read the `.flet` and `.fletx` files of the project.

Each diagnostic carries, in `data`, the line `frog fix` would write (`write`), whether it is certain (`certain`) and
whether it joins the next line (`joinsNext`). The quick fix offers it: preferred when certain, titled "(to check)"
when `frog fix` only proposes it.

## Settings

Read from `initializationOptions` (`{"froglet": {"lsp": {...}}}`, or the object itself) and from
`workspace/configuration`, section `froglet`, its `lsp` object; `workspace/didChangeConfiguration` asks again.

| Setting | Default | Does |
|---|---|---|
| `warnings` | `true` | `false` shows errors only |
| `check` | `"change"` | `"save"` checks a file when it is saved, not as it changes |

## Editors

Each configuration below starts `frog lsp`. Give the full path of `frog` when it is not on the `PATH`. On Windows,
name `frog.exe`: Windows starts only a file whose name ends in `.exe`, and asks which app should open any other (the
VS Code, Neovim and JetBrains launchers turn a path to `frog` into the `frog.exe` beside it).

### VS Code

The Froglet extension (`Editors/VSCode`) starts `frog lsp` when `froglet.lsp.path` names a native `frog` (`frog.exe`
on Windows), or when the `FROGLET_LSP` variable does. A path to `FrogletLanguageServer.dll` still starts the C#
server with `dotnet`.

```json
{ "froglet.lsp.path": "C:/froglet/frog.exe", "froglet.lsp.warnings": true, "froglet.lsp.check": "change" }
```

### Neovim

The plugin in `Editors/Neovim` starts `frog lsp` when `FROGLET_LSP` names a native `frog`. Without the plugin
(Neovim 0.11 or later):

```lua
vim.filetype.add({ extension = { flet = "froglet", fletx = "froglet", fleti = "froglet" } })
vim.lsp.config("frog", {
  cmd = { "frog", "lsp" },
  filetypes = { "froglet" },
  root_markers = { "project.pad", ".git" },
  settings = { froglet = { lsp = { warnings = true } } },
})
vim.lsp.enable("frog")
```

### Helix

In `languages.toml`:

```toml
[language-server.frog]
command = "frog"
args = ["lsp"]

[[language]]
name = "froglet"
scope = "source.froglet"
file-types = ["flet", "fletx", "fleti"]
roots = ["project.pad"]
comment-token = "//"
indent = { tab-width = 4, unit = "    " }
language-servers = ["frog"]
```

### Zed

Zed attaches a language server through an extension. A dev extension (Extensions > Install Dev Extension) needs three
files:

`extension.toml`:

```toml
id = "froglet"
name = "Froglet"
version = "0.1.0"
schema_version = 1

[language_servers.frog]
name = "frog"
languages = ["Froglet"]
```

`languages/froglet/config.toml`:

```toml
name = "Froglet"
grammar = "froglet"
path_suffixes = ["flet", "fletx", "fleti"]
line_comments = ["// "]
```

`src/lib.rs` (with `zed_extension_api` in `Cargo.toml`, `crate-type = ["cdylib"]`):

```rust
use zed_extension_api as zed;

struct Froglet;

impl zed::Extension for Froglet {
    fn new() -> Self {
        Froglet
    }

    fn language_server_command(&mut self, _id: &zed::LanguageServerId, worktree: &zed::Worktree) -> zed::Result<zed::Command> {
        let frog = worktree.which("frog").ok_or("frog is not on the PATH")?;
        Ok(zed::Command { command: frog, args: vec!["lsp".into()], env: Default::default() })
    }
}

zed::register_extension!(Froglet);
```

Zed wants a Tree-sitter grammar for `grammar`; without one, leave the line out and the files open as plain text with
the server's diagnostics, hover and navigation.

### Sublime Text

With the LSP package, in `LSP.sublime-settings`:

```json
{
  "clients": {
    "frog": {
      "enabled": true,
      "command": ["frog", "lsp"],
      "selector": "source.froglet"
    }
  }
}
```

`source.froglet` is the scope of a Froglet syntax; Sublime reads the TextMate grammar of the VS Code extension
(`Editors/VSCode/syntaxes`) once converted to a `.tmLanguage` or `.sublime-syntax` file.

### Emacs

With Eglot (Emacs 29 or later):

```elisp
(define-derived-mode froglet-mode prog-mode "Froglet"
  (setq-local comment-start "// "))
(add-to-list 'auto-mode-alist '("\\.flet[xi]?\\'" . froglet-mode))
(with-eval-after-load 'eglot
  (add-to-list 'eglot-server-programs '(froglet-mode . ("frog" "lsp"))))
```

With lsp-mode:

```elisp
(with-eval-after-load 'lsp-mode
  (add-to-list 'lsp-language-id-configuration '(froglet-mode . "froglet"))
  (lsp-register-client
   (make-lsp-client :new-connection (lsp-stdio-connection '("frog" "lsp"))
                    :activation-fn (lsp-activate-on "froglet")
                    :server-id 'frog)))
```

### JetBrains IDEs

The plugin in `Editors/JetBrains` starts `frog lsp` when its setting `froglet.lsp.path` (or `FROGLET_LSP`) names a
native `frog`. With LSP4IJ instead: Languages & Frameworks > Language Servers > New Language Server, command
`frog lsp`, mapping the file name patterns `*.flet;*.fletx;*.fleti` to the language id `froglet`.

## Building it

`frog lsp` reads its messages with `std.cli.readText` and writes them with `std.cli.writeText`, two functions of the
native runtime that frogs built before them do not have (`Bundled/std.cli/README.md`). A frog built before them
cannot compile the tree that uses them, so a first build goes in two steps: the old frog builds a frog from the commit
that adds them (`Add std.cli.readText and std.cli.writeText…`), which does not use them yet; that frog builds the
tree with `frog lsp`.

## Speed and memory

A check is a whole `frog check --no-fix` of the file in memory, with the host's library read once per server. On this
PC: an edit of a small file without includes is diagnosed in about 10 ms; `include_html/main.flet` takes about 1.3 s,
most of it checking again, at every edit, the functions generated for `counter.html` (230) and `std.ui`. The checks
sit behind one function, `analyzeFile` (Cli/LspAnalysis.flet), so that an incremental front end, which keeps what did
not change between checks, can replace it.

The server never waits for a check to answer. A reader thread (`Cli/LspInput.flet`) reads the editor's messages into a
channel. The main loop takes every waiting message before it checks:
- requests are answered first, and `$/cancelRequest` is honoured;
- a burst of edits becomes one check of the last text, and the edited file goes first;
- after an edit of a file whose last check was slow (over 120 ms), the check waits 250 ms (400 ms past 1.5 s);
- a check whose text changed while it ran is dropped, not published.

Completion, hover and definition read the syntax trees, the library and the modules generated for includes, so they
never wait for a check. A running check is not interrupted yet: one arriving request waits at most one check. The
incremental front end's `stopWhen` will remove that wait.

After each check the server runs the runtime's cycle collector (`std.memory.collect`): the frog is built to collect
only past millions of candidates, a threshold made for one compile per process, and a server that compiles at every
edit would otherwise hold gigabytes of garbage within minutes. `froglet/introspect/analysis` answers `heldBytes`, what
the runtime's world holds after that collection.

## Tests

- `Tools/FrogCliSelfHost/tests/Lsp.sh <native frog> <empty work folder>`: 64 checks, about a minute and a half.
- `Tools/FrogCliSelfHost/tests/LspMemory.sh <native frog> <work folder> [edits]`: 600 edits by default, about 11
  minutes.
  - It passes when the resident memory, the private memory and the runtime's held bytes level off: the last third's
    peak is at most 5% above the middle third's.
  - The process memory is a sawtooth (77 to 111 MiB on this PC) whose peaks keep rising for about 450 edits. The world
    stays at 7.5 MiB throughout. A run of 300 edits ends during that rise and fails without a leak.
- `py tests/lsp_client.py parity <frog> <repo> <work> <other server's command...> --files <file...>`: the same
  requests to `frog lsp` and to another server (the C# one: `dotnet FrogletLanguageServer.dll --stdio`), a table of
  the answers that are the same and the first that differ, per feature.
