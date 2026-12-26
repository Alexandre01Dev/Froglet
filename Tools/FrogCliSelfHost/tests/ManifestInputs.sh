#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/ManifestInputs.sh <native frog> <work folder>
set -euo pipefail
mkdir -p "$2"
python3 -I - "$1" "$2" <<'PY'
import os, pathlib, subprocess, sys, tempfile

frog, work = (pathlib.Path(arg).resolve() for arg in sys.argv[1:])
base = pathlib.Path(tempfile.mkdtemp(dir=work))
home = base / "home"
home.mkdir()
project = base / "project ' & $(echo marker)"
outside = base / (project.name + "-other")
inputs = project / "local files"
inputs.mkdir(parents=True)
outside.mkdir()
(project / "main.flet").write_text('print("never executed");\n')
env = dict(os.environ, HOME=str(home), USERPROFILE=str(home), PWD=str(project),
           FROG_CWD=str(project), FROG_PAD_ROOT=str(project))
data = '{"entry":"main.flet"}'
policy = 'export fun entry(name: String): String { return name; }'
read = 'import "local files/config & [1].json" using interop.json as paths'
call = 'include "local files/policy.flet" as policy'
config = inputs / "config & [1].json"
lib = inputs / "policy.flet"
config.write_text(data)
lib.write_text(policy)

def check(body, reason=None):
    (project / "project.pad").write_text("project demo {\ninclude std\n" + body + "\n}\n", encoding="utf-8")
    result = subprocess.run([frog, "check", "--no-fix", "--no-cache"], cwd=project, env=env,
                            capture_output=True, text=True, timeout=15)
    if reason is None:
        assert result.returncode == 0, result
    else:
        assert result.returncode != 0 and "FLET1522" in result.stderr and reason in result.stderr, result
    assert "never executed" not in result.stdout, result

check(read + "\n" + call + "\nstartup = policy.entry(paths.entry)")
for name in ["Con.txt", "a/nUL .json", "PRN/cfg", "com1.ini", "LPT².toml", "aux", "CONOUT$"]:
    check(f'include "{name}" using interop.ini as cfg', "relative input path")
check('import "local files/Lpt9.flet" as p', "relative input path")
(inputs / "COM10.ini").write_text("file=main.flet\n")
check('include "local files/COM10.ini" using interop.ini as cfg\nstartup = cfg.file')
print("ok   nested inputs, literal path characters and Windows device names")

# A valid text can use three UTF-8 bytes per code unit. Keep the character
# bound too, even for an ASCII file below the byte ceiling.
config.write_bytes(b'\xef\xbb\xbf' + ('{"x":"' + '界' * (65536 - 8) + '"}').encode())
check(read)
config.write_text(data.ljust(65537))
check(read, "65536")
for path, text, binding in [(config, data, read), (lib, policy, call)]:
    path.write_bytes(text.ljust(3 * 65536 + 4).encode())
    # On a filesystem tracking access times, a whole-file read would update this.
    os.utime(path, (946684800, 946684801))
    before = path.stat().st_atime_ns
    check(binding, "65536")
    if os.name == "posix":
        assert path.stat().st_atime_ns == before, path
    path.write_text(text)
print("ok   data and policy size checks and multibyte text")

(outside / "data.json").write_text(data)
(outside / "entry.flet").write_text(policy)
try:
    (inputs / "direct.json").symlink_to(outside / "data.json")
except OSError as error:
    if os.name != "nt" or error.winerror not in (5, 1314):
        raise
    print("skip links: Windows did not allow creating a symbolic link")
    sys.exit(0)
(inputs / "direct.flet").symlink_to(outside / "entry.flet")
(inputs / "other").symlink_to(os.path.relpath(outside, inputs), target_is_directory=True)
(inputs / "internal.json").symlink_to(config.name)
for name in ["direct.json", "other/data.json", "internal.json"]:
    check(f'include "local files/{name}" using interop.json as cfg\nstartup = cfg.entry', "65536")
for name in ["direct.flet", "other/entry.flet"]:
    check(f'import "local files/{name}" as p\nstartup = p.entry("main.flet")', "65536")
print("ok   direct links and linked directories, including a sibling with the project prefix")

if hasattr(os, "mkfifo"):
    # An open through either link would wait for a writer. An earlier error
    # must keep its own diagnostic even if the next input would be refused.
    os.mkfifo(outside / "pipe")
    (inputs / "pipe.flet").symlink_to(outside / "pipe")
    check('import "local files/pipe.flet" as p', "65536")
    blocked = 'include "local files/other/pipe" using interop.ini as cfg'
    check(blocked, "65536")
    check("const value = unknown\n" + blocked, "Unknown manifest binding")
    print("ok   no opening a pipe outside the grant; first failure retained")
PY
