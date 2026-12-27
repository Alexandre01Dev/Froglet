"""Check the expected release, Compose settings and recent local snapshot. Read-only."""
from datetime import datetime, timezone
from pathlib import Path
import json
import os
import re
import sys
import time
import snapshot

ROOT = Path(__file__).resolve().parent
DEPLOYED = ("server", "Caddyfile", "compose.yaml", "frogpkg", "snapshot.py", "check.py",
            "versions.json", "archive.py", "controls.py", "monitor.py", "migration.py",
            "compose.shared.yaml", "shared-entry.sh")

def inventory(root):
    paths = []
    for name in DEPLOYED:
        item = root / name
        paths.extend(sorted(p for p in item.rglob("*") if p.is_file()) if item.is_dir() else [item])
    return {f.relative_to(root).as_posix():snapshot.digest(f) for f in paths}

def validate(config, domain, run_as, state, root=ROOT):
    sv = config["services"]
    app, web, backup = (sv[name] for name in ("registry", "proxy", "backup"))
    opts = app["environment"]
    ip = web["networks"]["backend"]["ipv4_address"]
    def mount(service, target, folder, ro):
        return any(vol["target"] == target and vol["source"] == str(folder) and
                   vol.get("read_only", False) == ro for vol in service["volumes"])
    ports = sorted((str(p["published"]),str(p["target"]),p.get("protocol","tcp")) for p in web["ports"])
    production = {"FROGPKG_PUBLIC_URL":"https://" + domain + "/", "FROGPKG_PRIVATE":"0",
                  "FROGPKG_OPEN_REGISTRATION":"0", "FROGPKG_TRUSTED_PROXY":ip, "ASPNETCORE_ENVIRONMENT":"Production",
                  "FROGPKG_DB":"sqlite:/data/registry.db", "FROGPKG_BLOBS":"file:/data/blobs"}
    return {
        "release_inventory": inventory(root) == json.loads((root / "release.json").read_text()),
        "expected_services": set(sv) == {"registry", "backup", "proxy"},
        "pinned_images": all(re.search(r"@sha256:[a-f0-9]{64}$", s["image"]) for s in sv.values()),
        "public_read_invite_only": all(opts.get(key)==value for key,value in production.items()),
        "proxy_only_80_443": not app.get("ports") and not backup.get("ports") and
              ports == [('443','443','tcp'),('80','80','tcp')] and web["environment"]["DOMAIN"]==domain,
        "distinct_service_ips": ip != app["networks"]["backend"]["ipv4_address"],
        "restricted_processes": bool(re.fullmatch(r"[1-9][0-9]*:[0-9]+", run_as)) and all(
            s.get("user")==run_as and s.get("read_only") and "ALL" in s.get("cap_drop", [])
            for s in (app,backup)) and all("no-new-privileges:true" in s.get("security_opt",[]) for s in sv.values()),
        "persistent_data": mount(app, "/app", root / "server", True) and mount(app, "/data", state/"data", False),
        "backup_read_only_source": backup.get("network_mode")=="none" and mount(backup, "/data", state/"data", True)
             and mount(backup, "/backups", state/"daily", False),
        "readiness": app.get("healthcheck",{}).get("test")==["CMD","/bin/bash","/app/ready.sh"]
            and all(s["depends_on"]["registry"]["condition"]=="service_healthy" for s in (web,backup)),
        "bounded_logs": all(s["logging"]["driver"]=="local" and
            s["logging"]["options"]=={"max-file":"3","max-size":"10m"} for s in sv.values())
    }

def latest_copy(state):
    copies = sorted(p for p in (state/"daily").glob("*") if re.fullmatch(r"\d{8}T\d{6}\.\d{6}Z",p.name)
                    and (p/"SHA256SUMS").is_file())
    if not copies:
        return {"available":False}
    selected = copies[-1]
    age = time.time() - datetime.strptime(selected.name,"%Y%m%dT%H%M%S.%fZ").replace(tzinfo=timezone.utc).timestamp()
    return {"available":True, "age_seconds":round(age), "versions":snapshot.verify(selected),
            "recent":0<=age<=26*3600, "verified":True}

def main():
    report={"utc":datetime.now(timezone.utc).isoformat(),"scope":"release_and_compose"}
    try:
        state = Path(os.environ["STATE"])
        checks = validate(json.load(sys.stdin), os.environ["DOMAIN"], os.environ["RUN_AS"], state)
        report.update(checks=checks, passed=all(checks.values()))
        if sys.argv[1:]==["backup"]:
            report["scope"]="release_compose_latest_snapshot"
            report["snapshot"]=latest_copy(state)
            report["passed"]=report["passed"] and report["snapshot"].get("recent",False)
    except Exception as e:
        report.update(passed=False,error=type(e).__name__)
    print(json.dumps(report,indent=2))
    return 0 if report["passed"] else 1

if __name__=="__main__":
    sys.exit(main())
