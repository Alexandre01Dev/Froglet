"""Black-box registry, migration and tool contracts. No personal profile or public registry.
Run with python3 -I registry_cli.py /absolute/native/frog [--reference /absolute/csharp/frog]
[--unbound /absolute/path/to/Unbound-Frog/registry]. The optional kit executes reviewed native code.
"""
import argparse
import hashlib
import json
import os
import plistlib
import xml.etree.ElementTree as ET
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[4]
MANIFEST = '''project demo.app {
    version = "1.0.0"
    froglet = "0.1"
    license = "MIT"
    include std
}
'''
MATH = 'export fun add(a: Int, b: Int): Int { return a + b; }\n'
GREETER = '''export fun main(args: List<String>): Int {
    print("Hello " + args.join(" "));
    return 0;
}
'''


def package(registry, tool=False):
    name = "demo.greeter" if tool else "demo.math"
    directory = registry / "packages" / name
    directory.mkdir(parents=True)
    records = []
    for version in (["1.0.0"] if tool else ["1.0.0", "1.1.0"]):
        pad = MANIFEST.replace("demo.app", name).replace("1.0.0", version)
        if tool:
            pad = pad[:-2] + '    commands {\n        greet { function = main, description = "Print a greeting" }\n    }\n}\n'
        path = directory / (version + ".zip")
        with zipfile.ZipFile(path, "w") as archive:
            for file, text in [("project.pad", pad), ("greeter.flet" if tool else "math.flet", GREETER if tool else MATH)]:
                archive.writestr(zipfile.ZipInfo(file), text)
        item = dict(version=version, dependencies={}, description="Local example", froglet="0.1", license="MIT",
                    integrity="sha256:" + hashlib.sha256(path.read_bytes()).hexdigest(), size=path.stat().st_size)
        if tool:
            item["commands"] = [dict(name="greet", description="Print a greeting")]
        records.append(item)
    (directory / "index.json").write_text(json.dumps(dict(name=name, versions=records)))
    return directory


def contracts(binary, label, base, unbound, report, groups):
    registry = base / "registry"
    app = base / "app"
    outside = base / "outside"
    home = base / "home"
    for folder in [app, outside, home / ".frog", base / "tmp", base / "bin"]:
        folder.mkdir(parents=True)
    (base / "bin" / "frog").symlink_to(binary)
    env = {k: os.environ[k] for k in ("PATH", "LANG", "SDKROOT", "DEVELOPER_DIR", "DOTNET_ROOT") if k in os.environ}
    env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / ".frog"), FROG_REGISTRY=str(registry),
               TMPDIR=str(base / "tmp"), FROG_REPO_ROOT=str(ROOT), FROG_JOBS="4", FROG=str(binary), NO_COLOR="1",
               FROG_TRACY_DIR=str(base / "no-tracy"), DOTNET_CLI_HOME=str(home), DOTNET_CLI_TELEMETRY_OPTOUT="1", PATH=str(base / "bin") + os.pathsep + env["PATH"])
    pad = app / "project.pad"
    pad.write_text(MANIFEST)
    library = package(registry)
    package(registry, True)

    def cli(*args, cwd=outside, expect=0):
        proc = subprocess.run([binary, *args], env=env, cwd=cwd, input="", text=True, capture_output=True, timeout=90)
        record = dict(engine=label, case=list(args), folder=cwd.name, code=proc.returncode,
                      stdout=proc.stdout, stderr=proc.stderr)
        print(json.dumps(record, ensure_ascii=False).replace(str(base), "<test>"), flush=True)
        if proc.returncode != expect:
            raise AssertionError(f"{label} {args} expected {expect}, got {proc.returncode}: {proc.stderr[:500]}")
        return proc.stdout if not expect else proc.stdout + proc.stderr

    identity = cli("--version")
    # Captured --version is the native installer's single-line identity.
    release = (ROOT / "Tools/FrogCliSelfHost/src/Cli/Said.flet").read_text(encoding="utf-8")
    match = re.search(r'export fun frogRelease\(\): String\s*\{\s*return "([^"]+)";', release)
    if not match:
        raise SystemExit("Cannot read the native release from Said.flet")
    native = f"frog {match.group(1)} (native Froglet, zero .NET)\n"
    if (label == "native" and identity != native) or (label == "reference" and "native Froglet" in identity):
        raise SystemExit(f"Wrong executable for {label}: {identity!r}")

    def bytecode():
        program = base / "bytecode"
        program.mkdir()
        (program / "project.pad").write_text(MANIFEST)
        marker = b"private source marker"
        (program / "main.flet").write_bytes(b"// " + marker + b"\n" + MATH.encode() + b"print(add(6, 7));\n")
        for stripped in (False, True):
            output = program / ("compact.fletbc" if stripped else "full.fletbc")
            cli("build", "--bytecode", "main.flet", "-o", output.name, *(["--strip"] if stripped else []), cwd=program)
            data = output.read_bytes()
            assert data.startswith(b"FLBC") and str(program).encode() not in data
            assert (marker in data) == (not stripped)
            assert int.from_bytes(data[8:12], "little") == (0 if stripped else 3)
            assert json.loads(cli("tier", output.name, "--json", cwd=program))["abi"] == 2

    def systems():
        project = base / "systems"
        project.mkdir()
        (project / "project.pad").write_text((ROOT / "Examples/FrogletPlatforms/project.pad").read_text())
        output = project / ".frog/build"
        for target in ("ios", "macos", "linux", "windows", "android", "web"):
            cli("build", "--target", target, "--print-native-files", cwd=project)
            assert (output / target).is_dir()
        ios = plistlib.loads((output / "ios/Info.plist").read_bytes())
        assert ios["CFBundleIdentifier"] == "dev.froglet.platformtour"
        assert ios["NSLocationWhenInUseUsageDescription"] == "Shows the weather where you are."
        assert plistlib.loads((output / "macos/App.entitlements").read_bytes())["com.apple.security.personal-information.location"]
        android = ET.parse(output / "android/AndroidManifest.xml").getroot()
        permissions = {item.attrib["{http://schemas.android.com/apk/res/android}name"] for item in android.findall("uses-permission")}
        assert permissions == {"android.permission.ACCESS_COARSE_LOCATION", "android.permission.ACCESS_FINE_LOCATION"}
        assert "Exec=platform_tour" in (output / "linux/dev.froglet.platformtour.desktop").read_text()
        assert ET.parse(output / "windows/app.manifest").getroot().tag.endswith("assembly")
        assert "FLET4214" in cli("build", "--target", "ios", "--print-native-files", cwd=app, expect=1)

    def info():
        for cwd in (app, outside):
            for cmd in ("info", "show"):
                raw = cli(cmd, "demo.math", cwd=cwd)
                assert "demo.math" in raw and "1.1.0" in raw
                data = json.loads(cli(cmd, "demo.math", "--json", cwd=cwd))
                assert (data["name"], data["latest"], data["kind"]) == ("demo.math", "1.1.0", "library")
                assert [v["version"] for v in data["versions"]] == ["1.1.0", "1.0.0"]
                assert "std.json" in cli(cmd, "std.json", cwd=cwd)
                bundled = json.loads(cli(cmd, "std.json", "--json", cwd=cwd))
                assert bundled["kind"] == "bundled" and bundled["name"] == "std.json"
                for tail in ([], ["--json"]):
                    assert "demo.missing" in cli(cmd, "demo.missing", *tail, expect=1, cwd=cwd)
        hits = json.loads(cli("search", "demo.math", "--kind", "libraries", "--json"))
        assert [x["name"] for x in hits["results"]] == ["demo.math"]

    def install():
        pad.write_text(MANIFEST[:-2] + '    dependencies {\n        demo.math = "^1.0"\n    }\n}\n')
        cli("install", cwd=app)
        lock = app / "frog.lock"
        content = lock.read_bytes()
        assert json.loads(content)["packages"]["demo.math"]["version"] == "1.1.0"
        assert (app / ".frog/packages/demo.math/math.flet").read_text() == MATH
        cli("i", "--frozen", cwd=app)
        assert lock.read_bytes() == content
        assert "demo.math" in cli("ls", cwd=app)
        cli("up", "demo.math", cwd=app)
        cli("rm", "demo.math", cwd=app)
        assert "demo.math" not in pad.read_text() and "demo.math" not in json.loads(lock.read_bytes())["packages"]
        cli("add", "demo.math@1.0.0", cwd=app)
        assert "demo.math" in pad.read_text() and json.loads(lock.read_bytes())["packages"]["demo.math"]["version"] == "1.0.0"
        cli("remove", "demo.math", cwd=app)
        assert "demo.math" not in pad.read_text()

    def corrupt():
        # Separate project, registry and package name to avoid an already populated content cache.
        broken = base / "bad"
        broken.mkdir()
        (broken / "project.pad").write_text(MANIFEST[:-2] + '    dependencies { demo.bad = "1.0.0" }\n}\n')
        folder = registry / "packages/demo.bad"
        folder.mkdir()
        row = dict(version="1.0.0", integrity="sha256:" + "1" * 64, dependencies={})
        (folder / "index.json").write_text(json.dumps(dict(name="demo.bad", versions=[row])))
        (folder / "1.0.0.zip").write_bytes((library / "1.0.0.zip").read_bytes())
        cli("install", cwd=broken, expect=1)
        assert not (broken / "frog.lock").exists() and not (broken / ".frog/packages/demo.bad").exists()

    def migrate():
        old = base / "old"
        old.mkdir()
        path = old / "project.pad"
        initial = "name demo.app\nversion 1.0.0\ninclude std\n"
        path.write_text(initial)
        cli("migrate", "--check", cwd=old, expect=1)
        assert path.read_text() == initial
        cli("migrate", cwd=old)
        assert "project demo.app" in path.read_text() and "include std" in path.read_text()
        cli("migrate", "--check", cwd=old)

    def moved():
        source = base / "moved"
        source.mkdir()
        alias = registry / "packages" / "math"
        alias.mkdir()
        (alias / "index.json").write_text(json.dumps(dict(name="math", movedTo="demo.math", versions=[])))
        path = source / "project.pad"
        initial = 'project demo.client {\n    include std\n    dependencies { math = "^1.0" }\n}\n'
        path.write_text(initial)
        imports = 'import math.{add};\nprint("math");\n'
        (source / "main.flet").write_text(imports)
        (source / "guide.md").write_text("import math;\n~~~froglet\ninclude math;\n~~~\n")
        child = source / "nested"
        child.mkdir()
        (child / "project.pad").write_text(MANIFEST)
        (child / "main.flet").write_text(imports)
        cli("migrate", "--offline", "--check", cwd=source)
        cli("migrate", "--check", cwd=source, expect=1)
        assert path.read_text() == initial and (source / "main.flet").read_text() == imports
        cli("migrate", "--no-install", cwd=source)
        assert not (source / "frog.lock").exists()
        assert 'demo.math = "^1.0"' in path.read_text()
        assert (source / "main.flet").read_text() == imports.replace("import math", "import demo.math")
        assert (source / "guide.md").read_text() == "import math;\n~~~froglet\ninclude demo.math;\n~~~\n"
        assert (child / "main.flet").read_text() == imports
        path.write_text(initial)
        cli("migrate", cwd=source)
        assert json.loads((source / "frog.lock").read_text())["packages"]["demo.math"]["version"] == "1.1.0"
        cli("up", "demo.math@1.0.0", cwd=source)
        assert json.loads((source / "frog.lock").read_text())["packages"]["demo.math"]["version"] == "1.0.0"

    def vm():
        (app / "main.flet").write_text('fun add(a: Int, b: Int): Int { return a + b; }\nprint(add(6, 7));\n')
        assert cli("run", "--vm", "main.flet", cwd=app).strip() == "13"
        assert "FLET5001" in cli("run", "--vm", "--max-instructions=1", "main.flet", cwd=app, expect=2)
        cli("run", "--vm", "--native", "main.flet", cwd=app, expect=64)
        cli("run", "--vm", "--max-instructions", "0", "main.flet", cwd=app, expect=64)

    def renamed():
        initial = ["tool", "install", "demo.greeter", "--yes", "--registry", str(registry), "--as"]
        cli(*initial, "greet=echo", expect=1)
        assert not entries()
        cli(*initial, "greet=hello-frog")
        assert entries()[0]["commands"] == ["hello-frog"]
        assert "Hello reader" in cli("x", "hello-frog", "reader")
        assert "Hello caller" in cli("tool", "exec", "demo.greeter", "greet", "--", "caller")
        cli("tool", "up", "greeter")
        assert entries()[0]["commands"] == ["hello-frog"]
        cli("tool", "rm", "hello-frog")
        assert not entries()

    def entries():
        return json.loads(cli("tools", "list", "--json"))["tools"]

    def greet():
        cli("tool", "install", "demo.greeter", "--yes", "--registry", str(registry))
        assert any(t["package"] == "demo.greeter" and "greet" in t["commands"] for t in entries())
        assert "Hello reader --json" in cli("x", "greet", "reader", "--json")
        assert "Hello again" in cli("tool", "exec", "demo.greeter", "greet", "--", "again")
        cli("tools", "uninstall", "demo.greeter")
        assert not entries()
        cli("x", "greet", expect=1)

    def shims():
        work = base / "shims"
        work.mkdir()
        (work / "project.pad").write_text('project demo.client {\n    include std\n    tools { demo.greeter = "1.0.0" }\n}\n')
        cli("tool", "install", "demo.greeter", "--yes", "--registry", str(registry))
        which = ("tool", "which", "greet", "--json")
        uninstall = ("tool", "uninstall", "--shim", "greet")
        cli(*uninstall, expect=1)
        assert json.loads(cli(*which))["runs"] == "installed"
        cli("install", "--registry", str(registry), "--yes", cwd=work)
        row = json.loads(cli(*which, cwd=work))
        assert row["runs"] == "project" and row["tool"] == "demo.greeter" and row["version"] == "1.0.0"
        assert "greet" in json.loads(cli("tools", "list", "--json"))["projectCommands"]
        cli(*uninstall)
        assert "greet" not in json.loads(cli("tool", "list", "--json"))["projectCommands"]
        assert json.loads(cli(*which))["runs"] == "installed"
        assert (home / ".frog/bin/greet").is_file()
        cli("tools", "rm", "demo.greeter")
        assert not (home / ".frog/bin/greet").exists()
        assert json.loads(cli(*which, expect=1))["runs"] == "nothing"
        (work / "project.pad").write_text('project demo.client {\n    include std\n    tools { demo.greeter = "^1.0" }\n}\n')
        cli("install", "--registry", str(registry), "--yes", cwd=work)
        assert (home / ".frog/bin/greet").is_file()
        assert "Hello project" in cli("tool", "shim", "greet", "--", "project", cwd=work)
        work.rename(base / "moved-project")
        cli("tool", "relink", "--prune")
        assert not (home / ".frog/bin/greet").exists()
        assert "greet" not in json.loads(cli("tool", "list", "--json"))["projectCommands"]

    def compatibility():
        project = base / "compatibility"
        project.mkdir()
        (project / "project.pad").write_text(MANIFEST)
        (project / "main.flet").write_text("print(13);\n")
        # Test the historical no-index fallback even when the binary has its own catalog.
        env["FROG_AI_HOME"] = str(base / "absent-catalog")
        try:
            cli("doc", "List", cwd=project)
            assert (project / ".frog/doc/frogdoc.json").is_file()
        finally:
            del env["FROG_AI_HOME"]
        assert "demo.math" == json.loads(cli("show", "demo.math", "--json", cwd=project))["name"]
        cli("info", "demo.missing", "--json", expect=1)
        cli("diagnose", "--invoke", "sample", cwd=project, expect=64)
        cli("diagnose", "--vm", cwd=project, expect=64)
        assert cli("run", "--vm", "main.flet", cwd=project).strip() == "13"

    def kit():
        args = ["tools", "install", "unbound", "--registry", str(unbound), "--allow-capability", "ffi"]
        cli(*args, expect=1)
        assert not any(t["package"] == "frogengine.unbound" for t in entries())
        cli(*args, "--allow-native-tool", "frogengine.unbound")
        assert any(t["package"] == "frogengine.unbound" and "unbound" in t["commands"] for t in entries())
        output = cli("x", "unbound", "test")
        assert re.search(r"\bpass [1-9]\d*", output) and re.search(r"\bfail 0\b", output)
        cli("tool", "uninstall", "frogengine.unbound")
        assert not any(t["package"] == "frogengine.unbound" for t in entries())

    for test in [info, install, corrupt, migrate, moved, vm, bytecode, systems, greet, renamed, shims, compatibility] + ([kit] if unbound else []):
        if groups and test.__name__ not in groups:
            continue
        try:
            test()
            report[label, test.__name__] = "PASS"
        except (AssertionError, KeyError, ValueError, OSError, subprocess.TimeoutExpired) as exc:
            report[label, test.__name__] = "FAIL " + repr(exc)
        print(json.dumps(dict(engine=label, contract=test.__name__, result=report[label, test.__name__])), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("native", type=Path)
    parser.add_argument("--reference", type=Path)
    parser.add_argument("--unbound", type=Path)
    parser.add_argument("--group", action="append", choices="info install corrupt migrate moved vm bytecode systems greet renamed shims compatibility kit".split())
    options = parser.parse_args()
    if options.group and "kit" in options.group and not options.unbound:
        parser.error("--group kit requires --unbound")
    outcomes = {}
    if not __debug__:
        parser.error("Tests require assertions.")
    if options.reference and options.native.samefile(options.reference):
        parser.error("The reference and native executables must differ.")
    for engine, exe in [("native", options.native), ("reference", options.reference)]:
        if exe:
            with tempfile.TemporaryDirectory(prefix="frog-parity-") as scratch:
                contracts(exe.resolve(strict=True), engine, Path(scratch),
                          options.unbound.resolve(strict=True) if options.unbound else None, outcomes, options.group)
    raise SystemExit(any(value != "PASS" for value in outcomes.values()))
