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
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hand_mutants import run_mutants  # noqa: E402  (python3 -I leaves the script's folder off the path)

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


if __name__ == "__main__":
    sys.exit(run_mutants("native-link-mutants", MUTANTS, SUITES))
