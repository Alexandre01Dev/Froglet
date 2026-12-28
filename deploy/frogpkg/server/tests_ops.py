"""Run with python3 -B tests_ops.py. All backup data and restic settings are disposable."""
from datetime import datetime, timezone, timedelta
from pathlib import Path
import contextlib
import hashlib
import json
import os
import secrets
import shutil
import sqlite3
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import archive
import controls
import essai
import snapshot

class Operations(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.state = self.root / "state"
        self.live = self.state / "data"
        self.live.mkdir(parents=True)
        self.copies = self.state / "daily"
        data = b"demo"
        sha = hashlib.sha256(data).hexdigest()
        key = f"archives/sha256/{sha[:2]}/{sha}.zip"
        name = hashlib.sha256(key.encode()).hexdigest()
        self.path = Path("blobs") / name[:2] / (name + ".blob")
        (self.live / self.path.parent).mkdir(parents=True)
        (self.live / self.path).write_bytes(data)
        with contextlib.closing(sqlite3.connect(self.live/"registry.db")) as conn:
            conn.execute("CREATE TABLE versions(integrity TEXT,size INTEGER)")
            conn.execute("INSERT INTO versions VALUES(?,?)", ("sha256:"+sha, len(data)))
            conn.commit()
        self.signer = "ed25519:" + "1"*40
        self.lock = self.root / "frog.lock"
        self.packages = {"alice."+n:{"signer":self.signer,"version":v,"integrity":"sha256:"+sha}
                         for n,v in (("text","0.1.0"), ("json","1.0.0"))}

    def write_lock(self):
        self.lock.write_text(json.dumps({"packages": self.packages}))

    def test_send_once(self):
        for state in (True, False):
            with patch.object(essai, "existing", side_effect=[False, state]) as index:
                with patch("subprocess.run", side_effect=subprocess.CalledProcessError(1, ["publish"])) as send:
                    with self.assertRaises(ValueError):
                        essai.send_once(send, "local", "alice.text", "0.1.0", self.signer)
                    self.assertEqual(send.call_count, 1)
                    self.assertEqual(index.call_count, 2)

    def test_existing_version_is_kept(self):
        with patch.object(essai, "existing", return_value=True):
            with patch("subprocess.run") as send:
                essai.send_once(send, "local", "alice.text", "0.1.0", self.signer)
                send.assert_not_called()

    def test_missing_local_key(self):
        home = self.root / "user"
        home.mkdir()
        (home/"registered").touch()
        with patch("shutil.which", return_value="dotnet"), patch("subprocess.run") as run:
            with self.assertRaisesRegex(ValueError, "Clé locale absente"):
                essai.run_example("publier", "https://pkg.example.org", "alice", home, token="dummy")
            run.assert_not_called()

    def test_release_outputs(self):
        for name in ("server/frogpkg", "client/frog"):
            deps = json.loads((controls.ROOT / (name+".deps.json")).read_text())["libraries"]
            self.assertEqual([k for k in deps if k.startswith("YamlDotNet/")], ["YamlDotNet/18.1.2"])
        for rid in ("linux-x64","linux-arm64"):
            self.assertTrue((controls.ROOT/"server/runtimes"/rid/"native/libe_sqlite3.so").is_file())

    def test_exact_publisher(self):
        self.write_lock()
        essai.validate_lock(self.lock, "alice", self.signer)
        with self.assertRaises(ValueError):
            essai.validate_lock(self.lock, "alice", "ed25519:"+"2"*40)

    def test_each_package(self):
        for field, value in [("version", "1.1.0"), ("signer", ""), ("capabilities", ["fs"]), ("natives", ["x"])]:
            with self.subTest(field=field):
                entry = self.packages["alice.text"]
                old = dict(entry)
                entry[field] = value
                self.write_lock()
                with self.assertRaises(ValueError):
                    essai.validate_lock(self.lock, "alice", self.signer)
                self.packages["alice.text"] = old

    def test_snapshot_retention(self):
        a = snapshot.snapshot(self.live, self.copies, keep=1)
        b = snapshot.snapshot(self.live, self.copies, keep=1)
        self.assertFalse(a.exists())
        self.assertEqual(snapshot.verify(b), 1)
        self.assertTrue(controls.latest_copy(self.state)["recent"])

    def test_snapshot_age(self):
        self.assertFalse(controls.latest_copy(self.state)["available"])
        a = snapshot.snapshot(self.live, self.copies)
        a.rename(self.copies/(datetime.now(timezone.utc)-timedelta(days=2)).strftime("%Y%m%dT%H%M%S.%fZ"))
        self.assertFalse(controls.latest_copy(self.state)["recent"])

    def test_preserve_existing(self):
        a = snapshot.snapshot(self.live, self.copies)
        with self.assertRaises(ValueError):
            snapshot.restore(a, self.live)
        self.assertEqual(snapshot.check_archives(self.live), 1)

    def test_changed_copy(self):
        a = snapshot.snapshot(self.live, self.copies)
        (a/self.path).write_bytes(b"partial")
        with self.assertRaises(ValueError):
            snapshot.verify(a)

    def test_unavailable_blob(self):
        (self.live/self.path).unlink()
        with self.assertRaises(FileNotFoundError):
            snapshot.snapshot(self.live, self.copies)
        self.assertFalse(controls.latest_copy(self.state)["available"])

    @unittest.skipUnless(shutil.which("restic"), "Install restic to run the encrypted round trip")
    def test_restic_local(self):
        repo = self.root / "repository.txt"
        password = self.root / "random-test-password"
        repo.write_text(str(self.root / "local-only"))
        password.write_text(secrets.token_hex(32))
        isolated = {"PATH":os.environ["PATH"], "HOME":str(self.root),
                    "RESTIC_REPOSITORY_FILE":str(repo), "RESTIC_PASSWORD_FILE":str(password)}
        with patch.dict(os.environ, isolated, clear=True):
            archive.restic(["init"])
            key = archive.backup(self.state)
            dest = self.root/"restored"
            archive.recover(key, dest)
            self.assertEqual(snapshot.check_archives(dest), 1)
            with self.assertRaises(ValueError):
                archive.recover(key, dest)

    def test_compose(self):
        env = dict(os.environ, STATE=str(self.state), DOMAIN="pkg.example.org", RUN_AS="1001:1001")
        text = subprocess.check_output(["docker", "compose", "--env-file", "/dev/null", "-f", "compose.yaml",
                                        "config", "--format", "json"], env=env, cwd=controls.ROOT, text=True)
        settings = json.loads(text)
        def run():
            return controls.validate(settings, env["DOMAIN"], env["RUN_AS"], self.state)
        self.assertTrue(all(run().values()))
        settings["services"]["registry"]["environment"]["FROGPKG_OPEN_REGISTRATION"]="1"
        self.assertFalse(run()["public_read_invite_only"])
        settings["services"]["registry"]["ports"]=[{"published":"8790"}]
        self.assertFalse(run()["proxy_only_80_443"])

if __name__ == "__main__":
    os.umask(0o077)
    unittest.main(verbosity=2)
