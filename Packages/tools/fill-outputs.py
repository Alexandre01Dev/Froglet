#!/usr/bin/env python3
"""Writes the ```output block of each runnable example whose output block is a lone `?`.

    python3 -I fill-outputs.py <frog> <package source folder> <installed copy of the package>

Called by run-tests.sh when FILL=1, before the package is published: an example is run in the installed copy
(where its dependencies are), and what it prints is written into the Markdown file, in both folders. Examples
whose output block already has content are left alone: `frog publish` is what checks those.
"""
import glob
import os
import re
import subprocess
import sys

frog, source, work = sys.argv[1:4]
pattern = re.compile(r"```froglet run\n(.*?)```\n\n```output\n\?\n```", re.S)
for path in [os.path.join(source, "README.md")] + sorted(glob.glob(os.path.join(source, "docs", "*.md"))):
    if not os.path.exists(path):
        continue
    text = open(path).read()

    def fill(match):
        program = os.path.join(work, "fill_example.flet")
        with open(program, "w") as handle:
            handle.write(match.group(1))
        result = subprocess.run([frog, "run", "fill_example.flet", "--plain"], cwd=work, capture_output=True,
                                text=True, timeout=300)
        os.remove(program)
        if result.returncode != 0:
            sys.exit(f"{path}: an example fails:\n{result.stdout}{result.stderr}")
        return f"```froglet run\n{match.group(1)}```\n\n```output\n{result.stdout.rstrip()}\n```"

    filled = pattern.sub(fill, text)
    if filled != text:
        open(path, "w").write(filled)
        open(os.path.join(work, os.path.relpath(path, source)), "w").write(filled)
        print(f"filled: {os.path.relpath(path, source)}")
