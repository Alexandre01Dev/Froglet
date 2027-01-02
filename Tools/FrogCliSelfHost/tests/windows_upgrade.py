"""python windows_upgrade.py <native frog.exe> [--online]. Never changes the user's PATH."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import winreg

given = Path(sys.argv[1]).resolve()
version = subprocess.check_output([given, "--version"], text=True).strip()


def user_path():
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, "Environment") as key:
        try:
            return winreg.QueryValueEx(key, "Path")
        except FileNotFoundError:
            return None


initial_path = user_path()
with tempfile.TemporaryDirectory(prefix="up é ") as tmp:
    home = Path(tmp)
    root = home/".frog"/"native"
    env = dict(os.environ, HOME=str(home/"unrelated"), USERPROFILE=str(home), TEMP=tmp, TMP=tmp,
               FROG_NO_MODIFY_PATH="1", NO_COLOR="1")
    env.pop("FROG_REPO_ROOT", None)

    def put(letter, day, executable=False):
        revision = letter*40
        folder = root/(revision+"-win-x64-"+letter*32)
        binary = folder/"bin"/"frog.exe"
        binary.parent.mkdir(parents=True)
        if executable:
            shutil.copyfile(given, binary)
        else:
            binary.touch()
        for file in ("native/froglet-rt.c", "llvm/fletllvm-full-rt.c"):
            path = folder/"runtime"/file
            path.parent.mkdir(parents=True)
            path.touch()
        info = folder/"VERSION"
        info.write_text(f"{version}\n{revision}\nwin-x64\n")
        moment = time.time() - day*86400
        os.utime(info, (moment, moment))
        return binary

    def check(binary, flags, expected, code=0):
        result = subprocess.run([binary, "upgrade", *flags.split()], env=env, cwd=home, timeout=300,
                                capture_output=True, encoding="utf-8", errors="replace")
        output = result.stdout + result.stderr
        assert result.returncode == code and expected in output, (flags, result.returncode, output)
        assert not list(root.glob("frog-*")) and not list(home.glob("frog-*"))
        assert initial_path == user_path()
        print("PASS", flags or "upgrade", output.strip()[:190], flush=True)

    check(given, "--clean", "Windows installer", 1)
    check(given, "--check --clean", "Choose one", 64)
    old = put("a", 4)
    previous = put("b", 3, True)
    active = put("c", 2, True)
    newer = put("d", 1)
    unrelated = root/"another-project"
    unrelated.mkdir()
    (unrelated/"VERSION").write_text(f"{version}\n{'e'*40}\nwin-x64\n")
    check(active, "--back", str(previous))
    (previous.parent.parent/"runtime/native/froglet-rt.c").unlink()
    check(active, "--back", "stays", 1)
    (previous.parent.parent/"runtime/native/froglet-rt.c").touch()
    check(active, "--clean", "removed")
    assert not old.exists() and previous.exists() and active.exists() and newer.exists() and unrelated.exists()
    check(active, "--clean", "Nothing older")
    check(previous, "--back", "No older", 1)
    if "--online" in sys.argv:
        saved = set(root.iterdir())
        check(active, "--check", "Another frog")
        assert saved == set(root.iterdir())
        check(active, "", "PATH unchanged")
        added, = set(root.iterdir()) - saved
        info = (added/"VERSION").read_text().splitlines()
        assert added.name.startswith(info[1]+"-win-x64-") and info[2] == "win-x64"
        assert subprocess.check_output([added/"bin"/"frog.exe", "--version"], text=True).strip() == info[0]
        check(active, "", str(added))
        assert set(root.iterdir()) == saved | {added}
        # Simulate the corrected CLI running at the published revision.
        shutil.copyfile(given, added/"bin"/"frog.exe")
        check(added/"bin"/"frog.exe", "--check", "is the newest")
        check(added/"bin"/"frog.exe", "", "is the newest")
        assert set(root.iterdir()) == saved | {added}
