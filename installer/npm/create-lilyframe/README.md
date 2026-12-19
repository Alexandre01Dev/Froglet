# create-lilyframe

```sh
npm create lilyframe@latest my-site
```

This makes a LilyFrame site in Froglet. The screen is `ui/app.fletx`, Froglet markup. Its style is `ui/app.moss`, typed MOSS. The build writes the HTML and CSS itself. The command then installs `froglet` (the `frog` command) in the project and builds the site once into `build/web/`.

The project is ready for AI agents:

- `AGENTS.md` (and `CLAUDE.md`, which imports it) tells the agent how to write Froglet and which commands to run.
- `.mcp.json` registers frog's MCP server, with the `frog_check` tool.
- `.claude/settings.json` holds a Claude Code hook. After each Write or Edit of a `.flet`, `.fletx` or `.moss` file, it runs `frog fix --hook`, which applies Froglet's certain repairs. It then tells the agent what it changed and what is left to fix.

Nothing is written outside the project.

Options, given after `--`:

- `--no-install`: makes the project without running `npm install` in it.
- `--no-agent-files`: leaves out the four agent files.

Then, in the project:

```sh
npx frog build      # build/web/app.html, app.css, app.js
npx frog check      # after each edit
```

Licence: MPL-2.0. The code of the project it makes is yours.
