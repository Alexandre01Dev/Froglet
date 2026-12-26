# `frog lsp`: the language server of the frog written in Froglet

`frog lsp` serves the Language Server Protocol over its standard input and output, for any editor that speaks it.
It uses the `frog check --no-fix` compiler with syntax-only checks for manifest expressions. A program headed `target jvm`
or `target web` is checked for that target. A file that is not the program's first one is checked as a part of it: an import
that is not found from its own folder is looked for from the root of the project, or without a `project.pad` from the folder
above that holds a `main.flet`. It reads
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
| `textDocument/hover` | the declaration and the `///` comment above it, with the type a test narrows a variable to; the same for a name of another file, whatever its language (below); an `extern`'s library and symbol; the library's signatures |
| `textDocument/definition`, `typeDefinition` | in the file, in the module that an import or an include names, in the file of another language it is read from |
| `textDocument/references`, `documentHighlight`, `prepareRename`, `rename` | the places that name the same thing, not those that write the same word; across the project, open buffers first. An imported name is renamed in the import too. An `extern` without `as` gets `as "<its C symbol>"`, so that it stays bound to it. A name of the library or of a file of another language is not renamed: the answer says where to do it |
| `textDocument/documentSymbol`, `foldingRange`, `semanticTokens/full` | from the syntax tree, also while the file does not compile |
| `textDocument/completion` | by context, also on Ctrl+Space without a trigger character. After a dot: the members of the receiver's type, read from the syntax trees, so `page.` lists a page's ids and `page.more.` its element's methods while the file does not compile. At statement start: locals, parameters, globals, imported names, the library, keywords and snippets (`for`, `fun`, `if`, `match`, …). Inside an expression: the same without statement snippets. Where a type goes: types. After `import` or `include`: the modules beside the file and in the project, whatever their language (`physics`, with the detail `physics.h, C`), then the library's; after `import`, the languages too, and those only before a string. Inside `import m.{ }`: the names m offers and that are not written yet. Inside `include "…"` and `import c "…"`: the files they can name, and for C the headers of the installed libraries. Nothing in a comment or a string. Trigger characters: `.` `:` `<` `"` `/`, and `{` and space in imports and replacement headers. A list of more than 1,000 names is cut to those that hold what is typed |
| hover, definition, completion in an included `.html`, `.css` or `.moss` file | an id's member and handle type, a class's rule in the linked style sheet, a MOSS property's kind and keywords, a token's declaration; the classes the linked sheets style inside `class="…"`; MOSS properties, their keywords and the sheet's tokens |
| hover, definition, signature help on a function that shares its name | the one that the call gives its arguments to: by how many there are, their names, their types when they show |
| `textDocument/signatureHelp` | the function, the `init`, the record or the enum variant that a call names, from any file, and the argument the caret is in, given by its place or by its name; the comment's line about each parameter |
| `textDocument/codeAction` | `frog fix`'s repairs, the certain ones preferred, and the `import` of a name that another file offers: a Froglet file's, a header's |
| all of these in a file of a language with a grammar, and in the `.fgram` itself | below |
| `froglet/introspect/document`, `froglet/introspect/analysis`, `froglet/contractAccess` | as the C# server answers them |
| `froglet/languages`, `froglet/documentLanguage` | the languages with a grammar of the open projects, with their extensions, and whether a file is of one of them: the VS Code and Neovim extensions ask it, then treat such a file as they do Froglet's |

Positions are UTF-16 (`positionEncoding: "utf-16"`).

A name that cannot be told gets no answer: after `x.`, when the type of `x` is not known, hover says nothing rather than
showing another `sqrt`.

## Names of other files

A program takes names from other files: Froglet's, pages, style sheets, shaders, and files of C, Rust and the other languages
that frog calls (`Docs/design/foreign-files.md`). The server reads each of them as the Froglet module it is for the program, so
all of them answer alike, at once: no build is needed, no process starts, nothing is written.

```text
my-game/
  main.flet      import physics.{step, Vec2}
  physics.h      /** Where a falling thing is `dt` seconds later. */
                 Vec2 step(Vec2 at, Vec2 *speed, double dt);
```

- `import physics.{` lists what physics.h offers, with the types and the comments. A name that Froglet cannot use comes last,
  struck out, with the reason.
- Hover on `step` shows `fun step(at: Vec2, ref speed: Vec2, dt: Float): Vec2`, the comment of the header, the declaration as C
  writes it, and `physics.h:3`. Hover on `physics` says how many names it has, and how many cannot be used.
- Go to definition opens physics.h on the name, at the right column, never on a comment that says the word. A name that no file
  writes, as a method of the JDK or what a module of Python makes as it runs, has no definition.
- A problem of the header (one it includes is missing) shows in the header and at the import. An error about a name that cannot be
  used points to where the header declares it. A name written in another case or with other underscores is corrected:
  `sqlite3.sqlite3_stmt` is `Sqlite3Stmt`.
- `frog doc physics.h` prints the same thing in a terminal: the names, their comments, and those left out with the reason.
  `frog doc sqlite3.h open` prints only the names that hold `open`.

### Futures

`Future.` offers `all`, `any`, `race` and `withTimeout` from the embedded `std.future` module. Completion,
hover and signature help use its declarations and comments. For example, `race<T>(futures: List<Future<T>>): Future<T>`
shows the type of the call. Given `List<Future<Int>> jobs`, `await Future.race(jobs)` gives `Int` and
`await Future.all(jobs)` gives `List<Int>`. A Future value offers `then`, `detach` and `cancel`.

Go to definition opens `Tools/FletSelfHost/Bundled/std.future/future.flet` when the checkout found through
`FROG_REPO_ROOT` or the executable contains the same source. The library functions cannot be renamed.

### Replacing a module in a test

After `import mailer ` completion offers `as`. With `import mailer as mail;`, completion on `mail.` lists the
module's exports. Hover and definition on `mail.send()` follow the module, and a rename of `mail` stays in this file.
Edition 2026 provides the same editor support for `include mailer as mail;`.

In `mail_test.flet`, with `replace { mailer = fake }` above `import mailer.{send}`, hover and definition on `send()`
show `fake.flet`, including edits that have not been saved. In the header, `mailer` leads to the original module whose
signatures are required, and `fake` to the provider. Completion offers source modules on both sides of `=`, including
after `{` or a space. An explicit `from` or a file's `use` takes precedence.

The choice lasts for the request in the test. Opening `main.flet` alongside it still shows the ordinary `mailer.flet`
there. A folder with its own `project.pad` keeps its own modules.

In `project.pad`, completion in `features { … }` offers `flint.results = [declarative]`. Hover explains why ignoring a
`Result` gives FLINT1006. Where the return type allows `?`, the editor offers propagation as a change to check.

When checking a source file or looking up an import, `frog lsp` reads the project's literal settings, including
`sources`. It parses [manifest expressions](../../../Docs/MANIFEST.md) without opening their data or policy files,
even if the server inherits `FROG_PAD_ROOT`. This also applies to unsaved manifests and dependency discovery.
Completion and hover use the declared names. A malformed expression can still give `FLET1522` when a source
is checked. The server leaves computed `startup` unresolved; use the CLI in a trusted project to check values,
input files and policy calls. Opening a policy as a regular `.flet` document or importing a file from program
source still asks the editor to analyze that file independently.

## Languages with a grammar

A language written as a `.fgram` (`Docs/LANG-WORKBENCH.md`), of the project or installed, has a full editor with nothing else to
write. `prices.till` is known by the `languages` block of `project.pad`:

```text
shop/
  project.pad    languages { till = "till.fgram" }
  till.fgram     token NAME = /[a-z]+/ as variable   ...   Function = "define" name:NAME "(" ...
  prices.till    # What some articles cost.
                 define total(article: Article, extra: Int) as Int ...
  main.flet      include "prices.till" as prices;
```

Two things answer for it: the grammar (what may be written where, what each word is), and the Froglet that the file is lowered to
(the types, the names), each place of which leads back to the word that wrote it.

| In `prices.till` | Answer |
|---|---|
| diagnostics | the language's, all of them where the grammar says `recover`; once it reads, Froglet's on what it is lowered to, at the word that wrote it |
| hover | Froglet's type of the name, and the comment above it in the file; of a name of `@define` or `@ref`, its kind |
| completion | the words that the grammar takes there; where a name may go, the names in scope with their types, those of the kind of a `@ref`, and after a dot the members; in a hole of Froglet, Froglet's. Only what the token there can read is offered |
| signature help | on a call that is written as one, `total(bread, `, finished or not |
| definition, references | across files both ways: from `prices.total` in `main.flet` to the word in `prices.till`, and back |
| rename | the word in every file. A name made of it follows (`inn` gives `InnRoom`). Refused, with the reason: a word that the language does not read as a name, a keyword of Froglet, a name already there |
| symbols, folding | `@node`; without any, what the file declares in Froglet |
| colours | the `as` of each token, made exact by Froglet: a parameter, a type, a function; Froglet's own in a hole |

While the file does not read, its names stay as they last did.

For a [local kernel](../../../Examples/modular/kernel-many/README.md), the saved
project must map the grammar and grant `lowering-code` inside the workspace.
The server handles `workspace/didChangeWorkspaceFolders` without a restart.
Adding or removing a folder rechecks open files, including programs that import
another language. A removed folder loses its kernel permissions unless another
workspace root still covers it. Only file URIs can supply roots.
Completion lists all aliases from a successful answer. Hover shows each alias
and its final operation. Definition follows the chain to that declaration,
including from a source keyword when its rule calls the matching alias.
An invalid answer or a revoked grant removes all aliases immediately and
reports the problem in both the grammar and its source files.

For a `builder1` operation, the grammar and a matching source keyword
show the verified function type. Go to Definition opens `extend` in the
Froglet kernel, or the start of the original project-language module when
its generated positions have no source mapping. An invalid definition
removes the entire answer, including any aliases, until the error is fixed.

In a `.fgram`:

- every mistake shows at its place, though the compiler stops at the first; so does a template that does not write Froglet, a
  warning: the shortest file that uses it is made from the grammar and lowered. A mistake shows in the grammar even when only a file
  of its language is open;
- hover on a rule shows its text, its comment and what it is lowered to; on a token, its line; on a word of the format, what it
  does;
- definition and references follow `include` and `extends` in the grammars named by `project.pad` or `language.json` and in open
  grammars. They use unsaved edits to the pieces. With `include "show.fgram" { Value = Sum }`, `needs Value` in the piece leads
  to `Sum` in the grammar, and references to `Sum` include both sides of the binding. An `open` rule leads to its additions too.
  Closing a piece restores the positions on disk. In a grammar on its own, a rule or token with a single declaration
  is found directly in the current buffer's index. Words, operator tables, operations and their parameters have
  definitions and references of their own;
- rename follows rules, tokens, keywords, labels (in the annotations and templates too), kinds and modes in the current file;
- completion offers what goes there: rules and tokens in a rule, the labels of the rule in its template, Froglet around them, the
  colours after `as`. On a `token` or `skip` line it offers the remaining conditions after `not`, and names of tokens from all
  modes after `not after` and each comma in its list. After a token pattern it offers `finite` and `numeric`
  until one is chosen. Hover explains which range each checks.

The files of a language use its grammar as it was last saved: saving it checks again those that are open, and the programs that
include one. A grammar that is refused shows its error in them, and their names stay known by the last that was not. A language
that `project.pad` starts to name, or whose `language.json` comes or changes, is served in the files already open.

When a file has a mistake above the caret, completion there depends on the grammar: with `recover` the lines above are left as
they are, without it nothing below the mistake is known. The template check reads Froglet's syntax only: a wrong type in a template
shows in the files that use it.

### When a file changes

Each check keeps the list of what it looked at: files read, files looked for and not found, folders listed. When one of them
changes, the open programs that looked at it are checked again, and no other:

- an edit in the editor, saved or not, of a header, a page, or another Froglet file;
- a file changed, made or removed on the disk, when the editor says so (`workspace/didChangeWatchedFiles`). An editor that does
  not say it is not stuck: each save looks at the files again.

A file that is open is read from the editor, not from the disk. A save right after the check of an edit costs nothing.

While a header is being edited, what it says for a moment may not read: `Vec2 step(Vec2 at, dou`. The names that were there stay as
they last read until the file is saved, so the program does not fill with errors at each key. Saved so, the error shows.

### What the server asks of the editor

At the start it asks two things (`client/registerCapability`), if the editor can do them:

- to watch `.flet`, `.fletx`, `.fleti`, `.pad`, `.lock`, `.moss`, `.html`, `.css`, `.dew` and the files of every language that frog
  reads (`.h`, `.c`, `.rs`, `.py`, `.java`, `.cs`), `.fgram`, `language.json`, and the extensions of the languages with a grammar, once
  their project is seen;
- to send it the text of those that are open and are not Froglet. It answers nothing about them: clangd, rust-analyzer and the
  others go on serving them.

By their documentation, VS Code's client can do both, and Neovim's the first, but on Linux only when it is turned on; the plugin in
`Editors/Neovim` sends the open files. In an editor that does the first only, an edit of a header shows in the program once the
header is saved.

An open `.html`, `.css` or `.moss` file has its own diagnostics, from the compiler's own reader of includes: a MOSS
sheet always, a page or a style sheet once an open Froglet file includes it (an HTML file of another kind of project is
left alone). Editing it checks again only the open Froglet files that include it.

The project of a file is the nearest folder above it holding a `project.pad` (or a `.frogproj`); without one, the
file's own folder. References and rename read the `.flet` and `.fletx` files of the project.

A contract (`.fleti`) describes what a host implements, in lines that no program holds: it is not compiled, and has no
diagnostics.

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

A long header costs once. A file of another language is read when a program first names it, and kept until something that
reading it looked at changes. Of a module of more than 400 declarations, a check compiles only what the program names and what
that needs (`Compilation/ForeignUse.flet`): the rest was written by frog, and no error of the program is in it. On a Mac shared
with seven builds, from the opening of the program to the first hover, then for an edit of the program (processor time, collection
included):

| Header | First answer | An edit |
|---|---|---|
| `sqlite3.h`, 14,500 lines, 855 names | 98 ms | 10 ms |
| 10,000 lines that declare 5,300 names | 206 ms (160 ms of processor) | 24 ms |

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

- `Tools/FrogCliSelfHost/tests/Lsp.sh <native frog> <empty work folder>`: 142 checks, and one for each language that the
  frog calls besides C and Rust, in about a minute. One of them renames every name of a program in turn and compiles it
  each time.
- `Tools/FrogCliSelfHost/tests/LspMemory.sh <native frog> <work folder> [edits]`: 600 edits by default, about 11
  minutes.
  - It passes when the resident memory, the private memory and the runtime's held bytes level off: the last third's
    peak is at most 5% above the middle third's.
  - The process memory is a sawtooth (77 to 111 MiB on this PC) whose peaks keep rising for about 450 edits. The world
    stays at 7.5 MiB throughout. A run of 300 edits ends during that rise and fails without a leak.
- `py tests/lsp_client.py parity <frog> <repo> <work> <other server's command...> --files <file...>`: the same
  requests to `frog lsp` and to another server (the C# one: `dotnet FrogletLanguageServer.dll --stdio`), a table of
  the answers that are the same and the first that differ, per feature.
