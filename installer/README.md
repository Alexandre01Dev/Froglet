# Installing frog

Today the release is on the forge, which answers only requests from its local network that carry a Forgejo token
(see "The forge asks for a token" below). Anyone else cannot download it yet.

| Where | How | What it installs |
|---|---|---|
| Windows | `frog-setup-<version>-win-x64.exe` | frog, `~\.frog\ai`, and the parts ticked: language server, VS Code extension, FrogLight, registry |
| Windows | `irm <release>/install.ps1 \| iex` | frog, `~\.frog\ai`, the registry; then offers `frog setup` |
| macOS, Linux | `curl -fsSL <release>/install.sh \| sh` | frog, `~/.frog/ai`, the registry; then offers `frog setup` |
| macOS, Linux | `brew install alexandre/frog/frog` ([homebrew/](homebrew/README.md)) | frog and the language server |

`<release>` is `https://forge.home.taillet.net/alexandre/froglet/releases/download/frog-v<version>`. The scripts
find the newest `frog-v*` release themselves. Unattended (an agent, a script): `sh -s -- --yes` after the pipe, or
`$env:FROG_YES = '1'` before `irm`. Without a terminal to ask, both scripts put frog on PATH anyway
(`--no-modify-path`, `-NoModifyPath` or `FROG_NO_MODIFY_PATH=1` prevent it). They never run `frog setup` unasked:
it downloads, and asks before each part.

Everything goes to `~/.frog` (`%USERPROFILE%\.frog`, or `FROG_HOME`): programs in `bin/`, the registry in `config`,
the PATH line in `env` (macOS and Linux), and what an AI agent reads in `ai/`.

## PATH

- **macOS, Linux.** `install.sh` writes `~/.frog/env`, which puts `~/.frog/bin` on PATH once, and sources it from
  `~/.profile` (login shells and the desktop session), `~/.bash_profile` or `~/.bash_login` when one exists, the top
  of `~/.bashrc` (before its "not interactive" return, so `ssh host frog` finds frog), `~/.zshenv` (every zsh, when
  zsh is there) and fish's `conf.d/frog.fish`. A second install adds nothing. For the terminal that ran the
  installer: `. "$HOME/.frog/env"`.
- **Windows.** The user's `Path` in the registry: every program started after the install sees it.
- Either way, an editor or an agent that was already running must be restarted to see frog. `.mcp.json` starts
  `frog` by name, so the program that runs the agent needs it on PATH.

## First steps

These work in a new project, with no network:

```sh
frog new hello              # frog new hello --ui: with a screen, ui/app.fletx and its style ui/app.moss
cd hello
frog run                    # frog test runs its tests, frog check checks without running
frog run --native           # compile it with a C compiler (cc, gcc, clang; MSVC on Windows), then run it
frog build --target web     # build it for a browser, into ../hello-web
```

- A bare `frog build` answers "Invalid command" in a new project: give a target as above, or `--lib` in a library.
- A screen is built as a folder: `frog build --target web ui -o out` writes `out/app.html`, `app.css` and `app.js`.
  Built as one file (`frog build --target web ui/app.fletx`), it writes `app.js` alone and the style is lost.
- `~/.frog/ai/examples/site` holds such a screen, to copy.

## For an AI agent

`~/.frog/ai` (`%USERPROFILE%\.frog\ai`) holds what an agent needs offline: `README.md` (what is there and the
order to read it in), `text/` (the rules, the examples, the interfaces), `starters/` (small runnable projects by
area), `examples/site/` (a screen and its style) and `pack/` (the lookup pack, when the release has it). Each
install replaces it whole. It comes from `installer/ai/assemble.sh`, which `build-release.sh` runs.

Point the agent at it from the project's `AGENTS.md` or `CLAUDE.md`; the line to paste is in
`~/.frog/ai/README.md`. In each project, `frog ai skills` writes the project's skill and `.mcp.json`.

## After the install

- `frog doctor` lists each part — frog on the PATH, the registry, the language server, the VS Code extension,
  FrogLight, a C compiler for `--native` — and the command that fixes what is missing.
- `frog setup` installs what is missing, asking first (`--yes`, `--only registry,lsp,vscode,froglight,pond`).
- `frog setup` also installs **pond** for the graph in VS Code, JetBrains and the browser, without asking (`--no-pond` skips
  it): the tool `frogengine.pond` from the registry, which carries tadpole's page and the Tadpole engine (a .NET 10
  program) beside pond, so no variable is needed (`POND_VIEW_DIST` and `TADPOLE_ENGINE` stay overrides). A pond already in
  `~/.frog/bin` that is not frog's launcher is kept in `~/.frog/bin/backup`. It then runs `pond --version` and a
  `pond view --serve --json` of its own (the embed page with the token, the `info` op, the engine's first answer) and
  prints `pond 0.x with page and engine`, or the exact fix. `frog doctor` shows the same: version, page, engine. The
  registry's cooldown applies as for any tool (`--allow-new` takes a version younger than it).
- `frog update --self` (or `frog update` outside a project) updates frog and what `frog setup` installed.

## The parts

- **frog**: one file that embeds the .NET runtime (`Tools/FrogCli`).
- **Language server**: `froglet-lsp`, also one file with the runtime inside, so editors need no .NET. The VS Code
  extension finds it on the PATH first; the extension also carries a portable server for machines with the .NET 10
  runtime (`Editors/VSCode/scripts/bundle-server.js`).
- **VS Code extension**: `froglet-language-<version>.vsix`, installed with `code --install-extension`.
- **FrogLight**: built from the lilyframe repository (`native/froglight`); a release carries it for the platforms it
  was given (`build-release.sh --froglight <rid>=<file>`).
- **Registry**: `registry = <url>` in `~/.frog/config`, used when neither `--registry`, `FROG_REGISTRY` nor the
  manifest names one. The URL is `FrogToolchain.RegistryUrl`, repeated in `install.ps1`, `install.sh` and
  `windows/frog.iss`.

## Making a release

1. Bump `FrogVersion.Text` (`Froglet.Packages/FrogHttpRegistry.cs`); a published release is never replaced.
2. Build every platform into one folder (Git Bash on the PC, or the agents VM; the Windows setup is built only on
   Windows):

   ```sh
   bash installer/release/build-release.sh --froglight win-x64=<path>/froglight.exe
   ```

   It refuses to ship a frog without MOSS: `LILYFRAME_ROOT` must name a LilyFrame checkout, each built frog must
   carry `Froglet.Moss.dll`, and the frog of the machine's own platform must build `installer/ai/examples/site` into
   a page with its CSS. Each frog archive also carries `ai/` (`installer/ai/assemble.sh`).

3. Publish it as the Forgejo release `frog-v<version>`, on the PC that holds the token:

   ```powershell
   .\installer\release\publish-release.ps1 -Dir artifacts\release\<version>
   ```

4. Update the Homebrew tap: `bash installer/homebrew/update-tap.sh artifacts/release/<version>/frog.rb`.

A release folder can also be used as it is, without the forge: `FROG_DOWNLOAD_BASE=<folder or https URL>` for the
scripts and frog, or `frog setup --from <folder>`.

## The forge asks for a token

The forge is behind an authenticating proxy that lets through LAN requests carrying a Forgejo token. Until releases
are public somewhere, the installers and frog send `FROG_DOWNLOAD_TOKEN` (Homebrew: `HOMEBREW_FROG_DOWNLOAD_TOKEN`)
with their requests to the forge, and only to it. The Windows setup needs nothing: it carries its parts.

## Windows setup: why Inno Setup

[`windows/frog.iss`](windows/frog.iss), compiled by Inno Setup 6 (`ISCC.exe`; `winget install JRSoftware.InnoSetup`).

- It makes the single `.exe` asked for; WiX makes an `.msi` and needs its Burn bundler on top for an `.exe`.
- Per-user without administrator rights (`PrivilegesRequired=lowest`), a components page, an uninstall entry in
  Settings > Apps, and upgrades in place by its fixed `AppId`: all built in, in one script file.
- Licence: Inno Setup is free; since 6.5 its authors ask commercial users to buy a licence, which its licence text
  does not require. WiX v6 and later ask organisations that make money with it for the Open Source Maintenance Fee.
  Both are worth a look before frog is sold.
- The setup copies the ticked parts to `~\.frog\share` and runs `frog setup --yes --only <parts>`, so the setup and
  the command line install them the same way; its log is `~\.frog\setup.log`.

## Signing (not done yet)

- **Windows**: the setup and `frog.exe` are unsigned, so SmartScreen warns ("Windows protected your PC" → More info →
  Run anyway). Signing needs a code-signing certificate — an OV or EV certificate from a CA (EV removes the
  SmartScreen warning at once; OV builds reputation over downloads), or Azure Trusted Signing — and `signtool sign
  /fd sha256 /tr <timestamp URL> /td sha256` on `frog.exe`, `froglet-lsp.exe` and the setup (Inno Setup's `SignTool=`
  setting signs the setup and its uninstaller).
- **macOS**: the programs are built off a Mac and unsigned; the installers sign them ad hoc on the machine, which is
  enough for a program the user installed themself. Distribution without that step needs an Apple Developer ID
  certificate, a hardened-runtime signature and notarization (`xcrun notarytool`).
- **Linux**: the `.sha256` files and `release.json` are checked by every installer; a detached signature (minisign or
  GPG) of `release.json` would let them check who made the release, not only that it arrived whole.
