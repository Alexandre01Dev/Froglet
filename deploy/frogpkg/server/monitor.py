"""Run the single-server kit's local report and check space. Never record child output."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from datetime import datetime, timezone


def status(release, minimum_kib):
    result = {"utc": datetime.now(timezone.utc).isoformat(), "passed": False}
    try:
        if minimum_kib <= 0:
            raise ValueError("A positive disk reserve is required")
        root = Path(release).resolve(strict=True)
        state = root.parent / "frogpkg-state"
        result["free_kib"] = shutil.disk_usage(state).free // 1024
        result["space_ok"] = result["free_kib"] >= minimum_kib
        child = subprocess.run([str(root / "frogpkg"), "report"], cwd=root, stdout=subprocess.PIPE,
                               stdin=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=300)
        report = json.loads(child.stdout)
        checks = report["checks"]
        copy = report["snapshot"]
        result["release_ok"] = bool(checks) and all(ok is True for ok in checks.values())
        age = copy.get("age_seconds")
        result["snapshot_ok"] = (all(copy.get(key) is True for key in ("available", "verified", "recent"))
                                 and type(age) is int and 0 <= age <= 26 * 3600)
        if type(age) is int:
            result["age_seconds"] = age
        result["passed"] = (child.returncode == 0 and report["passed"] is True
                            and report["scope"] == "release_compose_latest_snapshot"
                            and result["release_ok"] and result["snapshot_ok"] and result["space_ok"])
    except (OSError, ValueError, TypeError, KeyError, AttributeError, subprocess.SubprocessError) as error:
        result["error"] = type(error).__name__
    return result


def save(path, result):
    path = Path(path)
    with tempfile.NamedTemporaryFile(mode="w", dir=path.parent, delete=False) as report:
        temp = Path(report.name)
        try:
            json.dump(result, report, sort_keys=True)
            report.write("\n")
            report.flush()
            os.fsync(report.fileno())
            report.close()
            os.replace(temp, path)
        finally:
            temp.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("release", type=Path)
    parser.add_argument("report", type=Path, help="Dedicated JSON output in a private monitoring directory")
    parser.add_argument("--minimum-kib", type=int, required=True)
    args = parser.parse_args()
    if args.minimum_kib < 1:
        parser.error("--minimum-kib must be positive")
    result = status(args.release, args.minimum_kib)
    save(args.report, result)
    raise SystemExit(0 if result["passed"] else 1)
