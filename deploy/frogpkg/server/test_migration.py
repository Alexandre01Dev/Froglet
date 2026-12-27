"""Offline regression tests on a disposable v4 database. Run from a built kit."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import migration
import snapshot

ROOT = Path(__file__).resolve().parent


class MigrationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        cls.root = Path(temp.name)
        env = dict(PATH=os.environ["PATH"], HOME=str(cls.root), DOTNET_CLI_HOME=str(cls.root),
                   DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_GENERATE_ASPNET_CERTIFICATE="false")
        data = cls.root / "source"
        data.mkdir()
        # The admin command runs the actual registry schema migrations against a new SQLite file.
        subprocess.run(["dotnet", str(ROOT / "server/frogpkg.dll"), "admin", "audit", "--db",
                        "sqlite:" + str(data / "registry.db")], env=env, cwd=cls.root,
                       check=True, stdout=subprocess.DEVNULL, timeout=30)
        cls.payload = b"PK\x05\x06" + bytes(18)
        sha = hashlib.sha256(cls.payload).hexdigest()
        cls.key = f"archives/sha256/{sha[:2]}/{sha}.zip"
        name = hashlib.sha256(cls.key.encode()).hexdigest()
        blob = data / "blobs" / name[:2] / (name + ".blob")
        blob.parent.mkdir(parents=True)
        blob.write_bytes(cls.payload)
        cls.version = json.dumps(dict(repository="https://forge.example/team/demo",
                                      source=dict(commit="d" * 40, tag="v1"), signature="fixture"))
        with sqlite3.connect(data / "registry.db") as db:
            db.execute("INSERT INTO packages(name,kind,created_at,updated_at) VALUES('team.demo','library',1,1)")
            for version in ("1.0.0", "1.1.0"):
                db.execute("INSERT INTO versions(package,version,integrity,size,entry_json,published_at,readme) "
                           "VALUES('team.demo',?,?,?,?,1,?)",
                           (version, "sha256:" + sha, len(cls.payload), cls.version, "A\tB\nC\\D"))
            db.execute("INSERT INTO users(id,name,created_at) VALUES(7,'alice',1)")
            db.execute("DELETE FROM users WHERE id=7")
        db.close()
        cls.backup = snapshot.snapshot(data, cls.root / "copies")

    def setUp(self):
        temp = tempfile.TemporaryDirectory(dir=self.root)
        self.addCleanup(temp.cleanup)
        self.target = Path(temp.name) / "objects"
        self.db = sqlite3.connect((self.backup / "registry.db").resolve().as_uri() + "?mode=ro&immutable=1", uri=True)
        self.addCleanup(self.db.close)

    def test_exact_bytes_deduplicated_and_source_unchanged(self):
        self.assertEqual(snapshot.verify(self.backup), 2)
        migration.export_objects(self.db, self.backup, self.target)
        self.assertEqual([x.relative_to(self.target).as_posix() for x in self.target.rglob("*") if x.is_file()],
                         [self.key])
        self.assertEqual((self.target / self.key).read_bytes(), self.payload)
        with self.assertRaises(ValueError):
            migration.export_objects(self.db, self.backup, self.target)
        self.assertEqual(snapshot.verify(self.backup), 2)

    def test_altered_or_extra_objects_refused_before_import(self):
        migration.export_objects(self.db, self.backup, self.target)
        extra = self.target / "extra"
        extra.write_bytes(b"extra")
        with self.assertRaises(ValueError):
            migration.verify_objects(self.db, self.backup, self.target)
        extra.unlink()
        (self.target / self.key).write_bytes(b"X" * len(self.payload))
        with patch.object(migration, "import_postgres") as importer, patch.object(sys, "argv", [
                "migration.py", "postgres", str(self.backup), str(self.target),
                "--empty-service", "fixture", "--bucket-verified"]):
            with self.assertRaises(ValueError):
                migration.main()
            importer.assert_not_called()

    def test_restore_keeps_git_metadata_and_exact_archive(self):
        snapshot.restore(self.backup, self.target)
        self.assertEqual(snapshot.check_archives(self.target), 2)
        with snapshot.readonly(self.target / "registry.db", True) as db:
            self.assertEqual(db.execute("SELECT entry_json FROM versions").fetchall(), [(self.version,)] * 2)

    def test_copy_stream_uses_schema_order_and_preserves_metadata(self):
        parts = []
        migration.stream_sql(self.db, parts.append)
        sql = "".join(parts)
        self.assertTrue(sql.startswith("BEGIN;") and sql.endswith("ROLLBACK;\n"))
        self.assertIn("IN ACCESS EXCLUSIVE MODE NOWAIT", sql)
        self.assertIn("IF EXISTS (SELECT 1 FROM public.versions)", sql)
        self.assertEqual(sql.count("COPY public."), len(migration.TABLES))
        self.assertLess(sql.index("COPY public.packages "), sql.index("COPY public.versions "))
        self.assertIn("public.users ALTER COLUMN id RESTART WITH 8", sql)
        self.assertEqual(sql.count(self.version), 2)
        self.assertIn(r"A\tB\nC\\D", sql)
        self.assertIn("INSERT INTO public.jobs", sql)
        self.assertEqual(migration.copy_field(None), r"\N")
        self.assertEqual(migration.copy_field(r"\N"), r"\\N")
        with self.assertRaises(ValueError):
            migration.copy_field("a\0b")

    def test_live_import_requires_separate_confirmation(self):
        migration.export_objects(self.db, self.backup, self.target)
        command = ["migration.py", "postgres", str(self.backup), str(self.target), "--empty-service", "fixture"]
        with patch.object(migration, "import_postgres") as importer:
            with patch.object(sys, "argv", command):
                migration.main()
            self.assertFalse(importer.call_args.args[-1])
            importer.reset_mock()
            with patch.object(sys, "argv", command + ["--commit"]), patch.object(sys, "stderr"):
                with self.assertRaises(SystemExit):
                    migration.main()
            importer.assert_not_called()
            with patch.object(sys, "argv", command + ["--commit", "--bucket-verified"]):
                migration.main()
            self.assertTrue(importer.call_args.args[-1])
        parts = []
        migration.stream_sql(self.db, parts.append, commit=True)
        self.assertEqual(parts[-1], "COMMIT;\n")

    def test_psql_error_is_not_a_success(self):
        with patch.object(subprocess, "Popen") as start:
            child = start.return_value.__enter__.return_value
            child.wait.return_value = 1
            with self.assertRaises(RuntimeError):
                migration.import_postgres(self.db, "fixture", False)
            self.assertEqual(start.call_args.kwargs["stderr"], subprocess.DEVNULL)
            self.assertIn("ON_ERROR_STOP=1", start.call_args.args[0])

    def test_unknown_schema_refused(self):
        with sqlite3.connect(":memory:") as db:
            db.execute("CREATE TABLE schema_migrations(version INTEGER)")
            db.execute("INSERT INTO schema_migrations VALUES(5)")
            with self.assertRaises(ValueError):
                migration.check_schema(db)
        db.close()


class ProfileTests(unittest.TestCase):
    def test_shared_profile_never_falls_back_to_local_stores(self):
        env = dict(PATH=os.environ["PATH"], FROGPKG_DB="postgres://db.example/catalog",
                   FROGPKG_BLOBS="s3://test?endpoint=https://objects.example&region=auto",
                   FROGPKG_S3_ACCESS_KEY_ID="fixture", FROGPKG_S3_SECRET_ACCESS_KEY="fixture")
        def run(settings):
            return subprocess.run(["bash", ROOT / "shared-entry.sh", "--check"], env=settings,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode
        self.assertEqual(run(env), 0)
        for key in list(env)[1:]:
            self.assertNotEqual(run({k: v for k, v in env.items() if k != key}), 0)
        self.assertNotEqual(run(dict(env, FROGPKG_DB="sqlite:/tmp/local.db")), 0)
        self.assertNotEqual(run(dict(env, FROGPKG_BLOBS="file:/tmp/local")), 0)

    def test_shared_compose_has_no_local_data_and_only_a_private_listener(self):
        env = dict(PATH=os.environ["PATH"], NODE_IP="10.0.0.2", PROXY_IP="10.0.0.1",
                   DOMAIN="pkg.example.org", RUN_AS="1001:1001")
        with tempfile.TemporaryDirectory() as temp:
            env.update(HOME=temp, DOCKER_CONFIG=temp, DOCKER_HOST="unix://" + temp + "/absent")
            compose = ["docker-compose"] if shutil.which("docker-compose") else ["docker", "compose"]
            spec = json.loads(subprocess.check_output(
                [*compose, "--env-file", "/dev/null", "-f", "compose.shared.yaml",
                 "config", "--format", "json"], cwd=ROOT, env=env))
        self.assertEqual(set(spec["services"]), {"registry"})
        node = spec["services"]["registry"]
        self.assertEqual([port["host_ip"] for port in node["ports"]], [env["NODE_IP"]])
        self.assertEqual(node["environment"]["FROGPKG_TRUSTED_PROXY"], env["PROXY_IP"])
        self.assertEqual(node["environment"]["FROGPKG_OPEN_REGISTRATION"], "0")
        self.assertEqual(node["environment"]["FROGPKG_PRIVATE"], "0")
        self.assertTrue(all(v["read_only"] for v in node["volumes"]))
        self.assertEqual({v["target"] for v in node["volumes"]}, {"/app", "/shared-entry.sh"})


if __name__ == "__main__":
    unittest.main()
