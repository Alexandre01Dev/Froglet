# froglet

`frog`, the command of the Froglet language, for Windows, Linux and macOS.

```sh
npm install --save-dev froglet     # in a project: npx frog <command>
npm install --global froglet       # everywhere: frog <command>
npm create lilyframe@latest my-site   # a LilyFrame site, wired for AI agents
```

- `frog new <name>` makes a project: `project.pad` and `main.flet`. It also writes the files an AI agent reads: `AGENTS.md`, `CLAUDE.md`, `.mcp.json` and `.claude/settings.json`. `--no-agent-files` leaves them out.
- `frog check`, `frog build`, `frog run` and `frog test` work on the project. `frog fix <file>` applies the certain repairs to a file the compiler refuses.
- `frog brief` prints the rules to read before writing Froglet. `frog example <word>` and `frog doc <name>` look things up.
- `frog mcp` serves the MCP tools.

The package holds:

- `bin/frog.js`, which runs the frog binary of your platform;
- `ai/`, the rules, examples, starters and lookup pack that `frog brief`, `frog example` and `frog doc` read with no network;
- `runtime/`, the C runtime that `frog run` and `frog build --native` compile with clang.

The binary comes from one optional dependency, `froglet-<os>-<cpu>`. Before its first run, `bin/frog.js` checks it against the SHA-256 in `checksums.json`.

Licence: MPL-2.0.
