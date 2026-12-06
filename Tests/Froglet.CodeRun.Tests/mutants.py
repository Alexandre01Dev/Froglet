#!/usr/bin/env python3
"""Named mutants of Froglet.CodeRun's guards (CONSIGNES §5, class A: it runs code readers wrote).

Each mutant removes or weakens one guard of the runner, its validation, its readers or frog examples check; the tests
must fail for every one ("killed"). A mutant that survives is a guard no test holds. Run from the repository root:

    python3 -I Tests/Froglet.CodeRun.Tests/mutants.py            # all
    python3 -I Tests/Froglet.CodeRun.Tests/mutants.py C3 C7      # some

Each file is restored after its mutant, whatever happens. The report goes to stdout and mutants-report.txt.
"""
import pathlib
import signal
import subprocess
import sys
import time

ROOT = pathlib.Path.cwd()
TESTS = ("Tests/Froglet.CodeRun.Tests/Froglet.CodeRun.Tests.csproj", None)
# frog examples check and frog publish run the real frog: their mutants are judged by the registry's tests of them.
CLI = ("Tests/Froglet.Registry.Tests/Froglet.Registry.Tests.csproj",
       "FullyQualifiedName~ExamplesCommandTests|FullyQualifiedName~PackageWalkthroughTests")
WORKSPACE = ("Tests/Froglet.Registry.Tests/Froglet.Registry.Tests.csproj", "FullyQualifiedName~RunnableTests")
ROUTES = [("Tools/FrogCli/", CLI), ("Froglet.Packages/FrogRunnableWorkspace.cs", WORKSPACE)]

V = "Froglet.CodeRun/CodeRunValidation.cs"
R = "Froglet.CodeRun/CodeRunner.cs"
IO = "Froglet.CodeRun/CodeRunIo.cs"
J = "Froglet.CodeRun/CodeRunJson.cs"
X = "Froglet.CodeRun/CodeRunExample.cs"
RD = "Froglet.CodeRun/CodeRunExampleReader.cs"
E = "Tools/FrogCli/Cli.Examples.cs"
W = "Froglet.Packages/FrogRunnableWorkspace.cs"

MUTANTS = [
    # What an example may be.
    ("C1", V, "if (!(stem[0] is (>= 'a' and <= 'z') or '_'))\n            return false;", "", "a file name may start with a digit"),
    ("C2", V, "if (!(character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))", "if (character is '/' or '\\\\')", "file names with dots, spaces, upper case"),
    ("C3", V, "return !IsDeviceName(stem);", "return true;", "Windows device names (con.flet) accepted"),
    ("C4", V, "name.Length > 64 + Extension.Length ||", "", "file names of any length"),
    ("C5", V, "if (!names.Add(file.Name))", "if (!names.Add(file.Name) && false)", "two files of the same name"),
    ("C6", V, "if (file.Text.Length > CodeRunLimits.MaxFileChars)", "if (false)", "a file of any size"),
    ("C7", V, "if (total > CodeRunLimits.MaxTotalChars)", "if (false)", "files of any total size"),
    ("C8", V, "if (files.Count > CodeRunLimits.MaxFiles)", "if (false)", "any number of files"),
    ("C9", V, "if (!names.Contains(CodeRunLimits.EntryFileName))", "if (false)", "no main.flet needed"),
    ("C10", V, "if (request.Stdin is { Length: > CodeRunLimits.MaxStdinChars })", "if (false)", "standard input of any size"),
    ("C11", V, "if (request.InstructionBudget > CodeRunLimits.MaxInstructionBudget)", "if (false)", "any instruction budget"),
    ("C12", V, "if (request.OutputLimit > CodeRunLimits.MaxOutputLimit)", "if (false)", "any output cap"),
    ("C13", V, "if (!IsKnownCapability(capability))", "if (false)", "unknown capabilities accepted"),
    ("C14", V, "List<string> missing = [.. capabilities.Where(capability => !Given.Contains(capability))", "List<string> missing = [.. capabilities.Where(capability => false)", "an example declaring net is run"),
    # The run.
    ("C15", R, "if (!allowCapabilities && CodeRunCapabilities.WhyNotRunnable(request.Capabilities) is { } reason)", "if (false && CodeRunCapabilities.WhyNotRunnable(request.Capabilities) is { } reason)", "declared capabilities run"),
    ("C16", R, "if (CodeRunValidation.Problem(request) is { } problem)", "if (false && CodeRunValidation.Problem(request) is { } problem)", "requests not validated"),
    ("C17", R, "long budget = request.InstructionBudget > 0 ? request.InstructionBudget : CodeRunLimits.DefaultInstructionBudget;", "long budget = request.InstructionBudget > 0 ? request.InstructionBudget : long.MaxValue;", "no default instruction budget"),
    ("C18", R, "execution = machine.Execute(new FletExecutionOptions { InstructionBudget = budget });", "execution = machine.Execute(new FletExecutionOptions());", "the budget not given to the VM"),
    ("C19", R, "int outputLimit = request.OutputLimit > 0 ? request.OutputLimit : CodeRunLimits.DefaultOutputLimit;", "int outputLimit = request.OutputLimit > 0 ? request.OutputLimit : int.MaxValue;", "no default output cap"),
    ("C20", R, "                .UseClock(new FletTestClock())\n", "", "the real clock (runs not deterministic)"),
    ("C21", R, "            if (File.Exists(path))\n                File.Delete(path);", "", "the previous example's files stay"),
    ("C22", R, "            _input.Reset(null);\n", "", "a run's input left for the next"),
    ("C23", R, "            _output.Reset(0);\n            _input.Reset(null);", "            _input.Reset(null);", "a run's output kept alive after it"),
    ("C24", R, "string path = file.Name == CodeRunLimits.EntryFileName ? EntryPath : Path.Combine(Root, file.Name);", "string path = file.Name == CodeRunLimits.EntryFileName ? EntryPath : Path.Combine(Root, \"..\", file.Name);", "files written outside the workspace"),
    ("C25", IO, "        if (_buffer.Length < _limit)\n            _buffer.Append(value);\n        else\n            Truncated = true;", "        _buffer.Append(value);", "single characters past the cap"),
    ("C26", IO, "        if (room > 0)\n            _buffer.Append(value, 0, room);\n        Truncated = true;", "        _buffer.Append(value);\n        Truncated = true;", "strings past the cap"),
    # On Linux the default new line is already "\n": C27 is equivalent there, and killed on Windows.
    ("C27", IO, "public CapturedOutput() => NewLine = \"\\n\";", "public CapturedOutput() { }", "\\r\\n line ends on Windows"),
    ("C28", R, "            if (_output.Truncated)\n", "            if (false)\n", "a truncated output not reported"),
    # Requests from another origin.
    ("C29", J, "new JsonDocumentOptions { MaxDepth = 4 }", "new JsonDocumentOptions { MaxDepth = 64 }", "requests nested deeply"),
    ("C30", J, "if (capabilities.Count > CodeRunLimits.MaxCapabilities)\n                        break;", "", "any number of capabilities read"),
    ("C31", J, "? (long)Math.Clamp(number, 0, long.MaxValue)", "? (long)number", "negative numbers read as they are"),
    # What an example must give.
    ("C32", X, "if (result.Reason is not null)\n            return", "if (false)\n            return", "an example not run passes"),
    ("C33", X, "if (result.ExitCode is CodeRunExitCodes.HostFailure)", "if (false)", "a runner failure passes"),
    ("C34", X, "if (!result.Diagnostics.Any(diagnostic => diagnostic.Code == code))", "if (false)", "expected codes not checked"),
    ("C35", X, "int? exit = ExitCode ?? (CodeList.Count == 0 ? CodeRunExitCodes.Success : null);", "int? exit = ExitCode;", "a failing example without expectations passes"),
    ("C36", X, "if (Stdout is { } expected && !FrogRunnableExamples.SameOutput(result.Stdout, expected))", "if (false)", "the output not compared"),
    # Readers.
    ("C37", RD, "if (!SkippedFolders.Contains(Path.GetFileName(child)) && (new DirectoryInfo(child).Attributes & FileAttributes.ReparsePoint) == 0)", "if ((new DirectoryInfo(child).Attributes & FileAttributes.ReparsePoint) == 0)", ".frog, node_modules searched"),
    ("C38", RD, "return new CodeRunExampleRead(origin, null, $\"Unknown field", "if (false) return new CodeRunExampleRead(origin, null, $\"Unknown field", "unknown fields of example.json ignored"),
    ("C39", RD, "string? problem = CodeRunValidation.Problem(example.ToRequest());", "string? problem = null;", "examples read without validation"),
    ("C40", RD, "if (problem is null && example.Packages.Any(package => !IsPackageReference(package)))", "if (false)", "package references not checked"),
    ("C41", RD, "error ??= $\"Unknown word", "_ = $\"Unknown word", "unknown fence words ignored"),
    # frog examples check, frog publish.
    ("C42", E, "        if (!example.Runs)\n        {\n            yield return CompileOnly(example, runner);\n            yield break;\n        }", "", "examples declaring a capability run by frog"),
    ("C43", E, "                : \"it does not compile: \" + result.Stderr.TrimEnd();", "                : null;", "an example declaring a capability may not compile"),
    ("C44", E, "foreach (string tier in example.Tiers.Where(tier => onlyTiers is null || onlyTiers.Contains(tier)))", "foreach (string tier in example.Tiers)", "--tiers ignored"),
    ("C45", E, "if (!byName.TryGetValue(name, out FletLockedLibrary? library) || library.Version != version)", "if (!byName.TryGetValue(name, out FletLockedLibrary? library))", "a package at another version than the lock's"),
    ("C46", E, "        if (failed > 0)\n", "        if (false)\n", "frog examples check exits 0 on a failure"),
    ("C47", "Tools/FrogCli/Cli.Registry.cs", ".Where(outcome => outcome.Failed))", ".Where(outcome => false))", "frog publish ignores failing examples"),
    ("C48", W, "            if (!IsModuleName(module))\n", "            if (false)\n", "host module names written into the manifest unchecked"),
    # The output's buffer between runs.
    ("C49", IO, "        if (_buffer.Capacity > KeptCapacity)\n            _buffer.Capacity = KeptCapacity;\n", "", "a long output's memory kept between runs"),
]


def run(command, timeout=None):
    return subprocess.run(command, cwd=ROOT, capture_output=True, text=True, timeout=timeout)


# A mutant that removes a budget turns a test's endless loop into a hang: the test host is stopped after this long
# (the run then fails, and the mutant is killed), and the whole run after twice as long.
HANG_SECONDS = 120


def main():
    # Stopped (tmux closed, Ctrl+C), the file under mutation is still restored by the finally below.
    for stop in (signal.SIGTERM, signal.SIGHUP):
        signal.signal(stop, lambda *_: sys.exit(130))
    wanted = set(sys.argv[1:])
    report = []
    built = set()
    for name, path, old, new, what in MUTANTS:
        if wanted and name not in wanted:
            continue
        file = ROOT / path
        original = file.read_text(encoding="utf-8")
        if original.count(old) != 1:
            report.append(f"{name} NOT APPLIED ({original.count(old)} matches) {path}: {what}")
            print(report[-1], flush=True)
            continue
        tests, test_filter = next((route for prefix, route in ROUTES if path.startswith(prefix)), TESTS)
        built.add(tests)
        started = time.time()
        try:
            file.write_text(original.replace(old, new), encoding="utf-8")
            build = run(["dotnet", "build", tests, "-nologo", "-v", "q", "-m:2"])
            if build.returncode != 0:
                verdict = "killed (does not compile)"
            else:
                arguments = ["dotnet", "test", tests, "--no-build", "-nologo", "--blame-hang-timeout", f"{HANG_SECONDS}s"] + \
                    (["--filter", test_filter] if test_filter else [])
                try:
                    test = run(arguments, timeout=4 * HANG_SECONDS)
                except subprocess.TimeoutExpired:
                    test = None
                verdict = "killed (hangs)" if test is None else "killed" if test.returncode != 0 else "SURVIVED"
                if test is not None and test.returncode != 0:
                    failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith(("Failed ", "Échoué "))]
                    verdict += f" by {len(failed)} test(s): " + "; ".join(
                        line.split(" [")[0].split(" ", 1)[1].split(".")[-1] for line in failed[:3])
        finally:
            file.write_text(original, encoding="utf-8")
        report.append(f"{name} {verdict} — {what} ({path}, {time.time() - started:.0f} s)")
        print(report[-1], flush=True)
    for tests in built:  # leave the tree built from the real sources
        run(["dotnet", "build", tests, "-nologo", "-v", "q", "-m:2"])
    (ROOT / "Tests/Froglet.CodeRun.Tests/mutants-report.txt").write_text("\n".join(report) + "\n", encoding="utf-8")
    survivors = [line for line in report if "SURVIVED" in line or "NOT APPLIED" in line]
    print(f"\n{len(report) - len(survivors)}/{len(report)} killed")
    return 1 if survivors else 0


if __name__ == "__main__":
    sys.exit(main())
