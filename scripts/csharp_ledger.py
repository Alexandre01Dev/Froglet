"""Generate conservative parity obligations from the pinned archive, never infer behavioural parity."""
from pathlib import Path
import re
import runpy
import subprocess

tag = Path("Tools/FrogCliSelfHost/bootstrap/managed.rev").read_text().strip()
ledger = Path("Docs/design/csharp-ledger.tsv")
header = "what\tC# path\treplacement\tcheck\tstate"
previous = {}
if ledger.exists():
    for line in ledger.read_text().splitlines()[1:]:
        item, source, *_ = line.split("\t")
        previous[item, source] = line
rows = {}


def record(what, source, replacement="archive only", check="recover-managed.sh full", state="open"):
    key = what, source
    prior = previous.get(key)
    rows[key] = prior if prior and not prior.endswith("\topen") else "\t".join((what, source, replacement, check, state))


def git(*args):
    return subprocess.check_output(["git", *args]).decode().splitlines()


paths = git("ls-tree", "-r", "--name-only", tag)
kept = set(git("ls-files"))
intent = {"Docs": "comparison baseline", "EngineContracts": "engine contract text",
          "Examples": "foreign example", "Site": "documentation example", "Tools": "foreign test input"}
for path in paths:
    if not path.endswith((".csproj", ".cs", ".sln", ".cs.txt")):
        continue
    if path in kept:
        record("retain " + intent[path.split("/")[0]], path, path, "git diff " + tag + " -- " + path, "covered")
        continue
    kind = "project" if path.endswith((".csproj", ".sln")) else "test file" if path.startswith("Tests/") else "source"
    record(kind, path)
    if path.startswith(("Tools/FrogletLanguageServer/", "Tools/FrogletMcp/")) or path.endswith(("FrogDiagnosticCodes.cs", "FletIlSupportMatrix.cs")):
        text = "\n".join(git("show", tag + ":" + path))
        if path.startswith("Tools/"):
            pattern = r'"((?:(?:froglet|textDocument|workspace|window|client|notebookDocument|callHierarchy|typeHierarchy|completionItem|codeAction|documentLink|codeLens|inlayHint|tools|prompts|resources|notifications|\$)/[A-Za-z0-9_/$]+|initialize|initialized|shutdown|exit|ping|frog_[a-z_]+))"'
            for handler in re.findall(r"\.WithHandler<([A-Za-z0-9]+)>", text):
                record("LSP " + handler, path, "Tools/FrogCliSelfHost/src/Cli/Lsp*.flet", "Lsp.sh + individual request")
            for method in set(re.findall(pattern, text)):
                record("protocol " + method, path, "Tools/FrogCliSelfHost/src/Cli", "scripts/native-flows.py + individual request")
        else:
            for code in set(re.findall(r'"(FLET[A-Z]*[0-9]+)"', text)):
                record("diagnostic " + code, path, "Tools/FletSelfHost/Diagnostics", "compare fixture and explanation")
parity = runpy.run_path("Tools/FrogCliSelfHost/tests/parity/commands.py")
for cmd, opt, where in parity["rows"]()[0]:
    if where != "only new":
        record(("frog " + cmd + " " + opt).strip(), "Tools/FrogCli/Cli.cs",
               "archive only" if where == "only C#" else "Tools/FrogCliSelfHost/src/Cli",
               "tests/parity/commands.py + command behaviour")
ledger.write_text(header + "\n" + "\n".join(sorted(rows.values())) + "\n")
