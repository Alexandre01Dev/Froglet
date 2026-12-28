#!/usr/bin/env python3
"""Essai avec un registre frogpkg et le client inclus."""
import argparse
import json
from getpass import getpass
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import urllib.error
import urllib.request
from urllib.parse import urlparse
import example

root = Path(__file__).resolve().parent

def validate_lock(lock, owner, signer):
    """The demonstration uses two known, pure packages from the invited publisher."""
    if not re.fullmatch("ed25519:[0-9a-f]{40}", signer or ""):
        raise ValueError("Empreinte publique attendue pour cet essai.")
    versions = {owner + ".json": "1.0.0", owner + ".text": "0.1.0"}
    entries = json.loads(lock.read_text(encoding="utf-8-sig")).get("packages")
    if not isinstance(entries, dict) or set(entries) != set(versions):
        raise ValueError("Le contenu du verrou diffère de la démonstration.")
    for name, version in versions.items():
        entry = entries[name]
        if (not isinstance(entry, dict) or entry.get("signer") != signer
                or entry.get("version") != version or entry.get("capabilities")
                or entry.get("natives") or entry.get("path")
                or not re.fullmatch("sha256:[0-9a-f]{64}", entry.get("integrity") or "")):
            raise ValueError(f"{name} ne correspond pas à la version et au signataire attendus.")

def existing(base, name, version, signer):
    req = urllib.request.Request(f"{base}/v1/packages/{name}", headers={"Cache-Control":"no-cache"})
    try:
        with urllib.request.urlopen(req, timeout=15) as result:
            index = json.load(result)
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return False
        raise
    if index.get("name") != name or not isinstance(index.get("versions"), list):
        raise ValueError(f"Index inattendu pour {name}. Aucun nouvel envoi.")
    for item in index["versions"]:
        if item.get("version") == version:
            if item.get("yanked") or (item.get("signature") or {}).get("keyId") != signer:
                raise ValueError(f"Version retirée ou signataire différent pour {name} {version}.")
            return True
    return False

def send_once(action, base, name, version, signer):
    if existing(base, name, version, signer):
        print(f"{name} {version} existe déjà sous la clé attendue. Version conservée.")
        return
    try:
        action()
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired) as exc:
        # A failed client response can follow a committed publish. Never replay a write.
        if existing(base, name, version, signer):
            raise ValueError(f"{name} {version} est visible malgré l’erreur. Contrôle le paquet publié avant de poursuivre.") from exc
        raise ValueError(f"{name} {version} absent de l’index après l’erreur. Contrôle le service avant de reprendre.") from exc

def run_example(mode, base, owner, home, token=None, signer=None):
    if mode == "lire" and not re.fullmatch("ed25519:[0-9a-f]{40}", signer or ""):
        raise ValueError("Indique avec --signataire l’empreinte publique reçue de l’éditeur.")
    if not shutil.which("dotnet"):
        sys.exit("Installe le runtime .NET 10 pour utiliser le client du kit.")
    env = {k:v for k,v in os.environ.items() if not k.startswith(("FROG_", "FROGPKG_"))}
    env.update(FROG_HOME=str(home), FROG_REGISTRY=base, DOTNET_CLI_TELEMETRY_OPTOUT="1")
    if mode == "publier":
        if not token:
            sys.exit("Jeton vide.")
        home.mkdir(mode=0o700, parents=True, exist_ok=True)
    def frog(folder, *args):
        subprocess.run(["dotnet", str(root / "client/frog.dll"), *args, "--plain"],
                       cwd=folder, env=(dict(env, FROG_TOKEN=token) if args[0] == "publish"
                                        or args[:2] == ("key", "register") else env),
                       check=True, timeout=120)
    with tempfile.TemporaryDirectory() as work:
        project = Path(work) / "projets"
        example.create(owner, project)
        if mode == "publier":
            marker = home / "registered"
            if not (home / "keys/default.ed25519").is_file():
                if marker.exists():
                    raise ValueError("Clé locale absente. Restaure ta copie privée ou organise une rotation avant de réessayer.")
                frog(project, "key", "generate")
            identity = subprocess.check_output(["dotnet", str(root / "client/frog.dll"), "key", "show", "--plain"],
                                               cwd=project, env=env, timeout=30, text=True)
            signer = identity.strip().splitlines()[-1].strip()
            if not re.fullmatch("ed25519:[0-9a-f]{40}", signer):
                raise ValueError("Empreinte de l’éditeur indisponible.")
            if marker.exists() and marker.read_text().strip() not in ("", base + "/" + signer):
                raise ValueError("Clé ou registre différent. Confirme la rotation avant une nouvelle publication.")
            if not marker.exists():
                frog(project, "key", "register", "--label", "essai")
                marker.write_text(base + "/" + signer)
            elif not marker.read_text().strip():
                marker.write_text(base + "/" + signer)
            for package, version in (("text", "0.1.0"), ("json", "1.0.0")):
                folder = project / "libraries" / package
                def upload():
                    if package == "json":
                        frog(folder, "install", "--allow-new")
                    frog(folder, "publish")
                send_once(upload, base, owner+"."+package, version, signer)
            print(base + "/packages/" + owner + ".json")
            print("Empreinte publique à transmettre aux lecteurs par un canal de confiance", signer)
        env.pop("FROG_TOKEN", None)
        env["FROG_HOME"] = str(Path(work) / "lecteur")
        app = project / "weather"
        frog(app, "install", "--allow-new")
        validate_lock(app / "frog.lock", owner, signer)
        frog(app, "run")
        return signer

if __name__ == "__main__":
    os.umask(0o077)
    parser = argparse.ArgumentParser(description="Essaie les paquets de démonstration d’un compte connu.")
    parser.add_argument("mode", choices=["lire", "publier"])
    parser.add_argument("compte")
    parser.add_argument("site", help="URL HTTPS du registre, sans sous-dossier")
    parser.add_argument("--signataire", help="Empreinte publique de l’éditeur, obligatoire en lecture")
    args = parser.parse_args()
    base = args.site.rstrip("/")
    if not re.fullmatch(r"https://[a-z0-9.-]+(?::[0-9]+)?", base):
        parser.error("Indique l’adresse HTTPS du registre à la racine du domaine.")
    if not re.fullmatch("[a-z][a-z0-9_]{0,31}", args.compte):
        parser.error("Vérifie le nom du compte.")
    home = root.parent / "frogpkg-cles" / urlparse(base).hostname / args.compte
    token = None
    if args.mode == "publier":
        if not sys.stdin.isatty():
            sys.exit("Lance cette commande dans un terminal privé.")
        print(f"Publication publique de {args.compte}.text et {args.compte}.json sur {base}")
        print(f"Ta clé de signature restera dans {home}. Ne partage pas ce dossier.")
        token = getpass("Jeton de publication du compte invité (saisie masquée) : ")
    try:
        run_example(args.mode, base, args.compte, home, token, args.signataire)
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired, OSError, ValueError) as exc:
        sys.exit(f"Essai interrompu. {exc}")
