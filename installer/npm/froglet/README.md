# froglet

`frog`, the command of the Froglet language, for Windows, Linux and macOS.

Install from the official Froglet distribution. Use Node.js 18 or later.

```sh
npm install -g https://get.froglet.run/froglet.tgz
frog --version
frog doctor
frog new hello
cd hello
frog check
frog run
```

## Updates

Run `frog upgrade --check` to query the package source. Run `frog upgrade` to update through npm.
The launcher preserves a global installation or updates the declaring project's dependency and lockfile.
The official tarball follows `https://get.froglet.run/froglet.tgz`, including an explicitly promoted prerelease.
Registry installations follow the configured registry's latest tag. Native `--back` and `--clean` do not apply.
For older launchers, repeat the original install command once after the new tarball is published.

Apple Silicon Macs and Linux x86-64 are supported. Intel Mac, Windows x64 and Linux ARM64 are experimental. Compiling native programs requires Clang and system build tools.

- `frog new <name>` makes a project: `project.pad` and `main.flet`. It also writes the files an AI agent reads: `AGENTS.md`, `CLAUDE.md`, `.mcp.json` and `.claude/settings.json`. `--no-agent-files` leaves them out.
- `frog check`, `frog build`, `frog run` and `frog test` work on the project. `frog fix <file>` applies the certain repairs to a file the compiler refuses.
- `frog brief` prints the rules to read before writing Froglet. `frog example <word>` and `frog doc <name>` look things up.
- `frog mcp` serves the MCP tools.

The package holds:

- `bin/frog.js`, which runs the frog binary of your platform;
- `ai/`, the rules, examples, starters and lookup pack that `frog brief`, `frog example` and `frog doc` read with no network;
- `runtime/`, the C runtime that `frog run` and `frog build --native` compile with clang.

The Cloudflare package downloads the executable for your platform on first use and saves it in `~/.frog/npm`. The registry build uses a platform-specific optional dependency. The launcher verifies the executable against the SHA-256 in `checksums.json` before each run. These checks do not apply to a development override set with `FROGLET_BINARY_PATH`.

See the included license files for the terms of each component.
