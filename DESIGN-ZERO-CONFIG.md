# Design: Froglet and LilyFrame with zero configuration

Date: 2026-12-19. Branch `feat/zero-config`. Requirement P1.10 and measure F1 of
`Tools/FrogletEvals/DESIGN-AI-FIRST.md`. The author's request of the same day: a person with nothing installed asks any
coding agent (Claude Code, Codex, Cursor, ...) to "make me a site in LilyFrame". The agent finds one obvious command.
That command installs Froglet and makes a LilyFrame project that is already wired for agents. From then on, every file
the agent writes goes through Froglet's checks and certain repairs, and the person configures nothing.

Everything here is in the frog written in Froglet (`Tools/FrogCliSelfHost`), the npm packages (`installer/npm/`), one
starter and the site. No C# is changed.

## The path, as an agent meets it

```
npm create lilyframe@latest my-site     # 1 command: installs frog (npm), makes the project, wires the agent
cd my-site
npx frog build                          # or npm run build: builds ui/ into build/web/app.html, app.css, app.js
```

Without Node: `curl -fsSL <site>/install.sh | sh` (`installer/npm/install.sh`), then `frog new my-site --template lilyframe`.

The agent writes `ui/app.fletx`. Claude Code then runs the project's PostToolUse hook, `frog fix --hook`, which applies
Froglet's certain repairs to that file. It gives the agent back what it changed, what needs a check, and the errors
left. Other agents read `AGENTS.md`, which tells them to run `frog check` after each edit. Every agent can call
`frog_check` through `.mcp.json`. `frog build` and `frog run` print the same diagnostics, with the exact `write:` line
for each one.

## 1. Checks inside frog itself

An agent that never loads a hook still runs `frog build` or `frog run`, so these commands carry the checks themselves.

- **Diagnostics on failure.** A failed compilation in `frog build`, `run` or `test` prints every diagnostic with its
  hint and its `write:` line, the exact replacement line.
  - When at least one `write:` line is certain, one more line follows:
    `fix: frog fix <file> applies the write: lines; frog build and frog run never change a file.`
- **Formats.** `--format agent` and `--format agent-line` now apply to `build`, `run` and `test` as well as `check`.
  - They print one line per diagnostic, plus the later rounds: the errors that the certain repairs uncover.
  - The repairs are applied in memory only.
- **`FROG_FORMAT`.** This variable gives the default of `--format`. The project's `.claude/settings.json` sets
  `FROG_FORMAT=agent` for Claude Code's commands in that project.
  - frog does not guess that an agent is running from variables such as `CLAUDECODE`. If it did, every test script
    that an agent runs would see its expected human output change.
- **`build`, `run` and `test` never rewrite a file.** Reasons:
  - Rule R2 of the plan says repairing is an explicit command. Only `frog check` was given the right to repair, by the
    author's ruling of 2026-12-18.
  - A build runs in CI, in watchers and in loops. If it edited sources, a build would not be reproducible, and its
    result would depend on whether it ran before.
  - An agent that has just read a file would hold a stale copy and fail its next edit.
  - The rewrite is `frog fix`'s job: the hook calls it, and `frog check` runs it first.
- **Site projects.** A project whose `project.pad` says `site = "ui"` is a LilyFrame site:
  - a bare `frog build` builds that folder of screens into `build/web/` (`-o` changes it);
  - a bare `frog run` does the same, then names the page to open;
  - a bare `frog check` checks every `.fletx` file of that folder (with the certain repairs of `frog check`).

  `--native`, `--bytecode`, `--lib` and `--target` keep their meaning. Before this change, a bare `frog build` in such
  a project looked for `main.flet` and a C compiler.

## 2. What `frog new` writes for agents (in the project only)

`frog new`, `frog init` and `frog new --template` write the files below in the project, and nothing anywhere else.
`--no-agent-files` writes none of them.

| File | For | Content |
|---|---|---|
| `AGENTS.md` | Codex, Cursor, Claude Code (natively since 2.1.277 when there is no CLAUDE.md) | Unchanged: the rules, the AI folder, the commands |
| `CLAUDE.md` | Claude Code | Unchanged: `@AGENTS.md` (an import inside the project asks nothing) |
| `.mcp.json` | Claude Code, Cursor and others that read it | Unchanged: `froglet` = `frog mcp` |
| `.claude/settings.json` | Claude Code | New, below |

```json
{
  "env": { "FROG_FORMAT": "agent" },
  "hooks": {
    "PostToolUse": [
      { "matcher": "Write|Edit|MultiEdit",
        "hooks": [ { "type": "command", "command": "frog fix --hook", "timeout": 120 } ] }
    ]
  }
}
```

The facts below come from the Claude Code documentation as read on 2026-12-19 (hooks, settings, mcp and memory pages):

- The matcher holds only letters and `|`, so it is a list of exact tool names. `MultiEdit` is legacy, but keeping it
  costs nothing.
- The hook receives JSON on standard input, with `tool_name`, `tool_input` (`file_path` for Write and Edit) and `cwd`.
  It runs in Git Bash or `sh`, or in PowerShell on a Windows without Git Bash. `frog fix --hook` is one plain word list
  that reads the same in all three shells.
- Its answer is exit 0 and one JSON object on standard output:
  - `hookSpecificOutput.additionalContext` (with `hookEventName: "PostToolUse"`) is added to Claude's context next to
    the tool's result. This is the field that reaches the model.
  - When errors are left, `decision: "block"` and `reason` say so next to the result as well. The tool has already
    run, so "block" only puts the reason in front of Claude.
  - When there is nothing to say (a file that is not Froglet, or a file that compiles), the hook prints nothing and
    exits 0.
- A hook that rewrote the file says so in its text: "re-read the file before editing it again". The docs do not say
  whether Claude Code notices that a hook changed a file.
- Trust:
  - A project's hooks run once the person has trusted the folder, through the trust dialog Claude Code shows on its
    first start in that folder.
  - Claude Code asks once before it starts a server of a project's `.mcp.json`.
  - frog writes no `enableAllProjectMcpServers`. Approving a server stays the person's decision, and the docs say a
    project's own file cannot pre-approve it in an untrusted folder anyway.
- An existing `.claude/settings.json` is never merged nor changed. frog prints the lines to add.

### `frog fix --hook`

1. It reads the hook JSON on standard input and takes `tool_input.file_path` (or `notebook_path`). A relative path is
   resolved against `cwd`.
2. It acts only on `.flet`, `.fletx` and `.moss` files. For any other file it prints nothing and exits 0. It also
   stays silent on a file under `node_modules/`, `build/` or a dot folder.
3. `.flet` and `.fletx`: it runs `frog fix`'s own repair (`Cli.Fix.repairFile`) on the file, without its own copy of
   the repairs, and writes the file when a repair was kept.
4. `.moss`: `frog fix` does not repair a style. The hook repairs and checks each `.fletx` file of the same folder that
   includes the style. The style's errors (LF codes) come back with their `write` hint.
5. It answers with the lines `frog fix` prints (`fixed`, `undone`, `to check`, the errors left with `write:`), then one
   last line: "compiles" or "N errors left".

`fix/gaps-after-p3` owns the repairs and the MCP `frog_fix` tool. This lot only exports `FileFix`, `LineRepair` and
`repairFile` from `Cli/Fix.flet`, so the hook uses whatever repairs that branch adds.

## 3. One obvious bootstrap

### npm (Windows, Linux, macOS)

| Package | Holds | Licence |
|---|---|---|
| `froglet` | `bin/frog.js` (the `frog` command), `ai/` (the AI folder: rules, examples, starters, pack), `runtime/` (the C runtime sources that `frog run` and native builds compile), `checksums.json` | MPL-2.0 |
| `froglet-<os>-<cpu>` (`linux-x64`, `linux-arm64`, `darwin-x64`, `darwin-arm64`, `win32-x64`) | `bin/frog` or `bin/frog.exe` alone; `os` and `cpu` fields so npm installs only the matching one | MPL-2.0 |
| `create-lilyframe` | `index.js`: `npm create lilyframe@latest <dir>` | MPL-2.0 |

- This is esbuild's pattern: `froglet` lists the platform packages as `optionalDependencies`.
- Checksums:
  - `checksums.json` holds the SHA-256 of each platform binary, written when the packages are packed.
  - `frog.js` checks the binary against it before the first run.
  - It then keeps a stamp beside the binary, keyed by size and modification time.
  - A mismatch stops with the two hashes and runs nothing.
- `frog.js` sets `FROG_AI_HOME` to `froglet/ai` and `FROG_REPO_ROOT` to `froglet/runtime` when they are unset. It
  passes standard input, output and error through, and the exit code too, which `frog mcp` and the hook need.
- `create-lilyframe <dir>`:
  1. runs the frog of its own `froglet` dependency: `frog new <dir> --template lilyframe` (`--no-agent-files` is
     passed on);
  2. writes `package.json`: private, scripts `build`, `check` and `dev`, and `froglet` at the same version as a
     devDependency;
  3. rewrites the two commands of the agent files for a project whose frog sits in `node_modules`:
     - the hook becomes `npx --no frog fix --hook` (npx finds the project's `node_modules/.bin` from any folder in it,
       in sh, Git Bash and PowerShell);
     - the MCP server becomes `node ${CLAUDE_PROJECT_DIR:-.}/node_modules/froglet/bin/frog.js mcp`. `node` is a real
       executable on Windows, where `npx` is a `.cmd` that a server entry cannot start without a shell. `.mcp.json`
       expands `${VAR:-default}` in `args`;
  4. runs `npm install` in the project (`--no-install` skips it);
  5. prints the next commands.
- The package names are proposals: npm names and an npm organisation are the author's to choose and register. They
  are set in one file, `installer/npm/platforms.json`.

### Without Node

`installer/npm/install.sh` (macOS, Linux) and `installer/npm/install.ps1` (Windows) are the one-line installers of this
frog: `curl -fsSL <site>/install.sh | sh` and `irm <site>/install.ps1 | iex`. They need no Node.

- They take the same two tarballs npm would (`froglet` and `froglet-<os>-<cpu>`) from the registry
  (`FROGLET_REGISTRY`, default `https://registry.npmjs.org`).
- They check the binary against `checksums.json`.
- They lay it out as `~/.frog/bin/frog`, `~/.frog/ai` and `~/.frog/runtime`: the layout the frog looks for beside
  itself.
- They put `~/.frog/bin` on PATH.
  - macOS and Linux: `~/.frog/env`, sourced from `~/.profile`, from the top of `~/.bashrc` (so an agent's
    non-interactive `bash -lc` finds it) and from `~/.zshenv`.
  - Windows: the user's `Path`.

Then `frog new my-site --template lilyframe` gives the same project as `npm create`, with the hook `frog fix --hook`
(frog is on PATH). So one place to publish, npm, serves both paths.

The older installers (`installer/frog/install.sh`, `install.ps1` and `windows/frog.iss`) still ship the C# frog from
the forge's releases. Whether one path replaces the other is for the author to decide.

### The page for agents

- `Site/llms.txt` gives the one command first, then the commands an agent needs. It follows the llms.txt convention
  (a title, a one-line summary, links).
- `Site/content/en/tools/for-ai-agents.fletx` is the same text, as a page of the site.

### Where the LilyFrame template lives

In Froglet, as the starter `Tools/FrogletEvals/starters/interface/lilyframe/`, because `frog new --template` reads
starters there (the AI folder's `starters/`, which `installer/ai/assemble.sh` copies, and the `froglet` npm package
carries). The LilyFrame repository keeps no templates. It holds the engine, MOSS's C# side and the C# frog's
extension, and the extension's `desktop-app` template sits in Froglet too (`Examples/Extensions/lilyframe`). The
starter is:

- `project.pad` with `site = "ui"`;
- `ui/app.fletx` and `ui/app.moss`;
- `README.md`;
- `expected.txt` and `SOURCE.md`, as every starter has.

`frog new --template` copies a starter whole, so the starter's `README.md` is the project's README.

## 4. Proof (F1)

`installer/npm/test/first-use.sh <native frog> <work folder>` runs on the agents machine, offline, with a throw-away
`HOME`, the same way the P1.10 audit ran:

- It packs the three kinds of package (`npm pack`).
- It serves them from a local registry, `installer/npm/test/local-registry.mjs`, which uses Node's own `http` and
  listens on 127.0.0.1. It holds the packuments and the tarballs and makes no other request.
- `HOME/.npmrc` names that registry. The real `~/.npmrc`, `~/.claude` and `~/.frog` are never read nor written.
- It runs `npm create lilyframe@latest my-site`, then `npx frog build` in the project.
- It writes a `.flet` file holding a Rust form and a Froglet trap, then feeds the hook the JSON Claude Code sends.
  Each answer is checked.
- It counts the manual steps: the commands a person or an agent types between nothing installed and a built page.
