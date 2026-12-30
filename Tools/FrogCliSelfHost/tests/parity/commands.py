#!/usr/bin/env python3
"""The commands and options of the C# frog and of the frog written in Froglet, read from their sources.

  commands.py            prints how many each one has, and what only one of them has
  commands.py --check    checks dispatch, aliases, raw routes and representative options
  commands.py --write    writes Docs/design/frog-cli-parity.md, one line per command and per option

C# frog, Tools/FrogCli: a command is an arm of the `command switch` of Cli.cs; its options are the ones the arm's method reads
(`_args.Flag("x")`, `_args.Value("x")`, a name compared with a repeated option's), in it and in every method of Cli it calls,
as long as CliArguments.cs declares them; `frog bind` reads its own command line, whose options are the `case "--x"` of its
parser. New frog, Tools/FrogCliSelfHost/src/Cli: a command is a name `args.command` is compared with, including in dispatch, or the first word of the
raw arguments to runCli; its options are the ones read (`hasFlag("x")`, `getValue("x")`, `getValues("x")`) by the functions the command
line `args` is handed to; a command that reads the raw arguments has the "--x" its functions name.

An option that every command reads (the C# frog's --plain, --page-reset…) is listed once, under "every command". This says
which options a command reads, not that both frogs do the same with it: the Cli*.sh tests and parity.py compare that.
commands.tsv beside this script holds the few notes written by hand: <command or command --option> <tab> <note>.
"""
import os, re, sys, subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "../../../.."))
CSHARP = os.path.join(ROOT, "Tools/FrogCli")
FROGLET = os.path.join(ROOT, "Tools/FrogCliSelfHost/src/Cli")
REPORT = os.path.join(ROOT, "Docs/design/frog-cli-parity.md")
EVERY = "(every command)"


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def bare(text, csharp):
    """The code without its comments and with empty strings' contents kept: only comments are dropped."""
    out, i = [], 0
    while i < len(text):
        two = text[i:i + 2]
        if two == "//":
            i = text.find("\n", i) if text.find("\n", i) >= 0 else len(text)
        elif two == "/*":
            i = text.find("*/", i) + 2 if text.find("*/", i) >= 0 else len(text)
        elif csharp and text[i:i + 3] == '"""':
            end = text.find('"""', i + 3)
            out.append('""'); i = end + 3 if end >= 0 else len(text)
            while text[i:i + 1] == '"': i += 1
        elif text[i] == '"':
            j = i + 1
            while j < len(text) and text[j] != '"' and text[j] != "\n":
                j += 2 if text[j] == "\\" else 1
            out.append(text[i:j + 1]); i = j + 1
        elif csharp and text[i] == "'":
            j = i + 1
            while j < len(text) and text[j] != "'" and text[j] != "\n":
                j += 2 if text[j] == "\\" else 1
            out.append("' '"); i = j + 1
        else:
            out.append(text[i]); i += 1
    return "".join(out)


def body_at(text, start):
    """The text from `start` to the end of the declaration there: its braces closed, or its `;` outside of them."""
    depth, i, quoted = 0, start, False
    while i < len(text):
        c = text[i]
        if quoted:
            if c == "\\": i += 1
            elif c == '"' or c == "\n": quoted = False
        elif c == '"': quoted = True
        elif c in "{[(": depth += 1
        elif c in "}])":
            depth -= 1
            if depth == 0 and c == "}": return text[start:i + 1]
        elif c == ";" and depth == 0: return text[start:i + 1]
        i += 1
    return text[start:]


def calls_with(text, word):
    """The functions called with `word` among their arguments, and the names given as strings beside it."""
    called, given = set(), set()
    for m in re.finditer(r"(?<![\w.])(\w+)\(", text):
        depth, i = 1, m.end()
        while i < len(text) and depth:
            depth += {"(": 1, ")": -1}.get(text[i], 0); i += 1
        inside = text[m.end():i - 1]
        if re.search(r"(?<![\w.])" + word + r"(?!\w|\.)", inside):
            called.add(m[1]); given |= set(re.findall(r'"([a-z][a-z-]*)"', inside))
    return called, given


def closure(first, calls):
    seen, left = set(), [first]
    while left:
        name = left.pop()
        if name in seen: continue
        seen.add(name); left += [n for n in calls.get(name, ()) if n not in seen]
    return seen


def csharp():
    if os.path.isfile(os.path.join(CSHARP, "CliArguments.cs")):
        texts = {n: bare(read(os.path.join(CSHARP, n)), True) for n in sorted(os.listdir(CSHARP)) if n.endswith(".cs")}
    else:
        def archived(*args):
            return subprocess.check_output(["git", "-C", ROOT, *args], encoding="utf-8")
        reference = read(os.path.join(ROOT, "Tools/FrogCliSelfHost/bootstrap/managed.rev")).strip()
        names = archived("ls-tree", "--name-only", reference + ":Tools/FrogCli").splitlines()
        texts = {n: bare(archived("show", reference + ":Tools/FrogCli/" + n), True)
                 for n in names if n.endswith(".cs")}
    declared = set(re.findall(r'"([a-z][a-z-]*)"', body_at(texts["CliArguments.cs"], texts["CliArguments.cs"].index("ValueOptions"))))
    for table in ("RepeatableOptions", "FlagOptions"):
        declared |= set(re.findall(r'"([a-z][a-z-]*)"', body_at(texts["CliArguments.cs"], texts["CliArguments.cs"].index("HashSet<string> " + table))))
    methods = {}
    for name, text in texts.items():
        if not (name.startswith("Cli.") or name == "Cli.cs"): continue
        for m in re.finditer(r"^    (?:private|internal|public)(?: static)?(?: async)? [\w<>?,.\[\]() ]+? (\w+)(?:<\w+>)?\(", text, re.M):
            methods.setdefault(m[1], "")
            methods[m[1]] += body_at(text, m.start())
    # Include expression-bodied properties such as WantsTracy, WantsWizard and TargetsJvm.
    properties = {}
    for text in texts.values():
        for m in re.finditer(r"^    private bool (\w+) => ([^;]+);", text, re.M):
            if "_args." in m[2]: properties[m[1]] = m[2]
    for name, body in list(methods.items()):
        for prop, expression in properties.items():
            if re.search(r"\b" + re.escape(prop) + r"\b", body):
                methods[name] += "\n" + expression
    # RunAsync is another command line (frog config runs frog add): its options are not this command's.
    calls = {n: set(re.findall(r"(?<![\w.])(?<!new )(\w+)\(", b)) & set(methods) - {n, "RunAsync"} for n, b in methods.items()}
    reads = {n: set(re.findall(r'_args\.(?:Flag|Value)\("([a-z-]+)"\)', b)) | (set(re.findall(r'"([a-z-]+)"', b)) & declared if "_args.Repeated" in b else set())
             for n, b in methods.items()}
    for name, body in methods.items():
        reads[name] |= set(re.findall(r'\bListFlag\("([a-z-]+)"\)', body))
        if "_args.Flag(option.Flag)" in body:
            reads[name] |= set(re.findall(r'\("([a-z-]+)",\s*RunTier\.', body))
        if "invoke" in reads[name] and "_args.Repeated" in body:
            reads[name].add("arg")
    main = methods["RunAsync"]
    options, aliases = {}, {}
    for m in re.finditer(r'((?:"[a-z]+"(?: or )?)+) => (.*?)(?=,\n)', main[main.index("command switch"):], re.S):
        names = re.findall(r'"([a-z]+)"', m[1])
        aliases[names[0]] = names[1:]
        found = set(re.findall(r'_args\.Flag\("([a-z-]+)"\)', m[2]))
        for method in re.findall(r"\b([A-Z]\w*)\(", m[2]):
            for each in closure(method, calls): found |= reads.get(each, set())
        options[names[0]] = sorted(found & declared)
    options["bind"] = sorted(set(re.findall(r'"--([a-z-]+)"', texts["Cli.Bind.cs"][texts["Cli.Bind.cs"].index("class BindCommandLine"):])))
    options["help"], aliases["help"] = [], []
    # What the start of every command reads, and no command of its own.
    always = set(re.findall(r'_args\.(?:Flag|Value)\("([a-z-]+)"\)', main)) & declared - set().union(*map(set, options.values()))
    always |= {"no-color", "plain"}
    return options, aliases, sorted(set(always)), declared


def froglet():
    functions, texts = {}, {}
    for name in sorted(os.listdir(FROGLET)):
        if not name.endswith(".flet"): continue
        text = bare(read(os.path.join(FROGLET, name)), False)
        texts[name] = text
        names = dict(re.findall(r"^(?:export )?(?:async )?fun (\w+)()", text, re.M))
        imports = {}
        for m in re.finditer(r"^import Cli\.(\w+)\.\{([^}]*)\}", text, re.M):
            for each in re.findall(r"\w+", m[2]): imports[each] = m[1] + ".flet"
        for m in re.finditer(r"^(?:export )?(?:async )?fun (\w+)", text, re.M):
            functions[name, m[1]] = (body_at(text, m.start()), names, imports)
        for m in re.finditer(r"^(?:export )?class (\w+)", text, re.M):
            names[m[1]] = ""
            functions[name, m[1]] = (body_at(text, m.start()), names, imports)

    def target(file, word, names, imports):
        return (file, word) if word in names else ((imports[word], word) if word in imports else None)

    accepted = set()
    for name in ("CliArgs.flet", "CommandNames.flet"):
        for m in re.finditer(r"^(?:export )?fun (?:isValueOption|isKnownFlag|referenceValueOption|referenceFlagOption)\b", texts.get(name, ""), re.M):
            accepted |= set(re.findall(r'"([a-z][a-z-]*)"', body_at(texts[name], m.start())))
    calls, raw, reads = {}, {}, {}
    for (file, name), (body, names, imports) in functions.items():
        inside = body[body.find("{"):]
        with_args, given = calls_with(inside, "args")
        # A name given beside the command line, or one of a list a loop reads: options too.
        for m in re.finditer(r'for \((\w+) in \[([^\]]*)\]\) \{', inside):
            if re.search(r"\.(?:hasFlag|getValue|getValues)\(" + m[1] + r"\)", inside[m.end():]): given |= set(re.findall(r'"([a-z-]+)"', m[2]))
        reads[file, name] = set(re.findall(r'\.(?:hasFlag|getValue|getValues)\("([a-z-]+)"\)', body)) | (given & accepted if with_args or given else set())
        if "args.sent" in body: reads[file, name] |= {"invoke", "arg"}  # kept together, in the order of the command line
        calls[file, name] = {t for w in with_args for t in [target(file, w, names, imports)] if t in functions}
        every = re.findall(r"\b(\w+)\(", inside)
        raw[file, name] = {t for w in every for t in [target(file, w, names, imports)] if t in functions}
    options, first = {}, {}
    for file, name in (("Commands.flet", "runCli"), ("Commands.flet", "dispatch"), ("Ported.flet", "runPorted")):
        if (file, name) not in functions: continue
        body, names, imports = functions[file, name]
        for line_match in re.finditer(r"^.+$", body, re.M):
            line = line_match[0]
            said = re.findall(r'(?:args\.command|\bcommand) == "([a-z]+)"', line)
            for command in said:
                options.setdefault(command, set())
                options[command] |= set(re.findall(r'args\.(?:hasFlag|getValue)\("([a-z-]+)"\)', line))
                for w in re.findall(r"\b(\w+)\(", line):
                    t = target(file, w, names, imports)
                    if t in functions:
                        for each in closure(t, calls): options[command] |= reads[each]
                if line.rstrip().endswith("{"):
                    block = body_at(body, line_match.start())
                    options[command] |= set(re.findall(r'args\.(?:hasFlag|getValues?)\("([a-z-]+)"\)', block))
                    for w in re.findall(r"\b(\w+)\([^()]*\bargs\b", block):
                        t = target(file, w, names, imports)
                        if t in functions:
                            for each in closure(t, calls): options[command] |= reads[each]
        for m in re.finditer(r'rawArgs\[0\] == "([a-z]+)"\) \{', body):
            block = body_at(body, m.end() - 1)
            options.setdefault(m[1], set())
            for w in re.findall(r"\b(\w+)\(rawArgs\b", block):
                t = target(file, w, names, imports)
                if t in functions:
                    for each in closure(t, raw):
                        options[m[1]] |= set(re.findall(r'"--([a-z-]+)"', functions[each][0]))
    # RegistryInstall stores the arguments on the instance before fetching.
    for command in ("install", "add", "remove", "update", "tool", "build", "check", "run", "migrate"):
        if command in options:
            options[command] |= reads.get(("RegistryInstall.flet", "RegistryInstall"), set())
    # An installer stores its CliArguments on the registry resolver. A project with a tools
    # block also hands them to installProjectTools before it writes the lock.
    for command in ("install", "add", "remove", "update", "migrate"):
        if command in options:
            for each in closure(("ToolCommands.flet", "installProjectTools"), calls):
                options[command] |= reads.get(each, set())
    # fmt is deliberately routed to refuseCommand rather than to a formatter.
    if 'name == "fmt"' in texts["CommandNames.flet"]:
        options.setdefault("fmt", set())
    for name in re.findall(r'\bcommand == "([a-z]+)"', texts["CliArgs.flet"]):
        if name in options:
            for test in re.findall(r'if \([^{}\n]*command == "' + name + r'"[^{}\n]*\)', texts["CliArgs.flet"]):
                options[name] |= set(re.findall(r'(?:name|rest) == "([a-z-]+)"', test))
    options.setdefault("help", set())
    aliases = {}
    if "CommandNames.flet" in texts:
        for a, c in re.findall(r'if \(name == "([a-z]+)"\) \{ return "([a-z]+)"; \}', texts["CommandNames.flet"]): aliases.setdefault(c, []).append(a)
    return {c: sorted(o) for c, o in options.items()}, aliases, accepted, set().union(*reads.values())


def rows():
    old, old_aliases, always, declared = csharp()
    new, new_aliases, accepted, everywhere = froglet()
    # A terminal without colours is all the new frog knows: --plain and --no-color are what it does.
    anywhere = everywhere | {"plain", "no-color"}
    lines = [(EVERY, "--" + o, "both" if o in accepted and o in anywhere else "only C#") for o in sorted(set(always) | {"help", "version"})]
    for command in sorted(set(old) | set(new)):
        where = "both" if command in old and command in new else "only C#" if command in old else "only new"
        names = sorted(set(old_aliases.get(command, [])) | set(new_aliases.get(command, []) if command in new else []))
        lines.append((command, "", where))
        if names:
            for alias in names:
                a, b = alias in old_aliases.get(command, []), alias in new_aliases.get(command, [])
                lines.append((command, "= frog " + alias, "both" if a and b else "only C#" if a else "only new"))
        if where == "both":
            for option in sorted((set(old[command]) | set(new[command])) - set(always) - {"help", "version"}):
                a, b = option in old[command], option in new[command]
                lines.append((command, "--" + option, "both" if a and b else "only C#" if a else "only new"))
        else:
            for option in sorted(set(old.get(command, new.get(command, []))) - set(always) - {"help", "version"}):
                lines.append((command, "--" + option, where))
    return lines, sorted(declared - accepted)


def unported():
    body = read(os.path.join(FROGLET, "CommandNames.flet"))
    body = body_at(body, body.index("export fun unportedOptions"))
    return [(m[1], o) for m in re.finditer(r'command == "([a-z]+)"\) \{\s*return \[(.*?)\];', body, re.S) for o in re.findall(r'"([a-z-]+)"', m[2])]


def notes():
    path = os.path.join(HERE, "commands.tsv")
    if not os.path.exists(path): return {}
    return dict(line.split("\t", 1) for line in read(path).splitlines() if "\t" in line and not line.startswith("#"))


def main():
    lines, refused = rows()
    read_now = {(c, o) for c, o, w in lines if w != "only C#"}
    if "--check" in sys.argv[1:]:
        routes = {c for c, opt, where in lines if not opt and where != "only C#"}
        expected = {"lsp", "bind", "debug", "showcase", "fmt", "doctor", "install", "info", "x", "tool", "version"}
        missing = expected - routes
        # The one-letter C# method X() must be reachable from the switch too.
        if ("x", "--list", "both") not in lines: missing.add("x --list (both)")
        missing.update(c + " " + opt for c, opt, where in lines if (not opt or opt.startswith("=")) and where == "only C#")
        for command, option in [("bind", "--prefix"), ("showcase", "--showcase-frames"), ("install", "--frozen"),
                                ("tool", "--allow-native-tool"), ("tool", "--as"), ("tool", "--shim"), ("tool", "--prune"),
                                ("diagnose", "--invoke"), ("doctor", "--ides"),
                                ("registry", "--port"), ("info", "--registry"), ("migrate", "--no-install"),
                                ("run", "--max-instructions"), ("build", "--strip"), ("build", "--print-native-files")]:
            if (command, option) not in read_now: missing.add(command + " " + option)
        if missing: raise SystemExit("Dispatch or option coverage lost: " + ", ".join(sorted(missing)))
        print("Command routes, aliases and representative options found.")
        return
    for command, option in unported():
        if (command, "--" + option) in read_now: print(f"CommandNames.flet, unportedOptions: frog {command} reads --{option} now")
    said = notes()
    count = lambda kind, where: sum(1 for c, o, w in lines if w == where and (kind == "commands") == (o == "") and not o.startswith("="))
    totals = {kind: {w: count(kind, w) for w in ("both", "only C#", "only new")} for kind in ("commands", "options")}
    if "--write" in sys.argv[1:]:
        out = ["# The commands and options of the two frogs", "",
               "Written by `Tools/FrogCliSelfHost/tests/parity/commands.py --write` from the sources of the C# frog (`Tools/FrogCli`) and of",
               "the frog written in Froglet (`Tools/FrogCliSelfHost/src/Cli`): do not edit it. An option is listed under a command when the",
               "code of the command reads it. The notes come from `commands.tsv` beside the script.", "",
               "| | both | only C# | only new |", "|---|---|---|---|"]
        out += [f"| {k} | {v['both']} | {v['only C#']} | {v['only new']} |" for k, v in totals.items()]
        out += ["", "These are static reads. A parser accepting an option does not establish that its behavior matches.",
                "Explicit refusals in `unportedOptions` follow.", "", *[f"- `frog {c} --{o}`" for c, o in unported()]]
        if refused: out += ["", "Options the C# frog reads on a command line and the new one refuses: " + ", ".join(f"`--{o}`" for o in refused) + "."]
        out += ["", "| Command | Option | Where | Note |", "|---|---|---|---|"]
        for command, option, where in lines:
            note = said.get((command + " " + option).strip(), "")
            shown = "" if option == "" else f"`{option}`"
            out.append(f"| {command if command == EVERY else '`' + command + '`'} | {shown} | {where} | {note} |")
        unused = [k for k in said if k not in {(c + " " + o).strip() for c, o, w in lines}]
        with open(REPORT, "w", encoding="utf-8") as f: f.write("\n".join(out) + "\n")
        print(f"{REPORT} written" + (f"; notes for nothing: {', '.join(unused)}" if unused else ""))
    for kind, v in totals.items(): print(f"{kind}: {v['both']} both, {v['only C#']} only C#, {v['only new']} only new")
    if "--write" not in sys.argv[1:]:
        for where in ("only C#", "only new"):
            print(f"\n{where}:")
            by = {}
            for c, o, w in lines:
                if w == where: by.setdefault(c, []).append(o or "(the command)")
            for c, o in by.items(): print(f"  {c}: {' '.join(o)}")
        if refused: print("\nrefused by the new frog: " + " ".join("--" + o for o in refused))


if __name__ == "__main__":
    main()
