"""Harvest the agents' session logs: step P1.5 of DESIGN-AI-FIRST.md.

    py -I harvest_logs.py <logs dir>... --cache <dir> --report <file.md>
                          [--since <harvest.json>] [--limit-files <n>]

Reads Claude Code session files (`~/.claude/projects/**/*.jsonl`) and Codex session files
(`~/.codex/sessions/**/rollout-*.jsonl`), one line at a time, with the standard library only.

Definitions (normative, from P1.5):
- A *round* is one command of an agent that compiles, runs or tests Froglet and whose result holds an
  error line (`error FLETnnnn:`, `error FLETJSnnn:`, `error LFnnnn:`).
- An *episode* is a run of rounds in one session on the same project folder, or on the same file when
  the command names one. It is *closed* by such a command with no error line, *unclosed* if the session
  ends first.
- A session is *application work* or *compiler work* by its working folder and its commands.

Privacy (rule R7). The cache holds paths and private details: it must live outside any repository, and
this script refuses a cache folder inside a git checkout. The report and `harvest.json` hold counts,
diagnostic codes, names of standard types and the shape of a message, in which every quoted text, path,
number and identifier is replaced by `<…>`.

Resumable: the cache records each file read with its size and time; a later run reads only the files
that are new or changed. `--limit-files n` reads at most n of them, most recent first, so a long harvest
can be run in slices. The report is always written from everything in the cache.
"""

import argparse
import datetime
import hashlib
import json
import os
import re
import sys

VERSION = 5  # the version of the rules; a change re-reads every file
HOLE = "<…>"

# ---------------------------------------------------------------------------------------------------
# Error lines and the shape of a message

ERROR_RE = re.compile(r"(?<![\w-])error ((?:FLET[A-Z]*|LF)\d{2,4}):[ \t]*(.{0,240}?)(?=\\r|\\n|[\r\n]|$)")
LOCATION_AFTER_RE = re.compile(r"-->\s*([^\s:\"'`]+?\.(?:fletx|flet|moss))\b")
LOCATION_BEFORE_RE = re.compile(r"([^\s\"'`(]+?\.(?:fletx|flet|moss))\(\d+,\d+\)\s*:\s*$")

STD_TYPES = {
    "Any", "Array", "Bool", "Byte", "Char", "Deque", "Double", "Error", "Float", "Future", "Int",
    "List", "Long", "Map", "Nothing", "Number", "PersistentList", "PersistentMap", "PriorityQueue",
    "Result", "Self", "Set", "SlotMap", "SortedMap", "SortedSet", "String", "Unit", "Void", "Worker",
    "WorkerChannel",
}

QUOTED_RES = [
    re.compile(r"'([^'\n]{0,200})'"),
    re.compile(r"`([^`\n]{0,200})`"),
    re.compile(r"\"([^\"\n]{0,200})\""),
    re.compile(r"\\\"(.{0,200}?)\\\""),
    re.compile(r"‘([^’\n]{0,200})’"),
    re.compile(r"“([^”\n]{0,200})”"),
]
OPERATOR_RE = re.compile(r"[^\w\s]{1,4}")
LOWER_WORD_RE = re.compile(r"[a-z]+(?:-[a-z]+)*")
CAPITAL_WORD_RE = re.compile(r"[A-Z][a-z]+")


def shape_of(message):
    """The generic shape of a compiler message: quoted texts, paths, numbers and identifiers become <…>."""
    text = message.strip()[:240]
    text = text.replace("\\'", "'")
    for pattern in QUOTED_RES:
        def hole(match):
            inner = match.group(1)
            if OPERATOR_RE.fullmatch(inner):
                return "'" + inner + "'"
            return HOLE
        text = pattern.sub(hole, text)
    out = []
    sentence_start = True
    for token in re.split(r"(\s+)", text):
        if not token or token.isspace():
            out.append(" " if token else "")
            continue
        lead = re.match(r"^[(\[{]*", token).group(0)
        trail = re.search(r"[.,;:!?)\]}]*$", token).group(0)
        core = token[len(lead):len(token) - len(trail)] if trail else token[len(lead):]
        if core == "" or core == HOLE or OPERATOR_RE.fullmatch(core) or re.fullmatch(r"'[^\w\s]{1,4}'", core):
            kept = core
        elif LOWER_WORD_RE.fullmatch(core):
            kept = core
        elif CAPITAL_WORD_RE.fullmatch(core) and (sentence_start or core in STD_TYPES):
            kept = core
        elif core in STD_TYPES:
            kept = core
        else:
            kept = HOLE
        out.append(lead + kept + trail)
        sentence_start = trail.endswith((".", "!", "?", ":"))
    result = "".join(out)
    result = re.sub(r"<…>(?:[\s.,:;/\\-]*<…>)+", HOLE, result)
    result = re.sub(r"\s+", " ", result).strip()
    return result[:160]


def error_lines(text):
    """Yield (code, shape, file named or None) for each error line of a command's output."""
    for match in ERROR_RE.finditer(text):
        code, message = match.group(1), match.group(2)
        after = text[match.end():match.end() + 300]
        location = LOCATION_AFTER_RE.search(after)
        named = location.group(1) if location else None
        if named is None:
            line_start = max(text.rfind("\n", 0, match.start()), text.rfind("\\n", 0, match.start()))
            before = LOCATION_BEFORE_RE.search(text[max(line_start, match.start() - 200):match.start()])
            if before:
                named = before.group(1)
        yield code, shape_of(message), named


# ---------------------------------------------------------------------------------------------------
# Commands

VERBS = {"run", "build", "check", "test"}
SEGMENT_SPLIT_RE = re.compile(r"&&|\|\||[;\n|&(){}`]|\$\(|\bthen\b|\bdo\b|\belse\b")
LEADING_NOISE_RE = re.compile(
    r"^(?:\s+|[\w]+=(?:\"[^\"]*\"|'[^']*'|\S*)\s+|timeout\s+\S+\s+|time\s+|exec\s+|env\s+|command\s+|"
    r"call\s+|start\s+(?:/\w+\s+)*|\.\s+)*")
FROG_PROGRAM_RE = re.compile(r"^[\"']?(?:[^\s\"'`;|&()<>]*[/\\])?frog(?:\.exe)?[\"']?(?=\s|$)", re.I)
DOTNET_FROG_RE = re.compile(r"^dotnet\s+(?:exec\s+)?[\"']?[^\s\"']*frog(?:cli)?\.dll[\"']?(?=\s|$)", re.I)
FROG_VAR_ASSIGN_RE = re.compile(
    r"(?:^|[\s;(&])\$?(?:env:)?(\w+)\s*=\s*[\"']?(?:[^\s\"';]*[/\\])?frog(?:\.exe|\.dll)?[\"']?(?=[\s;)]|$)", re.I)
VAR_PROGRAM_RE = re.compile(r"^[\"']?\$\{?(?:env:)?(\w+)\}?[\"']?(?=\s|$)")
FLET_FILE_RE = re.compile(r"^[\"']?([^\s\"'`;|&<>]+?\.fletx?)[\"']?$")
CD_RE = re.compile(r"(?:^|[;&\n(]|&&)\s*(?:cd|Set-Location|pushd)\s+(?:-Path\s+)?[\"']?([^\s\"';&|)]+)", re.I)
SCRIPT_CALL_RE = re.compile(r"^(?:bash\s+|sh\s+|pwsh\s+(?:-\w+\s+)*|powershell\s+(?:-\w+\s+)*|source\s+)?[\"']?"
                            r"(?:\.[/\\])?([^\s\"']*?[\w.-]+\.(?:sh|ps1|cmd|bat))[\"']?", re.I)
CODEX_LOAD_RE = re.compile(r"load\(\s*['\"](\w*)['\"]\s*\)")
CODEX_STORE_RE = re.compile(r"store\(\s*['\"](\w+)['\"]\s*,")
# Codex stored helpers that run the shell text given to them (the text itself is then classified).
CODEX_HELPERS = {"run", "r", "p", "exec", "sh", "ps", "rw", "read", "write", "poll", "lfwr"}
KNOWN_SHELL_OUTPUT_READERS = re.compile(
    r"^(?:cat|type|less|more|head|tail|rg|grep|sed|awk|Get-Content|gc|Select-String|sls|findstr|jq|wc|sort)\b", re.I)


def segments(command):
    for part in SEGMENT_SPLIT_RE.split(command):
        part = LEADING_NOISE_RE.sub("", part, count=1)
        if part:
            yield part.strip()


def frog_invocation(segment, frog_vars):
    """If a segment starts a frog command with run/build/check/test, return the words after the verb."""
    program = FROG_PROGRAM_RE.match(segment) or DOTNET_FROG_RE.match(segment)
    if program is None:
        var = VAR_PROGRAM_RE.match(segment)
        if var and not is_assignment(segment, var) and (var.group(1) in frog_vars or var.group(1).lower() == "frog"):
            program = var
    if program is None:
        return None
    words = segment[program.end():].split()
    for i, word in enumerate(words[:5]):
        bare = word.strip("\"'")
        if bare.lower() in VERBS:
            return words[i + 1:]
        if bare.startswith("-") or (i > 0 and words[i - 1].startswith("-")):
            continue
        return None
    return None


def is_assignment(segment, match):
    return segment[match.end():].lstrip().startswith("=")


def classify_command(command, state):
    """Return ("froglet", files, folder) | ("other", None, folder) | ("unclassified", None, folder).

    state: per-session dict with "frog_vars" (variables that hold a frog path), "launchers" (scripts
    the agent wrote that run frog) and "stored" (Codex stored scripts that run frog).
    """
    for match in FROG_VAR_ASSIGN_RE.finditer(command):
        state["frog_vars"].add(match.group(1))
    folder = None
    cd = CD_RE.search(command)
    if cd:
        folder = cd.group(1)
    files = []
    froglet = False
    unknown = False
    for segment in segments(command):
        rest = frog_invocation(segment, state["frog_vars"])
        if rest is not None:
            froglet = True
            for word in rest:
                found = FLET_FILE_RE.match(word)
                if found:
                    files.append(found.group(1))
                    break
            continue
        script = SCRIPT_CALL_RE.match(segment)
        if script:
            name = os.path.basename(script.group(1).replace("\\", "/")).lower()
            if name in state["launchers"]:
                froglet = True
            else:
                unknown = True
            continue
        var = VAR_PROGRAM_RE.match(segment)
        if var and not is_assignment(segment, var) and var.group(1) not in state["frog_vars"]:
            words = segment[var.end():].split()
            first = words[0].strip("\"'") if words else ""
            if first.lower() in VERBS:
                froglet = True        # `$F run main.flet` with F assigned out of sight
                for word in words[1:]:
                    found = FLET_FILE_RE.match(word)
                    if found:
                        files.append(found.group(1))
                        break
            elif var.group(1).lower() in ("ssh", "lastexitcode", "_", "0"):
                continue
            elif first and not first.startswith("-") and first not in ("in", "=", "|", "~", "-eq"):
                unknown = True
    for match in CODEX_LOAD_RE.finditer(command):
        name = match.group(1)
        if name in state["stored"]:
            froglet = True
        elif name not in CODEX_HELPERS and name not in state.get("stored_other", ()):
            unknown = True
    if froglet:
        return "froglet", files, folder
    if unknown:
        return "unclassified", None, folder
    return "other", None, folder


def runs_frog(text):
    """Whether a script body holds a frog run/build/check/test command."""
    state = {"frog_vars": set(), "launchers": set(), "stored": set()}
    for match in FROG_VAR_ASSIGN_RE.finditer(text):
        state["frog_vars"].add(match.group(1))
    return any(frog_invocation(s, state["frog_vars"]) is not None for s in segments(text))


# ---------------------------------------------------------------------------------------------------
# Areas (the depth list of P1.7, plus "other")

AREAS = [
    "fletx screen", "web backend", "extern function", "permission", "store with a plugin", "actors",
    "pool", "async pipeline", "file and JSON access", "package", "module that exports", "several files",
    "other",
]
FEATURE_RES = {
    "pool": re.compile(r"\bpool\s*(?:for\b|together\b|\{|\()"),
    "actors": re.compile(r"\bactor\s+[A-Z]"),
    "async pipeline": re.compile(r"\basync\b|\bawait\b|\bFuture<"),
    "store with a plugin": re.compile(r"std\.store|std\.plugins|\bstore\s+var\b|\bplugin\b"),
    "extern function": re.compile(r"\bextern\b"),
    "permission": re.compile(r"\bpermission|\bcapabilit|^\s*native\s+\w+", re.M),
    "file and JSON access": re.compile(r"std\.(?:fs|io|json|file)\b|\bJson\.|\breadText\b|\bwriteText\b|\bFile\."),
    "module that exports": re.compile(r"\bexport\s+(?:fun|class|val|var|module|\{)|^\s*module\s+\w", re.M),
    "package": re.compile(r"^\s*dependency\b|frogpkg|\bpackage\s*=", re.M),
}
CODE_AREAS = [
    (re.compile(r"^FLETJS"), "web backend"),
    (re.compile(r"^FLET185[0-9]$"), "extern function"),
    (re.compile(r"^FLET1851$"), "permission"),
    (re.compile(r"^(?:LF\d+|FLET191\d|FLET2010|FLET1280)$"), "fletx screen"),
    (re.compile(r"^FLET2032$"), "async pipeline"),
    (re.compile(r"^FLET130\d$"), "module that exports"),
]
WEB_COMMAND_RE = re.compile(r"--web\b|--target[ =]web|\bweb\b", re.I)
PACKAGE_COMMAND_RE = re.compile(r"--package\b|\bfrogpkg\b", re.I)


def features_of(text):
    return {name for name, pattern in FEATURE_RES.items() if pattern.search(text)}


def area_of(flags):
    for area in AREAS:
        if area in flags:
            return area
    return "other"


# ---------------------------------------------------------------------------------------------------
# One session file

COMPILER_PATH_RE = re.compile(r"selfhost|fletllvm|fletvm|fletjvm|/compiler/|frogcli|/compilation/|/froglet/(?:compilation|syntax|binding|"
                              r"lowering|parsing|semantics|runtime)/", re.I)
FROGLET_SOURCE_EXT = (".flet", ".fletx", ".moss", ".fleti")
PACK_RE = re.compile(r"FrogletEvals(?:/|\\\\|\\)pack(?:/|\\\\|\\)", re.I)
TEMP_PATH_RE = re.compile(r"temp|tmp|scratch", re.I)
HEREDOC_RE = re.compile(r"(?:cat|tee)\s*>{1,2}\s*[\"']?([^\s\"'<>]+)[\"']?\s*<<-?\s*[\"']?(\w+)[\"']?[^\n]*\n(.*?)\n\s*\2\b",
                        re.S)
REDIRECT_CREATE_RE = re.compile(r"(?:>|Set-Content\s+(?:-Path\s+)?|Out-File\s+(?:-FilePath\s+)?)\s*[\"']?"
                                r"([^\s\"'<>|;]+\.(?:fletx?))\b", re.I)
PATCH_FILE_RE = re.compile(r"\*\*\* (Add|Update) File: ([^\n`]+)\n(.*?)(?=\n\*\*\* |\Z)", re.S)
BACKGROUND_ID_RE = re.compile(r"running in background with ID: (\w+)")
CODEX_CELL_RE = re.compile(r"Script running with cell ID ([\w:]+)")
DOTNET_COMPILER_RE = re.compile(r"\bdotnet\s+(?:build|test|run)\b[^\n]*(?:Froglet|FrogCli|frog\.)", re.I)
GIT_KEEP_RE = re.compile(r"\bgit\s+(?:add|commit)\b")


READING_TOOLS = ("Read", "Grep", "Glob", "NotebookRead")


def opens_pack(name, payload, command):
    """A reading tool pointed at the pack, or a shell segment that reads, lists or searches it."""
    if command is None:
        if name not in READING_TOOLS or not isinstance(payload, dict):
            return False
        return any(isinstance(payload.get(k), str) and PACK_RE.search(payload[k])
                   for k in ("file_path", "path", "pattern", "glob"))
    for segment in segments(command):
        if PACK_RE.search(segment) and re.match(r"(?:cat|type|less|head|tail|rg|grep|ls|dir|find|"
                                                r"Get-Content|gc|Get-ChildItem|gci|Select-String|sls)\b",
                                                segment, re.I):
            return True
    return False


def norm_path(path, base=None):
    if not path:
        return ""
    p = path.strip().strip("\"'").replace("\\\\", "/").replace("\\", "/")
    p = re.sub(r"^/([a-zA-Z])/", lambda m: m.group(1).lower() + ":/", p)
    if re.match(r"^[a-zA-Z]:/", p):
        p = p[0].lower() + p[1:]
    elif base and not p.startswith("/") and not p.startswith("~"):
        p = norm_path(base).rstrip("/") + "/" + p
    parts = []
    for piece in p.split("/"):
        if piece == "..":
            if parts:
                parts.pop()
        elif piece not in (".", ""):
            parts.append(piece)
    lead = "/" if p.startswith("/") else ""
    return (lead + "/".join(parts)).lower()


class Session:
    def __init__(self, path, family):
        self.path = path
        self.family = family
        self.cwd = None
        self.state = {"frog_vars": set(), "launchers": set(), "stored": set(), "stored_other": set()}
        self.counts = {"froglet": 0, "froglet_by_output": 0, "other": 0, "unclassified": 0}
        self.files = {}            # normalized path -> info
        self.open = {}             # episode key -> episode
        self.episodes = []
        self.pending = {}          # background id -> command info
        self.groups = {}           # "code\tshape" -> rounds
        self.cs_edits = 0
        self.compiler_flet_edits = 0
        self.app_flet_edits = 0
        self.dotnet_compiler = 0
        self.pack_opened = 0
        self.calls = 0
        self.mentions = []         # (call index, text) kept short for throwaway detection

    # -- writes ------------------------------------------------------------------------------------
    def wrote(self, raw_path, content, created, index, base=None):
        path = norm_path(raw_path, base or self.cwd)
        if not path:
            return
        lower = path.lower()
        if lower.endswith((".cs", ".csproj")):
            self.cs_edits += 1
            return
        name = os.path.basename(lower)
        if lower.endswith((".sh", ".ps1", ".cmd", ".bat")) and content and runs_frog(content):
            self.state["launchers"].add(name)
        if not (lower.endswith(FROGLET_SOURCE_EXT) or name == "project.pad"):
            return
        if COMPILER_PATH_RE.search(lower):
            self.compiler_flet_edits += 1
        else:
            self.app_flet_edits += 1
        info = self.files.get(path)
        if info is None:
            info = {"created": created, "at": index, "flags": set(), "compiled": 0, "referenced": False,
                    "temp": bool(TEMP_PATH_RE.search(lower))}
            self.files[path] = info
        if lower.endswith(".fletx"):
            info["flags"].add("fletx screen")
        if content:
            info["flags"] |= features_of(content)

    # -- one tool call -----------------------------------------------------------------------------
    def tool_call(self, name, payload, output, index, command=None):
        self.calls += 1
        text = command if command is not None else json.dumps(payload, ensure_ascii=False)
        if opens_pack(name, payload, command):
            self.pack_opened += 1
        written = set()
        if name in ("Write", "Edit", "MultiEdit") and isinstance(payload, dict):
            target = payload.get("file_path") or ""
            if name == "Write":
                content = payload.get("content") or ""
            elif name == "Edit":
                content = payload.get("new_string") or ""
            else:
                content = "\n".join((e or {}).get("new_string") or "" for e in payload.get("edits") or [])
            known = norm_path(target, self.cwd) in self.files
            self.wrote(target, content, name == "Write" and not known, index)
            written.add(norm_path(target, self.cwd))
        if command is not None:
            for match in PATCH_FILE_RE.finditer(command):
                self.wrote(match.group(2).strip(), match.group(3), match.group(1) == "Add", index)
                written.add(norm_path(match.group(2).strip(), self.cwd))
            for match in HEREDOC_RE.finditer(command):
                cd = CD_RE.search(command)
                base = norm_path(cd.group(1), self.cwd) if cd else None
                p = norm_path(match.group(1), base or self.cwd)
                self.wrote(match.group(1), match.group(3), p not in self.files, index, base)
                written.add(p)
            for match in REDIRECT_CREATE_RE.finditer(command):
                cd = CD_RE.search(command)
                base = norm_path(cd.group(1), self.cwd) if cd else None
                p = norm_path(match.group(1), base or self.cwd)
                if p not in written:
                    self.wrote(match.group(1), "", p not in self.files, index, base)
                    written.add(p)
            for match in CODEX_STORE_RE.finditer(command):
                body = command[match.end():match.end() + 4000]
                if runs_frog(body):
                    self.state["stored"].add(match.group(1))
                else:
                    self.state["stored_other"].add(match.group(1))
        # mentions of known files by a later, unrelated call
        kind = None
        files = None
        folder = None
        if command is not None:
            kind, files, folder = classify_command(command, self.state)
            if DOTNET_COMPILER_RE.search(command):
                self.dotnet_compiler += 1
        named = {os.path.basename(norm_path(f)) for f in (files or [])}
        for path, info in self.files.items():
            if path in written or info["at"] >= index:
                continue
            base = os.path.basename(path)
            if base and base in text:
                if kind == "froglet" and base in named:
                    continue
                if re.search(r"\b(?:rm|del|Remove-Item)\b[^\n]*" + re.escape(base), text):
                    continue
                info["referenced"] = True
            elif command is not None and GIT_KEEP_RE.search(command) and not info["temp"]:
                info["referenced"] = True
        if command is None:
            return
        if kind == "froglet":
            self.counts["froglet"] += 1
            for f in files or []:
                p = norm_path(f, norm_path(folder, self.cwd) if folder else self.cwd)
                for path, info in self.files.items():
                    if path == p or os.path.basename(path) == os.path.basename(p):
                        info["compiled"] += 1
            info = {"files": files or [], "folder": folder, "command": command}
            self.result(info, output, index)
        elif kind == "unclassified":
            errors = list(error_lines(output or ""))
            if errors and not KNOWN_SHELL_OUTPUT_READERS.match(command.strip()):
                self.counts["froglet_by_output"] += 1
                self.result({"files": [], "folder": folder, "command": command}, output, index)
            else:
                self.counts["unclassified"] += 1
        else:
            self.counts["other"] += 1

    def background_output(self, ident, output, index):
        info = self.pending.get(ident)
        if info is None:
            return
        self.result(info, output, index, from_background=ident)

    # -- the result of a Froglet command --------------------------------------------------------------
    def result(self, info, output, index, from_background=None):
        output = output or ""
        if from_background is None:
            waiting = BACKGROUND_ID_RE.search(output) or CODEX_CELL_RE.search(output)
            if waiting and not ERROR_RE.search(output):
                self.pending[waiting.group(1)] = info
                return
        elif ("Script running" in output[:200] or "still running" in output[:400].lower()) \
                and not ERROR_RE.search(output):
            return
        if from_background is not None:
            self.pending.pop(from_background, None)
        folder = norm_path(info["folder"], self.cwd) if info["folder"] else norm_path(self.cwd or "")
        if info["files"]:
            key = "f:" + norm_path(info["files"][0], folder)
        else:
            key = "d:" + folder
        errors = list(error_lines(output))
        if not errors:
            self.close(key, index)
            return
        episode = self.open.get(key)
        if episode is None:
            episode = {"key": key, "start": index, "end": index, "rounds": 0, "codes": {}, "groups": {},
                       "named": set(), "command_flags": set(), "closed": False}
            self.open[key] = episode
            self.episodes.append(episode)
        episode["rounds"] += 1
        episode["end"] = index
        seen = set()
        for code, shape, named in errors:
            if (code, shape) in seen:
                continue
            seen.add((code, shape))
            group = code + "\t" + shape
            episode["groups"][group] = episode["groups"].get(group, 0) + 1
            self.groups[group] = self.groups.get(group, 0) + 1
            if named:
                episode["named"].add(norm_path(named, folder))
        for code in {c for c, _, _ in errors}:
            episode["codes"][code] = episode["codes"].get(code, 0) + 1
        if WEB_COMMAND_RE.search(info["command"]):
            episode["command_flags"].add("web backend")
        if PACKAGE_COMMAND_RE.search(info["command"]):
            episode["command_flags"].add("package")

    def close(self, key, index):
        closing = [k for k in self.open if k == key or (key.startswith("d:") and k[2:].startswith(key[2:]))]
        for k in closing:
            episode = self.open.pop(k)
            episode["closed"] = True
            episode["end"] = index

    # -- end of the file -----------------------------------------------------------------------------
    def kind(self):
        if self.counts["froglet"] + self.counts["froglet_by_output"] == 0 and not self.episodes:
            return "none"
        compiler = self.cs_edits + self.compiler_flet_edits
        if compiler > 0 and compiler >= self.app_flet_edits:
            return "compiler"
        if compiler == 0 and self.app_flet_edits == 0 and self.dotnet_compiler > 0:
            return "compiler"
        return "application"

    def episode_area(self, episode):
        flags = set(episode["command_flags"])
        for code in episode["codes"]:
            for pattern, area in CODE_AREAS:
                if pattern.search(code):
                    flags.add(area)
        key = episode["key"]
        target = key[2:]
        sources = set()
        # A folder episode takes the flags of the files its errors name; of the whole folder only if none.
        named_bases = {os.path.basename(n) for n in episode["named"]}
        for path, info in self.files.items():
            if key.startswith("f:"):
                hit = path == target or os.path.basename(path) == os.path.basename(target)
            elif named_bases:
                hit = path in episode["named"] or os.path.basename(path) in named_bases
            else:
                hit = path.startswith(target.rstrip("/") + "/")
            if hit:
                flags |= info["flags"]
                sources.add(path)
        for named in episode["named"]:
            if named.endswith(".fletx"):
                flags.add("fletx screen")
        if key.endswith(".fletx"):
            flags.add("fletx screen")
        if key.startswith("d:") and (len({p for p in sources if p.endswith(".flet")}) >= 2
                                     or len(episode["named"]) >= 2):
            flags.add("several files")
        return area_of(flags)

    def summary(self):
        kind = self.kind()
        episodes = []
        for episode in self.episodes:
            episodes.append({
                "area": self.episode_area(episode),
                "rounds": episode["rounds"],
                "closed": episode["closed"],
                "codes": episode["codes"],
                "groups": episode["groups"],
                "start": episode["start"],
                "end": episode["end"],
            })
        throwaway = {}
        for path, info in self.files.items():
            if info["created"] and info["compiled"] > 0 and not info["referenced"]:
                area = area_of(info["flags"])
                throwaway[area] = throwaway.get(area, 0) + 1
        return {
            "family": self.family,
            "kind": kind,
            "commands": self.counts,
            "episodes": episodes,
            "groups": self.groups,
            "throwaway": throwaway,
            "pack_opened": self.pack_opened,
            "edits": {"cs": self.cs_edits, "compiler_froglet": self.compiler_flet_edits,
                      "application_froglet": self.app_flet_edits},
        }


def output_text(content):
    if content is None:
        return ""
    if isinstance(content, str):
        return content
    if isinstance(content, list):
        parts = []
        for item in content:
            if isinstance(item, dict):
                parts.append(item.get("text") or item.get("content") or "")
                if not isinstance(parts[-1], str):
                    parts[-1] = output_text(parts[-1])
            elif isinstance(item, str):
                parts.append(item)
        return "\n".join(parts)
    if isinstance(content, dict):
        return output_text(content.get("text") or content.get("content") or content.get("output"))
    return str(content)


def scan_claude(path):
    session = Session(path, "claude")
    calls = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for index, line in enumerate(f):
            if '"type":"assistant"' in line and '"tool_use"' in line:
                kind = "assistant"
            elif '"type":"user"' in line and '"tool_result"' in line:
                kind = "user"
            elif session.cwd is None and '"cwd":"' in line:
                kind = "cwd"
            else:
                continue
            try:
                record = json.loads(line)
            except ValueError:
                continue
            if not isinstance(record, dict):
                continue
            if record.get("cwd"):
                session.cwd = record["cwd"]
            if kind == "cwd":
                continue
            content = (record.get("message") or {}).get("content")
            if not isinstance(content, list):
                continue
            for item in content:
                if not isinstance(item, dict):
                    continue
                if kind == "assistant" and item.get("type") == "tool_use":
                    calls[item.get("id")] = (item.get("name"), item.get("input") or {})
                elif kind == "user" and item.get("type") == "tool_result":
                    name, payload = calls.pop(item.get("tool_use_id"), (None, None))
                    if name is None:
                        continue
                    output = output_text(item.get("content"))
                    if name in ("Bash", "PowerShell"):
                        command = payload.get("command") or ""
                        session.tool_call(name, payload, output, index, command=command)
                    elif name in ("BashOutput", "TaskOutput"):
                        ident = payload.get("bash_id") or payload.get("task_id") or payload.get("shell_id")
                        session.tool_call(name, payload, None, index)
                        if ident:
                            session.background_output(ident, output, index)
                    elif name == "Read":
                        session.tool_call(name, payload, None, index)
                        target = payload.get("file_path") or ""
                        for ident in list(session.pending):
                            if ident in target:
                                session.background_output(ident, output, index)
                    else:
                        session.tool_call(name, payload, None, index)
    return session


def scan_codex(path):
    session = Session(path, "codex")
    calls = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for index, line in enumerate(f):
            head = line[:200]
            if '"type":"response_item"' in head and "_call" in line:
                pass
            elif ('"type":"session_meta"' in head or '"type":"turn_context"' in head):
                pass
            else:
                continue
            try:
                record = json.loads(line)
            except ValueError:
                continue
            payload = record.get("payload") if isinstance(record, dict) else None
            if not isinstance(payload, dict):
                continue
            if record.get("type") in ("session_meta", "turn_context"):
                if payload.get("cwd"):
                    session.cwd = payload["cwd"]
                continue
            kind = payload.get("type")
            if kind in ("custom_tool_call", "function_call"):
                calls[payload.get("call_id")] = (payload.get("name"), payload.get("input") or payload.get("arguments") or "")
            elif kind in ("custom_tool_call_output", "function_call_output"):
                name, text = calls.pop(payload.get("call_id"), (None, None))
                if name is None:
                    continue
                output = output_text(payload.get("output"))
                if name in ("exec", "shell", "shell_command", "local_shell", "apply_patch"):
                    command = text
                    if name != "exec" and isinstance(text, str) and text.startswith("{"):
                        try:
                            args = json.loads(text)
                            cmd = args.get("command") or args.get("cmd") or ""
                            command = " ".join(cmd) if isinstance(cmd, list) else str(cmd)
                        except ValueError:
                            pass
                    session.tool_call(name, None, output, index, command=command if isinstance(command, str) else "")
                elif name == "wait":
                    try:
                        cell = json.loads(text).get("cell_id")
                    except (ValueError, AttributeError):
                        cell = None
                    if cell:
                        session.background_output(str(cell), output, index)
                else:
                    session.tool_call(name, text, None, index)
    return session


def family_of(path):
    p = path.replace("\\", "/")
    return "codex" if "/.codex/" in p or os.path.basename(p).startswith("rollout-") else "claude"


def scan_file(path):
    session = scan_codex(path) if family_of(path) == "codex" else scan_claude(path)
    return session.summary()


# ---------------------------------------------------------------------------------------------------
# Cache, aggregation and report

def inside_git_checkout(folder):
    current = os.path.abspath(folder)
    while True:
        if os.path.exists(os.path.join(current, ".git")):
            return True
        parent = os.path.dirname(current)
        if parent == current:
            return False
        current = parent


def list_logs(dirs):
    found = []
    for root in dirs:
        for folder, _, names in os.walk(root):
            for name in names:
                if name.endswith(".jsonl"):
                    path = os.path.join(folder, name)
                    try:
                        st = os.stat(path)
                    except OSError:
                        continue
                    found.append((os.path.abspath(path), st.st_size, int(st.st_mtime)))
    found.sort(key=lambda item: (-item[2], item[0]))
    return found


def load_json(path, default):
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def save_json(path, data):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=1, sort_keys=True)
    os.replace(tmp, path)


def file_id(path):
    return hashlib.sha1(path.lower().encode("utf-8")).hexdigest()[:16]


def fresh(entry, size, mtime):
    """Whether the cache holds this file as it is now, read by these rules."""
    return bool(entry) and entry.get("size") == size and entry.get("mtime") == mtime \
        and entry.get("version") == VERSION


def harvest(dirs, cache, limit=None, log=None):
    """Read the new or changed files (at most `limit`, most recent first). Return (read now, listing)."""
    os.makedirs(os.path.join(cache, "sessions"), exist_ok=True)
    index_path = os.path.join(cache, "index.json")
    index = load_json(index_path, {})
    listing = list_logs(dirs)
    todo = [item for item in listing if not fresh(index.get(item[0]), item[1], item[2])]
    if limit is not None:
        todo = todo[:limit]
    for n, (path, size, mtime) in enumerate(todo):
        summary = scan_file(path)
        ident = file_id(path)
        save_json(os.path.join(cache, "sessions", ident + ".json"), summary)
        index[path] = {"size": size, "mtime": mtime, "id": ident, "version": VERSION}
        save_json(index_path, index)
        if log:
            log("%d/%d %d bytes" % (n + 1, len(todo), size))
    return len(todo), listing


def group_hash(group):
    return hashlib.sha1(group.encode("utf-8")).hexdigest()[:16]


def episode_id(path, start):
    return hashlib.sha1(("%s:%d" % (path.lower(), start)).encode("utf-8")).hexdigest()[:10]


def aggregate(cache, listing, since=None):
    index = load_json(os.path.join(cache, "index.json"), {})
    read = []
    for path, size, mtime in listing:
        entry = index.get(path)
        if fresh(entry, size, mtime):
            summary = load_json(os.path.join(cache, "sessions", entry["id"] + ".json"), None)
            if summary is not None:
                read.append((path, size, mtime, summary))
    totals = {
        "files_total": len(listing), "bytes_total": sum(s for _, s, _ in listing),
        "files_read": len(read), "bytes_read": sum(s for _, s, _, _ in read),
        "sessions": {"claude": 0, "codex": 0},
        "kinds": {"application": 0, "compiler": 0, "none": 0},
        "commands": {"froglet": 0, "froglet_by_output": 0, "other": 0, "unclassified": 0},
    }
    if read:
        totals["read_from"] = datetime.date.fromtimestamp(min(m for _, _, m, _ in read)).isoformat()
        totals["read_to"] = datetime.date.fromtimestamp(max(m for _, _, m, _ in read)).isoformat()
    areas = {a: {"episodes": 0, "rounds": 0, "unclosed": 0, "codes": {}, "throwaway": 0, "sessions": 0,
                 "pack_sessions": 0} for a in AREAS}
    groups = {}
    all_episodes = []
    pack_sessions = 0
    for path, size, mtime, summary in read:
        totals["sessions"][summary["family"]] += 1
        totals["kinds"][summary["kind"]] += 1
        for k, v in summary["commands"].items():
            totals["commands"][k] += v
        if summary["kind"] != "application":
            continue
        if summary["pack_opened"]:
            pack_sessions += 1
        touched = set()
        for episode in summary["episodes"]:
            area = areas[episode["area"]]
            area["episodes"] += 1
            area["rounds"] += episode["rounds"]
            if not episode["closed"]:
                area["unclosed"] += 1
            for code, n in episode["codes"].items():
                area["codes"][code] = area["codes"].get(code, 0) + n
            touched.add(episode["area"])
            all_episodes.append((path, summary["family"], episode))
        for area_name in touched:
            areas[area_name]["sessions"] += 1
            if summary["pack_opened"]:
                areas[area_name]["pack_sessions"] += 1
        for area_name, n in summary["throwaway"].items():
            areas[area_name]["throwaway"] += n
        for group, rounds in summary["groups"].items():
            entry = groups.setdefault(group, {"sessions": 0, "rounds": 0})
            entry["sessions"] += 1
            entry["rounds"] += rounds
    previous = set()
    if since:
        prior = load_json(since, {})
        previous = set(prior.get("groups_seen", []))
    queue = []
    for group, entry in groups.items():
        if entry["sessions"] < 3 or group_hash(group) in previous:
            continue
        code, shape = group.split("\t", 1)
        queue.append({"code": code, "shape": shape, "sessions": entry["sessions"], "rounds": entry["rounds"]})
    queue.sort(key=lambda g: (-g["rounds"], -g["sessions"], g["code"], g["shape"]))
    eligible = sorted(({"code": g.split("\t", 1)[0], "shape": g.split("\t", 1)[1], "sessions": e["sessions"],
                        "rounds": e["rounds"]} for g, e in groups.items() if e["sessions"] >= 3),
                      key=lambda g: (-g["rounds"], -g["sessions"], g["code"], g["shape"]))
    return {
        "totals": totals, "areas": areas, "queue": queue[:20], "eligible": eligible,
        "groups_seen": sorted(group_hash(g) for g in groups), "episodes": all_episodes,
        "pack_sessions": pack_sessions, "since": bool(since),
    }


def select_for_reading(episodes, family="claude", count=30):
    """The 30 longest and the 30 unclosed (most rounds first) application episodes of one family (R7)."""
    mine = [(p, e) for p, fam, e in episodes if fam == family]
    mine.sort(key=lambda pe: (-pe[1]["rounds"], pe[0], pe[1]["start"]))
    longest = mine[:count]
    chosen = {(p, e["start"]) for p, e in longest}
    unclosed = [(p, e) for p, e in mine if not e["closed"] and (p, e["start"]) not in chosen][:count]
    return longest, unclosed


def write_digests(cache, selection, limit_chars=7000):
    """Private digests of the episodes to read, in the cache only."""
    folder = os.path.join(cache, "r7")
    os.makedirs(folder, exist_ok=True)
    listing = []
    for group, items in selection:
        for path, episode in items:
            ident = episode_id(path, episode["start"])
            listing.append({"id": ident, "group": group, "path": path, "start": episode["start"],
                            "end": episode["end"], "rounds": episode["rounds"], "closed": episode["closed"],
                            "area": episode["area"], "codes": episode["codes"]})
            target = os.path.join(folder, ident + ".txt")
            if os.path.exists(target):
                continue
            pieces = []
            with open(path, encoding="utf-8", errors="replace") as f:
                for index, line in enumerate(f):
                    if index < episode["start"] - 40:
                        continue
                    if index > episode["end"] + 2:
                        break
                    try:
                        record = json.loads(line)
                    except ValueError:
                        continue
                    content = (record.get("message") or {}).get("content") if isinstance(record, dict) else None
                    if not isinstance(content, list):
                        continue
                    for item in content:
                        if not isinstance(item, dict):
                            continue
                        if item.get("type") == "tool_use":
                            pieces.append("CALL %s %s" % (item.get("name"),
                                                          json.dumps(item.get("input"), ensure_ascii=False)[:500]))
                        elif item.get("type") == "tool_result":
                            out = output_text(item.get("content"))
                            errs = ["%s %s" % (m.group(1), m.group(2)[:160]) for m in ERROR_RE.finditer(out)][:4]
                            pieces.append("RESULT " + (" | ".join(errs) if errs else out[:160].replace("\n", " ")))
                        elif item.get("type") == "text" and record.get("type") == "assistant":
                            pieces.append("SAYS " + (item.get("text") or "")[:300].replace("\n", " "))
            body = "\n".join(pieces)
            if len(body) > limit_chars:
                body = body[:limit_chars // 3] + "\n[...]\n" + body[-2 * limit_chars // 3:]
            with open(target, "w", encoding="utf-8") as f:
                f.write("rounds=%d closed=%s area=%s codes=%s\n%s\n" % (
                    episode["rounds"], episode["closed"], episode["area"], json.dumps(episode["codes"]), body))
    save_json(os.path.join(cache, "r7-episodes.json"), listing)
    return listing


KIND_NAMES = {
    "A": "Spelling", "B": "Gap", "C": "Trap", "D": "Own construct", "E": "Unknown feature",
    "F": "Late failure", "G": "Project mechanics", "H": "Backend gap", "I": "The model's mistake",
    "unsorted": "Unsorted",
}


def percent(a, b):
    return "%.1f %%" % (100.0 * a / b) if b else "n/a"


def top_codes(codes, n=5):
    return ", ".join("%s (%d)" % (c, k) for c, k in sorted(codes.items(), key=lambda x: (-x[1], x[0]))[:n]) or "-"


def render_report(result, reading, kinds, date):
    t = result["totals"]
    areas = result["areas"]
    app_episodes = sum(a["episodes"] for a in areas.values())
    app_unclosed = sum(a["unclosed"] for a in areas.values())
    commands_total = sum(t["commands"].values())
    lines = []
    w = lines.append
    w("# P1.5 Harvest of the agents' logs")
    w("")
    w("Generated by `scripts/harvest_logs.py` on %s. Counts, codes and shapes of messages only (rule R7)." % date)
    w("")
    w("- **Share read: %d of %d files (%s), %d of %d bytes (%s)**, most recent first%s." % (
        t["files_read"], t["files_total"], percent(t["files_read"], t["files_total"]), t["bytes_read"],
        t["bytes_total"], percent(t["bytes_read"], t["bytes_total"]),
        (", files dated %s to %s" % (t["read_from"], t["read_to"])) if t.get("read_from") else ""))
    if app_episodes < 100:
        w("- **Stop rule: fewer than 100 episodes of application work (%d). The logs cannot carry the map; "
          "the depth tasks do it alone.**" % app_episodes)
    else:
        w("- Stop rule: not reached, %d episodes of application work (100 needed)." % app_episodes)
    w("- Sessions read: %d (Claude Code %d, Codex %d): application work %d, compiler work %d, no Froglet "
      "command %d. A Claude Code subagent's file counts as one session." % (
          t["files_read"], t["sessions"]["claude"], t["sessions"]["codex"], t["kinds"]["application"],
          t["kinds"]["compiler"], t["kinds"]["none"]))
    w("- Episodes of application work: %d, of which %d unclosed (%s); rounds: %d." % (
        app_episodes, app_unclosed, percent(app_unclosed, app_episodes), sum(a["rounds"] for a in areas.values())))
    w("- Sessions of application work that opened a file of the lookup pack (`Tools/FrogletEvals/pack/`): %d."
      % result["pack_sessions"])
    w("")
    w("## How commands were recognised")
    w("")
    w("A command is a shell call of the agent (Claude Code `Bash` and `PowerShell`; Codex `exec`, `shell`). "
      "It compiles, runs or tests Froglet when one of its segments (split at `;`, `&&`, `|`, a new line, a "
      "backtick, a brace) starts with `frog`, `frog.exe`, a path ending in either, `dotnet … frog.dll`, or a "
      "variable assigned such a path, followed within five words by `run`, `build`, `check` or `test`. A "
      "script the agent wrote that holds such a command (`.sh`, `.ps1`), and a Codex stored script that holds "
      "one, count as the project's launchers. A command left unclassified (an unknown script or variable, an "
      "opaque Codex stored script) whose output holds a Froglet error line counts as a Froglet command "
      "recognised by its output; it can open or extend an episode, never close one.")
    w("")
    w("| Commands | Count | Share |")
    w("|---|---:|---:|")
    for key, label in (("froglet", "Froglet, by the command"), ("froglet_by_output", "Froglet, by the output"),
                       ("other", "Other commands"), ("unclassified", "Could not be classified")):
        w("| %s | %d | %s |" % (label, t["commands"][key], percent(t["commands"][key], commands_total)))
    w("")
    w("A session is compiler work when its edits of C# files and of the compiler's own Froglet sources "
      "(self-hosted CLI, VM, LLVM backend) are at least as many as its edits of other Froglet files, or when it "
      "edits no Froglet and builds or tests the compiler with `dotnet`; otherwise, with a Froglet command, it "
      "is application work. The map and the queue count application work only.")
    w("")
    w("## Output 1: the map of application work")
    w("")
    w("| Area | Sessions | Episodes | Rounds | Unclosed | Main codes (rounds) | Throwaway files | "
      "Sessions that opened the pack |")
    w("|---|---:|---:|---:|---:|---|---:|---:|")
    for name in AREAS:
        a = areas[name]
        w("| %s | %d | %d | %d | %d | %s | %d | %d |" % (name, a["sessions"], a["episodes"], a["rounds"],
                                                          a["unclosed"], top_codes(a["codes"]), a["throwaway"],
                                                          a["pack_sessions"]))
    w("")
    w("An episode takes the first area that fits, in the order of the table, from the Froglet written for its "
      "file or folder in the session, its codes and its command (for example `--web`). A throwaway file is a "
      "`.flet` or `.fletx` file the agent created, compiled, and named in no later call of the session (a "
      "`git add` or `git commit` counts as naming it, outside temporary folders).")
    w("")
    w("## Output 2: the queue")
    w("")
    w("The 20 heaviest groups of errors (same code, same shape of message) seen in three sessions of "
      "application work or more, %s. Weight: the rounds that show the group. The examples are written by a "
      "later step, with a compiler." % ("new since the last harvest" if result["since"]
                                        else "all new: this is the first harvest"))
    w("")
    w("| # | Code | Shape of the message | Sessions | Rounds |")
    w("|---:|---|---|---:|---:|")
    for i, g in enumerate(result["queue"], 1):
        w("| %d | %s | %s | %d | %d |" % (i, g["code"], g["shape"].replace("|", "\\|"), g["sessions"], g["rounds"]))
    w("")
    w("## The episodes read (rule R7)")
    w("")
    if reading:
        counts = {}
        for item in reading:
            k = (kinds.get(item["id"]) or {}).get("kind", "not read")
            counts[k] = counts.get(k, 0) + 1
        w("The 30 longest and the 30 unclosed episodes of application work in Claude Code sessions, read by a "
          "Claude agent and sorted with section 4. Codex episodes are left to a Codex agent (R7: same family).")
        w("")
        w("| Kind | Episodes |")
        w("|---|---:|")
        for k in list(KIND_NAMES) + ["not read"]:
            if counts.get(k):
                label = KIND_NAMES.get(k, k) if k in ("unsorted", "not read") else "%s. %s" % (k, KIND_NAMES[k])
                w("| %s | %d |" % (label, counts[k]))
        w("")
        w("| Episode | Group | Area | Rounds | Closed | Codes | Kind | Reason |")
        w("|---|---|---|---:|---|---|---|---|")
        for item in reading:
            entry = kinds.get(item["id"]) or {}
            w("| %s | %s | %s | %d | %s | %s | %s | %s |" % (
                item["id"], item["group"], item["area"], item["rounds"], "yes" if item["closed"] else "no",
                top_codes(item["codes"], 3), entry.get("kind", "-"), entry.get("line", "-").replace("|", "/")))
        unsorted = counts.get("unsorted", 0)
        read_count = len(reading) - counts.get("not read", 0)
        if read_count:
            w("")
            w("Unsorted: %d of the %d episodes read (%s). An episode is unsorted when its errors were sought on "
              "purpose (probes written to document diagnostics, to write usage examples or to test a compiler), "
              "so that none of the kinds A to I applies; the reason column says which." % (
                  unsorted, read_count, percent(unsorted, read_count)))
    else:
        w("No episode selected.")
    w("")
    w("## Measured, read, not done")
    w("")
    w("Measured, by the script: the counts above, on the share of the logs stated at the top.")
    w("")
    w("Read without being run: the episodes of the table above, by an agent, from private digests kept "
      "outside the repository.")
    w("")
    w("Not done: the examples of the queue (a later step, with a compiler); the reading of Codex episodes "
      "(left to a Codex agent, R7); any check that a command recognised by its text really compiled Froglet; "
      "a split of application work between building an application and probing the language on purpose.")
    w("")
    return "\n".join(lines)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("logs", nargs="+")
    parser.add_argument("--cache", required=True)
    parser.add_argument("--report", required=True)
    parser.add_argument("--since")
    parser.add_argument("--limit-files", type=int)
    args = parser.parse_args(argv)
    if inside_git_checkout(args.cache):
        print("refused: the cache holds private data and must not be inside a git checkout", file=sys.stderr)
        return 2
    read_now, listing = harvest(args.logs, args.cache, args.limit_files)
    result = aggregate(args.cache, listing, args.since)
    longest, unclosed = select_for_reading(result["episodes"])
    reading = write_digests(args.cache, [("longest", longest), ("unclosed", unclosed)])
    kinds = load_json(os.path.join(args.cache, "r7-kinds.json"), {})
    date = datetime.date.today().isoformat()
    report = render_report(result, reading, kinds, date)
    os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
    with open(args.report, "w", encoding="utf-8", newline="\n") as f:
        f.write(report)
    machine = {
        "version": VERSION, "date": date, "totals": result["totals"],
        "areas": result["areas"], "queue": result["queue"], "eligible_groups": result["eligible"],
        "groups_seen": result["groups_seen"], "pack_sessions": result["pack_sessions"],
        "kinds": {k: sum(1 for item in reading if (kinds.get(item["id"]) or {}).get("kind") == k)
                  for k in KIND_NAMES},
    }
    save_json(os.path.join(os.path.dirname(os.path.abspath(args.report)), "harvest.json"), machine)
    t = result["totals"]
    print("read now: %d files; in the report: %d of %d files, %d of %d bytes" % (
        read_now, t["files_read"], t["files_total"], t["bytes_read"], t["bytes_total"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
