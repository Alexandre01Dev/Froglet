#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/ManifestSnapshot.sh <native frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import os, pathlib, shutil, subprocess, sys, tempfile, threading

frog, work, root = (pathlib.Path(arg).resolve() for arg in sys.argv[1:])
base = pathlib.Path(tempfile.mkdtemp(dir=work))
home = base / "home"
home.mkdir()
cli = root / "Tools/FrogCliSelfHost"

def invoke(folder, *args, success=True):
    env = dict(os.environ, HOME=str(home), USERPROFILE=str(home), FROG_REPO_ROOT=str(root),
               FROG_CWD=str(folder), PWD=str(folder), FROG_PAD_ROOT=str(folder))
    result = subprocess.run([frog, *args], cwd=folder, env=env, text=True, capture_output=True, timeout=45)
    assert (result.returncode == 0) == success, result
    return result

# Assemble just the five host modules the in-process probe needs.
probe = base / "probe"
host = probe / "Host"
host.mkdir(parents=True)
for name in ["Files", "InputLog", "FileSystem", "Chars", "UnicodeTables"]:
    src = cli / "src/Host" if name in ("Files", "InputLog", "FileSystem") else root / "Tools/FletSelfHost/Host"
    shutil.copy(src / (name + ".flet"), host)
shutil.copy(cli / "src/project.pad", probe)
shutil.copy(cli / "tests/manifest_snapshot.flet", probe / "probe.flet")
print(invoke(probe, "run", "probe.flet").stdout.strip())

if not hasattr(os, "mkfifo"):
    print("skip POSIX single-read checks: no named pipes")
    sys.exit(0)

# A read through this link would wait for a writer. Both ends are synthetic.
refused = base / "refused"
refused.mkdir()
os.mkfifo(base / "unopened")
(refused / "alias.cfg").symlink_to("../unopened")
(refused / "large.cfg").write_text("x" * 65537)
link = 'include "alias.cfg" using interop.ini as data'
for body, reason in [
    (link + ' extra', "Unexpected"),
    (link + '\nimport "../invalid" using interop.ini as other', "relative input path"),
    ('include "large.cfg" using interop.ini as big\n' + link, "65536"),
    ('const bad = unknown\n' + link, "Unknown manifest binding"),
]:
    (refused / "project.pad").write_text("project demo {\n" + body + "\n}\n")
    result = invoke(refused, "check", "--no-fix", "--no-cache", success=False)
    assert "FLET1522" in result.stderr and reason in result.stderr, result
print("ok   rejected manifests skip unnecessary reads through a link")

def deliver(path, text):
    # Opening the writer waits for the first reader. Replace the path while that reader
    # still holds the pipe, before giving it any bytes. Every subsequent open gets invalid text.
    with path.open("w") as stream:
        replacement = path.with_suffix(".invalid")
        replacement.write_text("invalid")
        replacement.replace(path)
        stream.write(text)

for args in [("check", "--no-fix"), ("build", "--bytecode", "-o", "out.fletbc"), ("run",), ("lower",)]:
    folder = base / args[0]
    folder.mkdir()
    (folder / "project.pad").write_text('''project choices {
    include std
    include "settings.json" using interop.json as paths
    import "policy.flet" as policy
    import "settings.json" using interop.json as again
    include "policy.flet" as second
    startup = if (paths.dev == again.dev) policy.entry(paths.dev) else second.entry(again.dev)
}
''')
    (folder / "dev.flet").write_text('print("development");\n')
    (folder / "release.flet").write_text('print("production");\n')
    data = folder / "settings.json"
    policy = folder / "policy.flet"
    entry = 'export fun entry(path: String): String { return path; }\n'
    os.mkfifo(data)
    os.mkfifo(policy)
    if args[0] == "check":
        # Even with a matching grant, a syntax-only edit cannot wait for either writer.
        invoke(folder, "config", "set", "version", "0.2.0")
    writers = []
    for path, text in [(data, '{"dev":"dev.flet"}'), (policy, entry)]:
        writer = threading.Thread(target=deliver, args=(path, text), daemon=True)
        writer.start()
        writers.append(writer)
    result = invoke(folder, *args)
    for writer in writers:
        writer.join(timeout=2)
        assert not writer.is_alive(), args
    if args[0] == "run":
        assert result.stdout.strip() == "development", result
    assert "FLET1522" in invoke(folder, *args, success=False).stderr, args
    data.write_text('{"dev":"release.flet"}')
    assert "FLET1522" in invoke(folder, *args, success=False).stderr, args
    policy.write_text(entry)
    result = invoke(folder, *args)
    if args[0] == "run":
        assert result.stdout.strip() == "production", result
    print("ok  ", args[0], "reads each input once and observes replacements on later invocations")

# Change the manifest while its first evaluation waits for data. The replacement
# has a runnable default entry. It must not erase a refusal or a computed startup.
def replace_manifest(path, text):
    with path.open("w") as stream:
        (path.parent / "project.pad").write_text("project changed { include std }\n")
        stream.write(text)

for args in [("run",), ("run", "explicit.flet"), ("lower", "explicit.flet")]:
    for data, reason in [('{"entry":false}', "Select a project-relative startup"),
                         ('{"entry":"explicit.flet"}', "changed during evaluation")]:
        folder = pathlib.Path(tempfile.mkdtemp(dir=base))
        (folder / "main.flet").write_text('print("fallback");\n')
        (folder / "explicit.flet").write_text('print("explicit");\n')
        (folder / "project.pad").write_text('''project choices {
    include std
    include "settings.json" using interop.json as paths
    startup = paths.entry
}
''')
        path = folder / "settings.json"
        os.mkfifo(path)
        writer = threading.Thread(target=replace_manifest, args=(path, data), daemon=True)
        writer.start()
        result = invoke(folder, *args, success=False)
        writer.join(timeout=2)
        assert not writer.is_alive() and not result.stdout, result
        assert "FLET1522" in result.stderr and reason in result.stderr, result
        assert invoke(folder, "run").stdout.strip() == "fallback"
print("ok   a replacement manifest cannot hide a failed or inconsistent startup evaluation")
PY
