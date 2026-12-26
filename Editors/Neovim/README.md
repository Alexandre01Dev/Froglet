# Froglet for Neovim

Lightweight client for **froglet-lsp**, the Froglet language server. The plugin knows nothing of the
language: diagnostics, completion, hover, go-to-definition, symbols, semantic
highlighting, references and renaming all come from the server.

Requirements: **Neovim 0.11 or newer**, and the **.NET 10 SDK** if you start the server
from a build of the repository.

---

## MOSS (`.moss`)

Load the plugin at **startup**, before filetype detection (installation without a manager
below, or a non-lazy configuration). In the lazy.nvim example below, replace `ft = { "froglet" }` with
`lazy = false`. None of these modes attaches `froglet-lsp`.

The explicit choice of highlighting comes before detection: `vim.g.moss_mode = 'typed'` (the default value) uses
the `moss` filetype and its typed highlighting, while `vim.g.moss_mode = 'css'` uses the native CSS filetype and
highlighting directly, without loading the MOSS rules. Set the global variable in `init.lua` **before opening the files**.
To choose per existing file, a buffer variable set before detection takes precedence over the global variable:

```lua
vim.g.moss_mode = 'typed'
vim.api.nvim_create_autocmd('BufReadPre', {
  pattern = '*.css.moss',
  callback = function(event) vim.b[event.buf].moss_mode = 'css' end,
})
```

For a buffer that is already open, switch to CSS immediately with
`:lua vim.b.moss_mode = 'css'; vim.bo.filetype = 'css'`, or go back to typed with
`:lua vim.b.moss_mode = 'typed'; vim.bo.filetype = 'moss'`. Changing only the variable after detection does not reload
the highlighting. For a new file, choose the global mode before opening it or change the buffer afterwards as
above; `BufReadPre` only concerns existing files. Only the values `typed` and `css` are accepted; an
invalid value warns and uses `typed`.

The typed highlighting is approximate: the declaration and its `{` must be on the same line; CSS selectors
such as `style card { color:red }`, `tokens {}` and `breakpoints {}` can be mistaken for declarations. It can
also treat `//` in a CSS value or URL as a comment; use the plain `css` filetype for CSS.
Typed `//` comments are recognized at the start of a line or after a space; `/* ... */` comments and
CSS highlighting depend on the Vim runtime. The editor's choice does not select the semantic mode: LilyFrame explicitly
chooses typed MOSS or standard web CSS in the host/build. froglet-lsp attaches to `moss` buffers (diagnostics,
hover, completion and tokens from LilyFrame's MOSS compiler); no formatter and no provider of `.moss` modules to
Froglet is supplied.

The filetypes served (`froglet`, `fletx`, `moss`) come from the `Editors/Languages` registry, generated into
`ftdetect/froglet.lua` and `lua/froglet/registry.lua`. A language package of the workspace
(`.froglet/languages/<id>/`) is adopted when the server starts: `lua/froglet/languages.lua` reads `froglet/languages`,
adds its file names to `vim.filetype`, attaches the client to them and links their token types (`@lsp.type.<id>`) to
their `superType`. `.fletx` is highlighted as Froglet (`syntax/fletx.vim`) pending its markup.

For a project's `languages` settings and installed workbench grammars, `match.patterns`
paths start at the consuming project's root. Use one client per project, rooted beside
`project.pad`. The plugin skips project selectors if one client reports multiple workspace
folders, since the server combines their rules. An exact path such as `old/report.temp` wins over `old/*.temp` (direct children),
then the closest `old/**/*.temp` (including direct children), then the `.temp` extension.
Only the extension ignores case. Each client has its own rules. A nested project's client
takes precedence over its parent. A nested `project.pad` or `froglet.fletproj` also stops
the parent's rules before the nested client starts. Open a Froglet file to start the
client before opening a file of a project language. Restart it after editing selectors.

Tests without any external plugin, from the repository root:

```bash
lua Editors/Neovim/test/language_patterns.lua  # standalone; also runs with LuaJIT
nvim --headless --clean -l Editors/Neovim/test/moss.lua
nvim --headless --clean -l Editors/Neovim/test/languages.lua
```

With `frog lsp`, the plugin also sends the server the open files of other languages that a program can name (`physics.h`,
`words.rs`, `page.html`: `named_files` in `lua/froglet/registry.lua`), under the project's root. An edit of a header then shows at
once in the programs that import it, saved or not. Those buffers keep their filetype and their own servers. For files changed
outside Neovim the server asks to watch them; Neovim does not watch files on Linux by default.

## 1. Build the server

From the repository root:

```bash
dotnet build Tools/FrogletLanguageServer/FrogletLanguageServer.csproj -c Release
```

Check that it answers:

```bash
dotnet Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll --version
```

→ `froglet-lsp 0.1.0`

## 2. Install the plugin

### lazy.nvim

```lua
{
  dir = "/path/to/FrogEngine-Csharp/Editors/Neovim",
  name = "froglet",
  ft = { "froglet" },
  config = function()
    require("froglet").setup()
  end,
}
```

### packer.nvim

```lua
use({
  "/path/to/FrogEngine-Csharp/Editors/Neovim",
  config = function()
    require("froglet").setup()
  end,
})
```

### Without a plugin manager

```bash
mkdir -p ~/.config/nvim/pack/froglet/start
ln -s /path/to/FrogEngine-Csharp/Editors/Neovim \
      ~/.config/nvim/pack/froglet/start/froglet
```

Then in `init.lua`:

```lua
require("froglet").setup()
```

### With `vim.lsp.enable` (Neovim 0.11) or nvim-lspconfig

The plugin also provides `lsp/froglet_lsp.lua`. Once the repository is on the `runtimepath`:

```lua
vim.lsp.enable("froglet_lsp")
```

That is all — no need to call `setup()`.

## 3. How the plugin finds the server

In this order, the first that answers wins:

| Order | Source | Use |
|---|---|---|
| 1 | `vim.g.froglet_lsp_path` (or `cmd` given to `setup`) | You said so explicitly |
| 2 | `$FROGLET_LSP` | Your environment |
| 3 | `froglet-lsp` on the `PATH` (absolute entries only, started by its absolute path) | An installed release |
| 4 | A build inside the repository, **only** with `vim.g.froglet_lsp_allow_repository_build = true` | **Development only** |

The repository comes **last** on purpose: a local build must never silently hide an installed server. And it needs
your opt-in, in your own configuration: a folder you cloned can plant
`Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll` beside a `Froglet.sln`, and opening a file there must
not run it ([`Docs/froglet/security.md`](../../Docs/froglet/security.md)). Without the opt-in, a notification says
which build was skipped. A project's `.nvim.lua` could set the variable only if you enabled `exrc` and trusted that
file with Neovim's own `:trust`. The server is started from your home folder (`cmd_cwd`), never from the opened one.

```lua
-- In your own init.lua, if you develop Froglet in this repository:
vim.g.froglet_lsp_allow_repository_build = true
```

`nvim --headless --clean -l Editors/Neovim/test/trust.lua` checks these rules.

```lua
-- An executable…
vim.g.froglet_lsp_path = "/usr/local/bin/froglet-lsp"

-- …or directly the DLL built in step 1: `dotnet` is added for you.
vim.g.froglet_lsp_path =
  "/path/to/FrogEngine-Csharp/Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll"
```

Same for `$FROGLET_LSP`:

```bash
export FROGLET_LSP=/path/.../bin/Release/net10.0/FrogletLanguageServer.dll
```

To find out what was chosen:

```lua
:lua print(require("froglet").status())
```

## 4. Incompatible versions

The server announces its version in `serverInfo`. If it is older than the one the
plugin expects, a **warning** is shown and the session continues. A plugin that refuses to
start is far more annoying than a feature that behaves strangely, and the user
at least knows what to update.

## 5. Settings

```lua
require("froglet").setup({
  -- Explicit command, bypasses detection.
  cmd = { "dotnet", "/path/FrogletLanguageServer.dll", "--stdio" },

  -- Project root. By default: the nearest .frogproj, otherwise project.pad,
  -- otherwise the file's folder.
  root_dir = function(path) return vim.fn.fnamemodify(path, ":h") end,

  -- Client capabilities, for example those of nvim-cmp.
  capabilities = require("cmp_nvim_lsp").default_capabilities(),

  on_attach = function(client, bufnr)
    vim.keymap.set("n", "gd", vim.lsp.buf.definition, { buffer = bufnr })
    vim.keymap.set("n", "K", vim.lsp.buf.hover, { buffer = bufnr })
    vim.keymap.set("n", "grn", vim.lsp.buf.rename, { buffer = bufnr })
  end,

  -- Do not attach automatically; call require("froglet").attach(bufnr) yourself.
  auto_start = true,
})
```

To log on the server side:

```lua
vim.g.froglet_lsp_path = nil
require("froglet").setup({
  cmd = { "dotnet", "…/FrogletLanguageServer.dll", "--stdio",
          "--log-level", "debug", "--log-file", "/tmp/froglet-lsp.log" },
})
```

## 6. What you get

| Feature | Default Neovim shortcut |
|---|---|
| Diagnostics in the margin | automatic |
| Completion | `<C-x><C-o>` (or nvim-cmp) |
| Hover | `K` |
| Go to definition | `gd` |
| Document symbols | `gO` |
| References | `grr` |
| Rename | `grn` |
| Signature help | `<C-s>` in insert mode |
| Semantic highlighting | automatic |

**Natives open their contract.** `gd` on a native — `print`, `numbers.add`, `HttpServer`, an engine function —
opens its declaration in the `.fleti` contract that declares it; on a name imported from a package installed with
`frog`, it opens the package's real source. `:lua vim.lsp.buf.type_definition()` opens the native type of a
variable or a call, and `grr` inside a contract lists the uses in your project: the contract joins the server of the
buffer you came from rather than starting a second one. A contract you do not own — bundled with the server,
generated under `obj/Froglet`, or shipped by a package — opens `readonly` and `nomodifiable` (the server decides;
the reason is in `b:froglet_contract_reason`); a `.fleti` your project writes itself stays editable. Check it with
`nvim --headless --clean -l Editors/Neovim/test/navigation.lua` from the repository root.

In a Studio project (`*.frogproj`), completion also offers **the entities of your
scenes**, **the project's components**, **their properties** and **the paths of your assets**;
a missing asset is reported (`FROG2001`).

## 7. Highlighting

`syntax/froglet.vim` provides a classic highlighting that is deliberately basic: it covers the
moment when no server is attached yet. As soon as the server answers, its **semantic
highlighting** takes over and distinguishes what a regular expression cannot see — a
parameter from a field, a class from a variable.

## 8. Known limitation

In a **Studio** project, the engine functions (`createSprite`, `find`, `keyDown`…) are
currently reported as **undefined names**. The server's analysis host only loads
the standard library. This is not a defect of the plugin; see the corresponding section of
`LSP_SERVER_HANDOFF.md`.

## 8b. Run and debug (VM, IL, native C, web)

`:FrogletRun [vm|il|native|native-dev|web] [args…]` runs the current `.flet` file (or `project.pad`) through the
Froglet CLI in a terminal split: `frog run <file> --vm|--il|--native [--dev]`, or `frog build --target web <file>`.
The split is a real terminal, so frog shows a long native build's progress (clang at -O2 can take a minute) while you
keep editing; a notification says when the job ends. The CLI is `vim.g.froglet_cli_path` (a `.dll` runs with
`dotnet`), then `$FROGLET_CLI`, then `frog` on the PATH, then `~/.frog/bin`; a build of `Tools/FrogCli` inside the
folder only with `vim.g.froglet_cli_allow_repository_build = true`.

With [nvim-dap](https://github.com/mfussenegger/nvim-dap) installed, `setup()` registers the adapter `froglet`
(`frog debug`) and one configuration per backend: *Debug Froglet file (VM)* with breakpoints, and *Run Froglet file*
on IL, native (release or dev build) and web, which the adapter runs through `frog` without breakpoints, reporting the
native build as DAP progress. `nvim --headless --clean -l Editors/Neovim/test/run.lua` checks the commands and the
registration.

## 9. Check the installation

```bash
nvim --headless --clean -l Tests/Froglet.LanguageServer.Tests/Proofs/nvim-features.lua \
  Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll my-file.flet
```

This script does not use the plugin: it talks to the server directly, which lets you tell
which side the problem is on.
