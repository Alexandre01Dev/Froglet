"""Run with python github_add.py <native frog>. Git rewrites only the fixture URL to a local repository."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile

frog = Path(sys.argv[1]).resolve()
with tempfile.TemporaryDirectory(prefix="frog github é ") as tmp:
    root = Path(tmp)
    repo = root/"origin"
    repo.mkdir()
    client = root/"client"
    client.mkdir()
    env = dict(os.environ, GIT_CONFIG_GLOBAL=str(root/"config"), GIT_CONFIG_NOSYSTEM="1",
               GIT_TERMINAL_PROMPT="0", GIT_ALLOW_PROTOCOL="file", FROG_HOME=str(root/"home"))

    def git(*args):
        return subprocess.check_output(["git", *args], env=env, cwd=repo, text=True).strip()

    def run(*args, expected=0, contains=""):
        result = subprocess.run([frog, *args], env=env, cwd=client, stdin=subprocess.DEVNULL,
                                capture_output=True, timeout=100, encoding="utf-8", errors="replace")
        output = result.stdout + result.stderr
        assert result.returncode == expected and contains in output, (args, result.returncode, output)
        print("PASS", *args, flush=True)

    git("init", "--quiet")
    git("config", "--global", f"url.{repo.as_uri()}.insteadOf", "https://github.com/demo/Lib.git")
    git("config", "uploadpack.allowFilter", "true")
    for name in ("lib", "lib.router", "lib.extra"):
        folder = repo/"packages"/name
        folder.mkdir(parents=True)
        extra = "    capabilities net\n" if name == "lib" else ""
        if name == "lib.extra":
            extra = '    dependencies { lib.router { path = "../lib.router" } }\n'
        (folder/"project.pad").write_text(f'project {name} {{\n    version = "1.0.0"\n{extra}}}\n')
        (folder/"library.flet").write_text("export fun example(): Int { return 7; }\n")
    git("add", "packages")
    git("-c", "user.name=Test", "-c", "user.email=test@example.org", "commit", "-qm", "Fixture")
    git("tag", "v1")
    commit = git("rev-parse", "HEAD")
    pad = client/"project.pad"
    lock = client/"frog.lock"
    initial = "project sample {\n    // keep this comment\n    include std\n}\n"
    pad.write_text(initial)
    spec = "github:demo/Lib"
    for bad in ("github:owner", "github:demo//Lib", spec+"/../lib", spec+"@-option", spec+"@main@tag"):
        run("add", bad, expected=64, contains="github:owner/repo")
    run("add", spec, "--offline", expected=1, contains="network")
    run("add", spec, expected=1, contains="--allow-capability net")
    run("add", spec+"/packages/lib.extra", expected=1, contains="local folders")
    assert pad.read_text() == initial and not lock.exists()
    assert not list((client/"vendor").glob("*"))
    run("add", spec, "--allow-capability", "net", contains=commit)
    run("add", spec+"/packages/lib.router@v1", contains=commit)
    run("add", spec+"@"+commit, contains="already refers")
    assert "// keep this comment" in pad.read_text()
    for name in ("lib", "lib.router"):
        path = f"vendor/{name}-{commit}"
        assert path in pad.read_text() and path in lock.read_text()
        assert (client/path/"library.flet").is_file() and not (client/path/".git").exists()
    run("install", "--offline", "--frozen")
    assert not list(client.glob("frog-*")) and not list(client.glob("install.*"))
