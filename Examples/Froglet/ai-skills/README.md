# ai-skills: the skill, its sheets and a project's tools

`frog ai skills` writes what an AI agent needs to write Froglet in this project:

- `.agents/skills/froglet/SKILL.md` and `.claude/skills/froglet/SKILL.md`: the skill. After its front matter and a
  two-line opening it carries Froglet's whole rules text (the AI folder's `text/froglet-rules.md`, its
  `<!-- ex: ... -->` tags removed), then the index of its sheets, then how to start a project and the commands: an
  agent that loads the skill reads the rules at once and opens a sheet only for depth (measured on 2026-12-18, 120
  blind tasks, Haiku 5.5 low: the rules text alone passed 105 at about 5,900 input tokens an answer, every sheet
  pasted 100 to 103 at about 19,000);
- `sheets/<structure>.md` beside each: one short sheet per structure of the language (values, functions,
  control-flow, classes, records, interfaces, enums, generics, nullables, errors, async, actors, lists, maps,
  strings, modules, tests, io, screens, styles). Each holds the rules for that structure, two or three examples the
  compiler checked, and the mistakes agents coming from Kotlin, TypeScript, Python, Rust or C# make there. An agent
  opens only the sheet it needs;
- `AGENTS.md`, `CLAUDE.md`, `.mcp.json`;
- for a project with a `frog.lock`: the skills it accepted for its dependencies and its `tools { }`, and the MCP
  server of a tool whose package declares one (`ai-mcp.json`), once its native code is accepted.

The sheets are generated from the AI folder the installer writes (`~/.frog/ai`, or `$FROG_AI_HOME`) and from the
tables of `frog fix`. Without that folder the skill is written alone, with neither the rules nor the index, and one
line says how to get the folder.

## Run it (bash, as run on the agents machine)

The frog written in Froglet, hosted by the C# frog (`Tools/FrogCliSelfHost/tests/frog-hosted.sh`), with a throw-away
home holding the AI folder:

```bash
cp -r Examples/Froglet/ai-skills /tmp/ai-skills-demo        # a copy: the run writes files beside main.flet
mkdir -p /tmp/ai-skills-home/.frog
sh <feat/evals worktree>/installer/ai/assemble.sh <feat/evals worktree> /tmp/ai-skills-home/.frog/ai
printf 'ai\tskills\t/tmp/ai-skills-demo\nai\tskills\t/tmp/ai-skills-demo\n' > /tmp/ai-skills-batch.txt
HOME=/tmp/ai-skills-home FROG_HOSTED_CSFROG=Tools/FrogCli/bin/Debug/net10.0/frog \
    bash Tools/FrogCliSelfHost/tests/frog-hosted.sh --batch /tmp/ai-skills-batch.txt
```

With an installed frog of this branch: `frog ai skills`, twice. The first run prints

    Agent files of 'ai_skills_example' in /tmp/ai-skills-demo:
      wrote .agents/skills/froglet/SKILL.md
      wrote .agents/skills/froglet/sheets/ (20 of 20 sheets)
      wrote .claude/skills/froglet/SKILL.md
      wrote .claude/skills/froglet/sheets/ (20 of 20 sheets)
      wrote AGENTS.md
      wrote CLAUDE.md
      wrote .mcp.json (froglet)

and the second one says `kept` for each: the same bytes. Edit a sheet and run it again: frog keeps your text and
says so (`kept .agents/skills/froglet/sheets/classes.md: changed since frog wrote it ...`).

## PowerShell (not run on Windows)

```powershell
Copy-Item -Recurse Examples\Froglet\ai-skills $env:TEMP\ai-skills-demo
Set-Location $env:TEMP\ai-skills-demo
frog ai skills
frog ai skills
Get-Content .agents\skills\froglet\sheets\classes.md
frog check main.flet
```

## The tools of a project

`Tools/FrogCliSelfHost/tests/Skills.sh` builds a project declaring a fixture tool, `fixture.lint`, that ships the
skill `ai-skills/usage.md` and declares `lint mcp` in `ai-mcp.json` (the format: `Docs/PACKAGES.md`, "MCP servers of
a project's tools"). It is a native tool (`capabilities ffi`), so:

- without a recorded consent, `frog ai skills` exports the accepted skill to
  `.agents/skills/frogpkg-tool-fixture-lint/SKILL.md` and prints
  ``fixture.lint serves MCP (lint) but runs native code you have not accepted: run `frog x lint` once in a terminal (it lists its native files and asks), then frog ai skills again.``
- with it (`~/.frog/tools/native-consent.json`), `.mcp.json` gains
  `"lint": { "type": "stdio", "command": "frog", "args": ["x", "lint", "mcp"] }` and `AGENTS.md` its two `use` lines.

```bash
bash Tools/FrogCliSelfHost/tests/Skills.sh Tools/FrogCli/bin/Debug/net10.0/frog <ai folder> /tmp/<new folder>
```
