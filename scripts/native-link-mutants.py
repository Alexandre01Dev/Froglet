#!/usr/bin/env python3
"""Hand-made mutants of how frog ends a native link (FrogNativeTools.LinkArguments): a MinGW toolchain's runtime is
linked into what frog builds -- frog build --lib, frog run --native, the libraries native packages build from their
sources -- so a DLL needs the system's DLLs only. Each mutant changes one decision; the tests must fail on it
("killed"). Rule 6b of LILYFRAME_STATUS.md.

The mutants run in a detached copy of the repository (under FROG_BUILD_ROOT, ~/build by default), so the working tree
is never touched. frog build --lib and frog run --native are checked through the real frog (Froglet.Mcp.Tests), with a
stand-in compiler that says it builds for MinGW; on Windows, the next to last test of FrogBuildLibTests also reads the
import table of a DLL MinGW's gcc built. Usage, from the repository root:

    python3 -I scripts/native-link-mutants.py [--only N[,N...]] [--keep]
"""

import os
import shutil
import subprocess
import sys
import time

SUITES = [
    ("Tests/Froglet.Tests/Froglet.Tests.csproj", "FullyQualifiedName~FrogNativeLinkTests"),
    ("Tests/Froglet.Mcp.Tests/Froglet.Mcp.Tests.csproj", "FullyQualifiedName~FrogBuildLibTests"),
]
TOOLS = "Froglet.Packages.Native/FrogNativeTools.cs"

# (file, text, replacement, what it breaks). Each text occurs exactly once in its file.
MUTANTS = [
    (TOOLS, 'target.Contains("-windows-gnu", StringComparison.OrdinalIgnoreCase)', "false",
     "clang for MinGW is not MinGW"),
    (TOOLS, 'target.Contains("-mingw", StringComparison.OrdinalIgnoreCase)', "false",
     "MinGW's gcc is not MinGW"),
    (TOOLS, 'target is not null && (target.Contains("-mingw"', 'target is not null && !(target.Contains("-mingw"',
     "every other target is the one linked statically"),
    (TOOLS, ': libraries.Count == 0 ? ["-static"]', ': libraries.Count == 0 ? []', "-static left out"),
    (TOOLS, ': ["-static", "-Wl,-Bdynamic", .. libraries, "-Wl,-Bstatic"];', ': ["-static", .. libraries];',
     "the code's libraries linked statically too"),
    (TOOLS, 'return result.ExitCode == 0 && line.Length > 0 ? line : null;', "return null;",
     "the compiler's target never read"),
    ("Tools/FrogCli/Cli.Build.cs",
     "arguments.AddRange(FrogNativeTools.LinkArguments(await FrogNativeTools.TargetAsync(compiler), linker));",
     "arguments.AddRange(linker);", "frog build --lib links as before"),
    ("Tools/FrogCli/Cli.Run.cs",
     "linkerArguments = FrogNativeTools.LinkArguments(await FrogNativeTools.TargetAsync(compiler), linkerArguments);",
     "", "frog run --native links as before"),
    ("Froglet.Packages.Native/FrogNativeBuilder.cs",
     "await FrogNativeTools.TargetAsync((cpp ? cxx! : c).Path, cancellationToken).ConfigureAwait(false), []));",
     "null, []));", "a native package's library links as before"),
]


def run(command, directory, timeout):
    started = time.time()
    try:
        result = subprocess.run(command, cwd=directory, capture_output=True, text=True, timeout=timeout)
        return result.returncode, result.stdout + result.stderr, time.time() - started
    except subprocess.TimeoutExpired:
        return -1, "timeout", time.time() - started


def build(copy):
    for project, _ in SUITES:
        code, output, _ = run(["nice", "-n", "10", "dotnet", "build", project, "-c", "Debug", "-m:2", "-nologo", "-v", "q"],
                              copy, 1800)
        if code != 0:
            return code, output
    return 0, ""


def test(copy):
    for project, selection in SUITES:
        code, output, _ = run(["nice", "-n", "10", "dotnet", "test", project, "--no-build", "--filter", selection],
                              copy, 900)
        if code != 0:
            return code, output
    return 0, ""


def main():
    keep = "--keep" in sys.argv
    only = None
    if "--only" in sys.argv:
        only = {int(value) for value in sys.argv[sys.argv.index("--only") + 1].split(",")}
    source = os.getcwd()
    if not os.path.exists(os.path.join(source, "Froglet.sln")):
        print("run from the repository root (Froglet.sln)")
        return 2
    root = os.environ.get("FROG_BUILD_ROOT", os.path.expanduser("~/build"))
    copy = os.path.join(root, "native-link-mutants")
    if os.path.exists(copy):
        shutil.rmtree(copy)
    shutil.copytree(source, copy, ignore=shutil.ignore_patterns("bin", "obj", ".git", "node_modules", "TestResults"))

    code, output = build(copy)
    if code != 0:
        print("the copy does not build:\n" + output[-3000:])
        return 1
    code, output = test(copy)
    if code != 0:
        print("the tests fail before any mutant:\n" + output[-3000:])
        return 1

    survived = 0
    for number, (path, text, replacement, what) in enumerate(MUTANTS, start=1):
        if only is not None and number not in only:
            continue
        file = os.path.join(copy, path)
        with open(file, encoding="utf-8") as handle:
            original = handle.read()
        if original.count(text) != 1:
            print(f"{number:2} MISSING  {path}: {what} (the text occurs {original.count(text)} times)")
            survived += 1
            continue
        with open(file, "w", encoding="utf-8") as handle:
            handle.write(original.replace(text, replacement, 1))
        try:
            started = time.time()
            code, output = build(copy)
            if code != 0:
                verdict = "unviable"
            else:
                code, output = test(copy)
                verdict = "killed" if code != 0 else "SURVIVED"
                if code == 0:
                    survived += 1
            print(f"{number:2} {verdict:8} {time.time() - started:5.0f} s  {path.split('/')[-1]}: {what}", flush=True)
        finally:
            with open(file, "w", encoding="utf-8") as handle:
                handle.write(original)
    if not keep:
        shutil.rmtree(copy, ignore_errors=True)
    print(f"{len(MUTANTS) if only is None else len(only)} mutants, {survived} survived")
    return 1 if survived else 0


if __name__ == "__main__":
    sys.exit(main())
