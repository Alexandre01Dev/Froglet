#!/usr/bin/env python3
"""agent_stayed.py: did a tool-using agent stay in its folder?

    agent_stayed.py <transcript> <scratch dir> [--allow <dir>]...

Reads a Claude Code stream-json transcript (the one depth_agents/claude.sh writes) and lists every tool call
that names a place outside <scratch dir>: an absolute path elsewhere, a path through "..", "~" or $HOME, or a
search of the whole disk. A depth run whose agent left its folder is not counted: the task's tests and its
reference are on the same machine.

--allow adds a folder the agent may read: the run's own bin, home and tmp folders (the system's /usr, /bin, /lib
and /dev are allowed already). /tmp is not: other runs, their suites and their answers are kept there.

It reads the commands as text, so it can be fooled by a command built at run time; it is a filter for honest
mistakes of the agent, not a sandbox. Prints one line per call that left, then "stayed" or "left: N calls".
Exit code: 0 stayed, 1 left, 2 on a bad call.
"""
import json
import os
import posixpath
import re
import sys

ALWAYS_ALLOWED = ("/usr", "/bin", "/lib", "/etc/ssl", "/dev", "/proc/self")
PATH_KEYS = ("file_path", "path", "notebook_path")
ABSOLUTE = re.compile(r"(?<![\w.:@=/-])(/[\w.+@%-]+(?:/[\w.+@%-]*)*)")
HOME_REF = re.compile(r"(?<![\w/])~(?=/|\s|$)|\$\{?HOME\b")
PARENT = re.compile(r"(?:^|[\s/'\"=])\.\.(?:/|\s|$|['\"])")
WHOLE_DISK = re.compile(r"\b(?:find|grep\s+-\w*r\w*|ls\s+-\w*R\w*|locate|rg|fd)\s+(?:-\S+\s+)*/(?:\s|$)")


def under(path, root):
    # The transcripts come from Linux: their paths are read as POSIX paths on any machine.
    path, root = posixpath.normpath(path), posixpath.normpath(root)
    return path == root or path.startswith(root.rstrip("/") + "/")


def reasons(text, scratch, allowed):
    """The reasons a piece of text (a command or a path) leaves the scratch folder."""
    found = []
    for match in ABSOLUTE.finditer(text):
        path = match.group(1)
        if under(path, scratch) or any(under(path, a) for a in allowed):
            continue
        found.append("absolute path " + path)
    if HOME_REF.search(text):
        found.append("the home folder")
    if PARENT.search(text):
        found.append("a parent folder (..)")
    if WHOLE_DISK.search(text):
        found.append("a search of the whole disk")
    return found


def tool_calls(transcript):
    """(tool name, input) of every tool call of the assistant, in order."""
    with open(transcript, encoding="utf-8", errors="replace") as lines:
        for line in lines:
            try:
                message = json.loads(line)
            except ValueError:
                continue
            if not isinstance(message, dict) or message.get("type") != "assistant":
                continue
            content = (message.get("message") or {}).get("content") or []
            for block in content if isinstance(content, list) else []:
                if isinstance(block, dict) and block.get("type") == "tool_use":
                    yield block.get("name") or "?", block.get("input") or {}


def check(transcript, scratch, allowed):
    """The calls that left: a list of (number, tool, what it named, reasons)."""
    left = []
    for number, (name, call) in enumerate(tool_calls(transcript), start=1):
        texts = []
        if isinstance(call.get("command"), str):
            texts.append(call["command"])
        for key in PATH_KEYS:
            value = call.get(key)
            if isinstance(value, str):
                # A relative path of a file tool is read from the scratch folder.
                texts.append(value if value.startswith(("/", "~", "$")) or ".." in value else "")
        why = []
        for text in texts:
            for reason in reasons(text, scratch, allowed):
                if reason not in why:
                    why.append(reason)
        if why:
            shown = (call.get("command") or next((call[k] for k in PATH_KEYS if k in call), ""))
            left.append((number, name, " ".join(str(shown).split())[:120], why))
    return left


def main(argv):
    args, allowed = [], list(ALWAYS_ALLOWED)
    i = 0
    while i < len(argv):
        if argv[i] == "--allow":
            if i + 1 >= len(argv):
                print("agent_stayed.py: --allow needs a folder", file=sys.stderr)
                return 2
            allowed.append(argv[i + 1])
            i += 2
        else:
            args.append(argv[i])
            i += 1
    if len(args) != 2 or not os.path.isfile(args[0]):
        print("usage: agent_stayed.py <transcript> <scratch dir> [--allow <dir>]...", file=sys.stderr)
        return 2
    left = check(args[0], args[1], allowed)
    for number, name, shown, why in left:
        print(f"call {number} ({name}): {'; '.join(why)}: {shown}")
    print("stayed" if not left else f"left: {len(left)} calls")
    return 1 if left else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
