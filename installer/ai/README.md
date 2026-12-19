# Froglet for an AI agent

The frog installer put this folder at `~/.frog/ai` (Windows: `%USERPROFILE%\.frog\ai`). It holds what an agent
needs to write Froglet with no network. Each install of frog replaces it: do not edit it, copy from it.

To point an agent here, put this line in the project's `AGENTS.md` or `CLAUDE.md`:

> This project is written in Froglet (`.flet`, `.fletx`, `.moss`). Before writing code, read
> `~/.frog/ai/README.md`, then follow `~/.frog/ai/text/froglet-rules.md`.

## What to read, in this order

1. `text/froglet-rules.md`: the rules. Write only the forms it lists.
2. `text/froglet-examples.md`: verified programs. Copy their forms.
3. `text/interfaces.md`: screens (`.fletx` markup) and their styles (`.moss`).
4. `starters/README.md`: small runnable projects, by area. Copy one; do not start from an empty file.
5. `examples/site/`: one screen and its style, built into a web page.
6. `pack/`, when this release has it: the lookup pack. Search it with grep before you guess a member.
   Each example it names is a folder `pack/examples/<id>/`: `solution.flet`, `prompt.md` with its exact
   output, and `driver.flet` when something calls the example.
7. `guarantees.md`: what `frog check` guarantees about a program, what still fails when it runs, what nobody
   checks. Test what it lists as failing at run time; review what it lists as trusted.

## Commands

| To | Type |
|---|---|
| make a project | `frog new <name>` (with a screen: `frog new <name> --ui`) |
| check, run, test | `frog check`, `frog run`, `frog test` |
| compile it to a native program | `frog run --native` (needs a C compiler: cc, gcc or clang) |
| build the project for the web | `frog build --target web` (writes `../<name>-web`) |
| build a screen into a page | `frog build --target web ui -o out` (writes `out/app.html`, `app.css`, `app.js`) |
| read about an error code | `frog explain <code>` |
| list what the project trusts without checking | `frog audit` (`--format agent`; `--strict` fails on an item `audit.lock` does not list) |
| check again on each save, printing only what changed | `frog check --watch --format agent` |
| give the project a skill and an MCP entry | `frog ai skills` (writes `.agents/skills/froglet/SKILL.md` and `.mcp.json`) |

## Traps of this frog

- A bare `frog build` in a new project fails with "Invalid command". Use a form from the table.
- `frog build --target web ui/app.fletx` (one file) writes `app.js` alone: the style and the page are lost, and
  nothing says so. Build the folder. Where `text/interfaces.md` says the build writes the page, it means the folder.
- `frog check` and the MCP tool `frog_check` refuse a `.fletx` file. Check a screen by building it.
- `FLET1280` on `include "app.moss"` means this frog was built without MOSS. Say so; do not drop the styles. The
  released frog has MOSS.
- `.mcp.json` starts `frog` by name. The program that runs the agent must have `~/.frog/bin` on its PATH. The
  installer adds it to the shells' startup files; an agent or editor started before the install must be restarted.
