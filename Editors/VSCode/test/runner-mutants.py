#!/usr/bin/env python3
"""Named mutants of the Run action's runner choice and of the language server's start advice.

Each mutant breaks one rule: Core first, the CLI's search order, the workspace trust guards (class A:
Docs/froglet/security.md), the mapping onto frog run, the messages that say how to build. The extension's tests must
fail for every one ("killed"); a mutant that survives is a rule no test holds. Run from Editors/VSCode:

    python3 -I test/runner-mutants.py          # all
    python3 -I test/runner-mutants.py R3 R7    # some

Each file is restored after its mutant, whatever happens. Exit status 1 when a mutant survives.
"""
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
TESTS = ["test/froglet-runner-cli.test.js", "test/froglet-runner.test.js", "test/froglet-lsp-resolve.test.js",
         "test/froglet-workspace-trust.test.js"]
RUNNER = "src/froglet-runner.js"
LSP = "src/froglet-lsp-resolve.js"

MUTANTS = [
    ("R1", RUNNER, "  if (coreProject) {\n    return { kind: \"core\"", "  if (false) {\n    return { kind: \"core\"",
     "Core no longer first where it exists"),
    ("R2", RUNNER, "  const trusted = policy.trusted === true;", "  const trusted = policy.trusted !== false;",
     "an absent trust policy taken as trusted"),
    ("R3", RUNNER, "  if (workspace) {\n    if (trusted) {", "  if (workspace) {\n    if (true) {",
     "workspace froglet.cli.path used in an untrusted folder"),
    ("R4", RUNNER, "\"workspace setting froglet.cli.path\", true)", "\"workspace setting froglet.cli.path\", false)",
     "workspace froglet.cli.path started without asking"),
    ("R5", RUNNER, "  if (own) {\n    if (trusted) {", "  if (own) {\n    if (true) {",
     "the checkout's CLI used in an untrusted folder"),
    ("R6", RUNNER, "return found({ command: own.command, args: own.args }, own.origin, true);",
     "return found({ command: own.command, args: own.args }, own.origin, false);",
     "the checkout's CLI started without asking"),
    ("R7", RUNNER, "    ignored.push(`the ${own.origin} (${[own.command, ...own.args].join(\" \")}): the folder is not trusted`);\n",
     "", "the skipped checkout CLI not reported"),
    ("R8", RUNNER, "  const own = repository ? repositoryCli(repository, fileSystem) : undefined;", "  const own = undefined;",
     "the checkout's CLI never looked for"),
    ("R9", RUNNER, "fileSystem.statSync(candidate).mtimeMs > fileSystem.statSync(best).mtimeMs",
     "fileSystem.statSync(candidate).mtimeMs < fileSystem.statSync(best).mtimeMs", "the older build chosen"),
    ("R10", RUNNER, "  if (fileSystem.existsSync(project)) {", "  if (false) {", "no dotnet run fallback without a build"),
    ("R11", RUNNER, "  const login = typeof loginPath === \"function\" ? loginPath() : loginPath;", "  const login = loginPath;",
     "a lazy login shell PATH never asked"),
    ("R12", RUNNER, "      if (existsSync(path.join(directory, \"Froglet.sln\"))) return directory;",
     "      if (existsSync(path.join(directory, \"Froglet.sln\")) && directory === root) return directory;",
     "the checkout not found above the file's folder"),
    ("R13", RUNNER, "+ \"In a froglet checkout, build the CLI with `dotnet build Tools/FrogCli -c Release`; elsewhere, put `frog` on \"",
     "+ \"Elsewhere, put `frog` on \"", "the missing-runner message without the build command"),
    ("R14", RUNNER, "  const notUsed = resolved.ignored.length > 0 ? ` Not used: ${resolved.ignored.join(\"; \")}.` : \"\";\n  return \"Nothing",
     "  const notUsed = \"\";\n  return \"Nothing", "the missing-runner message hides what trust ruled out"),
    ("R15", RUNNER, "  result.push(options.mode === \"il\" ? \"--il\" : \"--vm\");", "  result.push(\"--vm\");",
     "IL runs on the VM"),
    ("R16", RUNNER, "    result.push(\"--entry\", functionName);", "    result.push(\"--function\", functionName);",
     "a function passed as Core's --function"),
    ("R17", RUNNER, "    result.push(\"--invoke\", eventName);", "    result.push(\"--event\", eventName);",
     "an event passed as Core's --event"),
    ("R18", RUNNER, "    if (startupArguments.length > 0) {\n      throw new Error(\"frog run calls a function",
     "    if (false) {\n      throw new Error(\"frog run calls a function", "function arguments silently dropped"),
    ("R19", RUNNER, "  if (options.budgetMode?.trim()) {", "  if (false) {", "an IL budget silently dropped"),
    ("R20", RUNNER, "    if (options.mode !== \"vm\") {\n      throw new Error(\"frog run caps the VM only",
     "    if (false) {\n      throw new Error(\"frog run caps the VM only", "an IL instruction limit passed to frog"),
    ("R21", RUNNER, "    const chosen = rootFile || options.startupFile?.trim();", "    const chosen = rootFile;",
     "a manifest's startup file not given: its startup target would run as well"),
    ("R22", RUNNER, "  if (rootFile && !isManifest) {", "  if (false) {", "a root override accepted on a plain file"),
    ("R23", LSP, "  if (repository && !findRepositoryBuild(workspacePath)) {", "  if (repository) {",
     "'nothing is built' said of a checkout whose build trust ruled out"),
    ("R24", LSP, "\"No language server is built in this checkout: run `dotnet build Tools/FrogletLanguageServer -c Release` \"",
     "\"No language server is built in this checkout: build it \"", "the server advice without the build command"),
    ("R25", LSP, "  if (resolved.command !== \"froglet-lsp\") {", "  if (false) {",
     "a server that was found but failed told to install one"),
    ("R26", "package.json", "        \"froglet.debug.adapterPath\",\n        \"froglet.cli.path\"\n",
     "        \"froglet.debug.adapterPath\"\n", "froglet.cli.path not a restricted configuration"),
]


def tests_pass():
    result = subprocess.run(["node", "--test", *TESTS], cwd=ROOT, capture_output=True, text=True, timeout=300)
    return result.returncode == 0


def main():
    wanted = set(sys.argv[1:])
    if not tests_pass():
        print("The tests fail before any mutant: fix them first.")
        return 2
    survivors = []
    for key, relative, old, new, what in MUTANTS:
        if wanted and key not in wanted:
            continue
        file = ROOT / relative
        original = file.read_text(encoding="utf-8")
        if original.count(old) != 1:
            print(f"{key}: the text to mutate is not found once in {relative}")
            return 2
        try:
            file.write_text(original.replace(old, new), encoding="utf-8")
            killed = not tests_pass()
        finally:
            file.write_text(original, encoding="utf-8")
        print(f"{key:4} {'killed  ' if killed else 'SURVIVED'} {what}")
        if not killed:
            survivors.append(key)
    total = len([m for m in MUTANTS if not wanted or m[0] in wanted])
    print(f"{total - len(survivors)}/{total} killed")
    return 1 if survivors else 0


if __name__ == "__main__":
    sys.exit(main())
