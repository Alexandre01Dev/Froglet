"""Optional encrypted transfer of a verified snapshot to a dedicated restic repository."""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import snapshot

def restic(args, cwd=None):
    if not shutil.which("restic"):
        raise ValueError("Install restic first")
    for name in ("RESTIC_REPOSITORY_FILE", "RESTIC_PASSWORD_FILE"):
        path = os.environ.get(name, "")
        if not Path(path).is_absolute() or not Path(path).is_file():
            raise ValueError("Set an absolute path for " + name)
    # Pass only the operator-selected files to restic for repository and password selection.
    env = {k:v for k,v in os.environ.items() if not k.startswith("RESTIC_")
           or k in ("RESTIC_REPOSITORY_FILE", "RESTIC_PASSWORD_FILE")}
    result = subprocess.run(["restic", "--no-cache", *args], env=env, cwd=cwd,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=3600)
    if result.returncode:
        raise RuntimeError(f"restic {args[0]} failed ({result.returncode}). Check the dedicated repository privately.")
    return result.stdout

def backup(state):
    restic(["cat", "config"])
    # The source stays recoverable locally if the remote operation fails.
    saved = snapshot.snapshot(state / "data", state / "manual")
    snapshot.verify(saved)
    out = restic(["backup", "--json", "--tag", "frogpkg", "."], cwd=saved)
    for line in out.splitlines():
        event = json.loads(line)
        if event.get("message_type") == "summary":
            key = event.get("snapshot_id", "")
            if re.fullmatch("[0-9a-f]{64}", key):
                print("Restic snapshot", key)
                return key
    raise RuntimeError("Backup ID missing. Check restic snapshots before continuing.")

def recover(key, new):
    if not re.fullmatch("[0-9a-f]{64}", key):
        raise ValueError("Supply the full 64-character ID printed after backup")
    if new.exists():
        raise ValueError("Choose a new destination")
    new.parent.mkdir(exist_ok=True, parents=True, mode=0o700)
    with tempfile.TemporaryDirectory(dir=new.parent) as tmp:
        restic(["restore", key, "--verify", "--target", tmp])
        snapshot.restore(Path(tmp), new)
    print("Verified recovery", new)

if __name__ == "__main__":
    os.umask(0o077)
    try:
        if len(sys.argv) == 3 and sys.argv[1] == "backup":
            backup(Path(sys.argv[2]))
        elif len(sys.argv) == 4 and sys.argv[1] == "restore":
            recover(sys.argv[2], Path(sys.argv[3]))
        else:
            sys.exit("archive.py backup STATE | restore RESTIC_ID NEW_PATH")
    except (ValueError, RuntimeError, OSError, subprocess.TimeoutExpired) as exc:
        sys.exit(str(exc))
