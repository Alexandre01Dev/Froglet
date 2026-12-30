#!/usr/bin/env python3
"""Build a portable server and the registry-capable frog client from two local checkouts."""
from pathlib import Path
import json
from controls import inventory
import os
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

kit = Path(__file__).resolve().parent
if len(sys.argv) != 4:
    sys.exit("usage: python3 build.py FROGLET LILYFRAME NEW_DIRECTORY")
frog, lily, dest = (Path(s).resolve() for s in sys.argv[1:])
if not (lily / "src/LilyFrame.Style/LilyFrame.Style.csproj").is_file():
    sys.exit("Missing LilyFrame.Style in " + str(lily))
if dest.exists():
    sys.exit("Use a new output directory.")
os.environ.update(LILYFRAME_ROOT=str(lily), DOTNET_CLI_TELEMETRY_OPTOUT="1")
def revision(path):
    return subprocess.check_output(["git", "-C", str(path), "rev-parse", "HEAD"], text=True).strip()

with tempfile.TemporaryDirectory(dir=dest.parent) as temp:
    tmp = Path(temp)
    checkout = frog
    source = revision(checkout)
    if not (checkout / "Froglet.Registry/Froglet.Registry.csproj").is_file():
        # This server and its administrative client still use the last managed release.
        # Extract it without switching the caller's branch or invoking a network service.
        source = (checkout / "Tools/FrogCliSelfHost/bootstrap/managed.rev").read_text().strip()
        frog = tmp / "managed"
        subprocess.run(["bash", str(checkout / "scripts/recover-managed.sh"), str(frog), "full"], check=True)
    args = ["-c", "Release", "--nologo", "-v", "minimal", "-m:2", "-p:UseAppHost=false",
            "-p:SkipNativeEngineBuild=true", "-p:DebugType=None", "-p:WarningsAsErrors=NU1903%3BNU1904"]
    refs = ET.parse(frog / "Froglet/Froglet.csproj")
    if refs.find(".//PackageReference[@Include='YamlDotNet'][@Version='18.1.1']") is not None:
        args.append("-p:CustomAfterMicrosoftCommonTargets=" + str(kit / "registry.targets"))
    stage = tmp / "bundle"
    stage.mkdir()
    for project, name, dll in [("Froglet.Registry", "server", "frogpkg"), ("Tools/FrogCli", "client", "frog")]:
        out = stage / name
        subprocess.run(["dotnet", "publish", project, "--artifacts-path", str(tmp / "obj"),
                        *args, "-o", str(out)], cwd=frog, check=True)
        deps = json.loads((out / (dll + ".deps.json")).read_text())["libraries"]
        if [k for k in deps if k.startswith("YamlDotNet/")] != ["YamlDotNet/18.1.2"] or not (out / (dll + ".dll")).is_file():
            sys.exit("Unexpected publish output for " + name)
    for required in ("server/ui/site.fletx", "server/ui/site.moss", "server/runtimes/linux-x64/native/libe_sqlite3.so",
                     "server/runtimes/linux-arm64/native/libe_sqlite3.so"):
        if not (stage / required).is_file():
            sys.exit("Missing runtime file " + required)
    for name in ("libraries", "weather"):
        origin = frog / "Examples/FrogPackages" / name
        for line in subprocess.check_output(["git", "-C", str(checkout), "ls-tree", "-r", "--name-only", source, "--", str(origin.relative_to(frog))], text=True).splitlines():
            target = stage / "examples" / Path(line).relative_to("Examples/FrogPackages")
            target.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(frog / line, target)
    for name in ("LICENSE", "LICENSE-APACHE", "LICENSE-MIT", "LICENSE-MPL", "Froglet.Registry/LICENSE",
                 "Froglet.Registry/Web/Grammars/THIRD-PARTY-NOTICES.txt"):
        target = stage / "licenses" / name
        target.parent.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(frog / name, target)
    shutil.copyfile(lily / "LICENSE", stage / "licenses/LilyFrame-LICENSE")
    (stage / "versions.json").write_text(json.dumps({"froglet": source, "lilyframe": revision(lily),
        "sdk": subprocess.check_output(["dotnet", "--version"], cwd=frog, text=True).strip(),
        "yaml": [k for k in deps if k.startswith("YamlDotNet/")]}, indent=2) + "\n")
    for file in ("Caddyfile", "compose.yaml", "frogpkg", "snapshot.py", "check.py", "example.py", "essai.py",
                 "build.py", "registry.targets", "deploy", "controls.py", "archive.py", "tests_ops.py", "TESTEURS.md", "SERVEUR.md",
                 "monitor.py", "test_monitor.py", "MIGRATION.md", "migration.py", "test_migration.py",
                 "compose.shared.yaml", "shared-entry.sh"):
        shutil.copy2(kit / file, stage / file)
    shutil.copy2(kit / "server/ready.sh" if (kit / "server/ready.sh").exists() else kit / "ready.sh", stage / "server/ready.sh")
    (stage / "release.json").write_text(json.dumps(inventory(stage), indent=2) + "\n")
    stage.rename(dest)
