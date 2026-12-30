"""Offline, disposable registry and CLI smoke tests. Never writes to a real registry."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import zipfile

frog, work = Path(sys.argv[1]), Path(sys.argv[2])
work.mkdir()
os.chdir(work)
os.environ.update(FROG_REGISTRY=str(work / "registry"), FROG_HOME=str(work / "profile"))
errors = []


def expect(ok, label):
    print("ok" if ok else "FAIL", label, flush=True)
    if not ok:
        errors.append(label)


def run(*words, here=work, data=None, fail=False, contains=None):
    cmd = [str(frog), *words]
    r = subprocess.run(cmd, input=data or "", text=True, capture_output=True, cwd=here, timeout=60)
    print(f"$ {' '.join(cmd)} [{r.returncode}]\n{(r.stdout + r.stderr)[:600]}")
    expect((r.returncode == 0 if not fail else r.returncode in (1, 2, 64)) and
           (contains is None or contains in r.stdout + r.stderr), " ".join(words))
    return r.stdout


def project(name, body=""):
    return ('project ' + name + ' {\n    version = "1.0.0"\n    froglet = "0.1"\n'
            '    license = "MIT"\n    description = "Offline fixture"\n    include std\n' + body + '\n}\n')


def package(name, filename, content, body="", caps=()):
    folder = Path("registry/packages") / name
    folder.mkdir(parents=True)
    path = folder / "1.0.0.zip"
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("project.pad", project(name, body))
        z.writestr(filename, content)
    row = dict(version="1.0.0", description="Offline fixture", license="MIT", publisher="demo",
               integrity="sha256:" + hashlib.sha256(path.read_bytes()).hexdigest(),
               size=path.stat().st_size, dependencies={}, capabilities=list(caps))
    (folder / "index.json").write_text(json.dumps(dict(name=name, versions=[row])))
    return path


def dependencies():
    lib = Path("lib")
    lib.mkdir()
    (lib / "project.pad").write_text(project("demo.math"))
    source = "export fun answer(): Int { return 42; }\n"
    (lib / "math.flet").write_text(source)
    pkg = package("demo.math", "math.flet", source)
    for name, spec in [("local", '{ path = "../lib" }'), ("remote", '= "^1.0.0"')]:
        app = Path(name)
        app.mkdir()
        (app / "project.pad").write_text(project("demo.app", "    dependencies { demo.math " + spec + " }"))
        (app / "main.flet").write_text("import demo.math.{answer};\nprint(answer());\n")
        if name == "remote":
            run("info", "demo.math", "--json", here=app, contains="1.0.0")
            run("info", "demo.missing", here=app, fail=True)
            run("search", "demo.math", here=app, contains="demo.math")
        run("install", here=app)
        lock = app / "frog.lock"
        value = json.loads(lock.read_text())
        record = value["packages"]["demo.math"]
        expect(record["version"] == "1.0.0" and
               (record.get("path") == "../lib" if name == "local" else
                record.get("integrity") == "sha256:" + hashlib.sha256(pkg.read_bytes()).hexdigest()), name + " lock")
        run("install", "--frozen", here=app)
        run("check", "--no-fix", "main.flet", here=app)
        run("run", "main.flet", here=app, contains="42")
    pkg.write_bytes(pkg.read_bytes() + b"changed")
    bad = Path("bad")
    bad.mkdir()
    (bad / "project.pad").write_bytes((app / "project.pad").read_bytes())
    run("install", here=bad, fail=True)
    expect(not (bad / "frog.lock").exists(), "no lock for bad integrity")


def tools():
    body = '    commands { sample { function = main, description = "Run a sample" } }'
    main = 'export fun main(args: List<String>): Int { print("tool-ok"); return 0; }\n'
    package("demo.sample", "sample.flet", main, body)
    package("demo.restricted", "restricted.flet", main, body + "\n    capabilities ffi", ["ffi"])
    # macOS installs /usr/bin/sample. Verify the collision and use a distinct name on every host.
    if shutil.which("sample"):
        run("tools", "install", "demo.sample", "--yes", fail=True, contains="--as sample=")
    alias = ["--as", "sample=demo-sample-cli"]
    run("tools", "install", "demo.restricted", *alias, fail=True, contains="--allow-capability ffi")
    # Invoke by name, as a user would. A launcher must still pin this exact binary.
    bin_dir = work / "path-bin"
    bin_dir.mkdir()
    (bin_dir / "frog").symlink_to(frog)
    env = dict(os.environ, PATH=str(bin_dir) + os.pathsep + os.environ["PATH"])
    install = subprocess.run(["frog", "tools", "install", "demo.sample", *alias, "--yes"],
                             env=env, text=True, capture_output=True, timeout=60)
    print(install.stdout, install.stderr)
    expect(install.returncode == 0 and "demo.sample" in install.stdout + install.stderr, "install tool through PATH")
    launcher = work / "profile/bin/demo-sample-cli"
    expect(launcher.is_file() and str(frog.resolve()) in launcher.read_text(), "launcher pins selected compiler")
    run("x", "--list", contains="demo-sample-cli")
    run("x", "demo-sample-cli", contains="tool-ok")
    run("tools", "uninstall", "demo.sample")
    run("x", "demo-sample-cli", fail=True)


def mcp():
    requests = [("initialize", dict(protocolVersion="2025-06-18", capabilities={}, clientInfo=dict(name="check", version="1"))),
                ("notifications/initialized", {}), ("tools/list", {}),
                ("tools/call", dict(name="frog_explain", arguments=dict(code="FLET1202"))),
                ("tools/call", dict(name="frog_verify_snippet", arguments=dict(source="print(42);")))]
    data = "".join(json.dumps(dict(jsonrpc="2.0", method=m, params=p, **({} if i == 1 else {"id": i}))) + "\n"
                   for i, (m, p) in enumerate(requests))
    out = run("mcp", data=data)
    Path("mcp.jsonl").write_text(out)
    replies = {r["id"]: r["result"] for r in map(json.loads, out.splitlines()) if "result" in r}
    names = {t["name"] for t in replies[2]["tools"]}
    print(sorted(names))
    expect(set("frog_explain frog_fix frog_check frog_definition frog_references frog_hover frog_test frog_verify_snippet".split()) <= names, "MCP catalog")
    for i, text in [(3, "FLET1202"), (4, "42")]:
        expect(not replies[i].get("isError") and text in json.dumps(replies[i]), "MCP response " + text)


def protocols():
    for server in ("lsp", "debug"):
        if server == "lsp":
            messages = [dict(jsonrpc="2.0", id=1, method="initialize", params=dict(capabilities={})),
                        dict(jsonrpc="2.0", method="initialized", params={}),
                        dict(jsonrpc="2.0", id=2, method="shutdown"), dict(jsonrpc="2.0", method="exit")]
        else:
            messages = [dict(seq=i, type="request", command=c, arguments={}) for i, c in enumerate(("initialize", "disconnect"), 1)]
        parts = [json.dumps(m) for m in messages]
        data = "".join(f"Content-Length: {len(t)}\r\n\r\n{t}" for t in parts)
        output = run(server, data=data)
        Path(server + ".log").write_text(output)
        expect(all(x in output for x in (["capabilities", "textDocumentSync", "hoverProvider"] if server == "lsp"
                                        else ["initialize", "success", "disconnect"])), server + " protocol")


def publish():
    def inventory():
        return {str(p): hashlib.sha256(p.read_bytes()).hexdigest() if p.is_file() else None
                for p in Path("registry").rglob("*")}
    before = inventory()
    out = run("publish", "--dry-run", "--no-sign", here=Path("lib"), contains="Dry run. Nothing published.")
    expect("Packed demo.math 1.0.0" in out and "sha256:" in out, "archive identity and digest")
    expect(before == inventory(), "dry run left registry unchanged")
    run("registry", "token", "list", "--root", str(work / "empty-registry"), contains="No tokens.")
    run("extension", "list", contains="No extensions installed.")


for test in (dependencies, tools, mcp, protocols, publish):
    try:
        test()
    except Exception as exc:
        expect(False, f"{test.__name__} {exc}")
print("Failed checks:", errors)
sys.exit(bool(errors))
