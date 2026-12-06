#!/usr/bin/env python3
"""Counts source lines the same way for every language: lines that are neither blank nor a comment alone.

A comment line is one whose first non-blank characters are //, /* or * (the continuation of a block comment).
Froglet, Rust, C#, Go and C all write comments that way, so one rule serves the five. Lines that mix code and a
trailing comment count as code.

    count_lines.py <file-or-folder>… [--ext .flet,.rs]   prints: files, all lines, code lines
"""
import argparse
import os

DEFAULT_EXTENSIONS = (".flet", ".rs", ".cs", ".go", ".c", ".h")
SKIPPED_FOLDERS = {"target", "bin", "obj", ".git", ".frog", "build", "node_modules"}


def count_file(path):
    total = code = 0
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            total += 1
            stripped = line.strip()
            if stripped and not stripped.startswith(("//", "/*", "*")):
                code += 1
    return total, code


def count(paths, extensions=DEFAULT_EXTENSIONS):
    files = total = code = 0
    for path in paths:
        if os.path.isfile(path):
            candidates = [path]
        else:
            candidates = []
            for root, folders, names in os.walk(path):
                folders[:] = [d for d in folders if d not in SKIPPED_FOLDERS]
                candidates += [os.path.join(root, n) for n in names if n.endswith(extensions)]
        for candidate in candidates:
            t, c = count_file(candidate)
            files += 1
            total += t
            code += c
    return {"files": files, "lines": total, "code": code}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+")
    parser.add_argument("--ext", default=",".join(DEFAULT_EXTENSIONS))
    args = parser.parse_args()
    result = count(args.paths, tuple(args.ext.split(",")))
    print(f"{result['files']} files, {result['lines']} lines, {result['code']} code lines")


if __name__ == "__main__":
    main()
