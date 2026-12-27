"""Move a verified frogpkg v4 snapshot without modifying its source or consulting a Git forge."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import sys
import tempfile

import snapshot

# Parent tables precede their children. Never include a new table silently.
TABLES = """users sessions api_tokens signing_keys packages package_owners versions dependencies
reserved_names audit_log jobs rate_counters downloads_daily organisations organisation_members
owner_domains package_aliases skill_reviews skill_reports skill_quarantine notifications""".split()
IDENTITIES = {"users", "api_tokens", "signing_keys", "audit_log", "jobs", "organisations",
              "skill_reports", "notifications"}


def check_schema(db):
    applied = [row[0] for row in db.execute("SELECT version FROM schema_migrations ORDER BY version")]
    tables = {row[0] for row in db.execute("SELECT name FROM sqlite_master WHERE type='table'")
              if not row[0].startswith("sqlite_")}
    if applied != [1, 2, 3, 4] or tables != set(TABLES) | {"schema_migrations"}:
        raise ValueError("This importer requires the full frogpkg schema 4")


def archives(db, source):
    # FileBlobStore hashes the logical key, whereas S3BlobStore receives the key itself.
    for integrity, size in db.execute("SELECT DISTINCT integrity, size FROM versions ORDER BY integrity"):
        if not re.fullmatch(r"sha256:[0-9a-f]{64}", integrity) or size < 0:
            raise ValueError("Invalid archive metadata")
        sha = integrity[7:]
        key = f"archives/sha256/{sha[:2]}/{sha}.zip"
        name = hashlib.sha256(key.encode("ascii")).hexdigest()
        yield key, source / "blobs" / name[:2] / (name + ".blob"), sha, size


def verify_objects(db, source, objects):
    expected = 0
    for key, _, sha, size in archives(db, source):
        file = objects / key
        if not file.is_file() or file.stat().st_size != size or snapshot.digest(file) != sha:
            raise ValueError("Missing or altered object")
        expected += 1
    actual = 0
    for file in objects.rglob("*"):
        if file.is_symlink():
            raise ValueError("Unexpected link")
        actual += int(file.is_file())
    if not objects.is_dir() or objects.is_symlink() or actual != expected:
        raise ValueError("Unexpected object inventory")


def export_objects(db, source, target):
    if target.exists() or target.is_symlink() or source.resolve() in target.resolve().parents:
        raise ValueError("Use a new directory outside the backup")
    count, size = db.execute("SELECT count(*), coalesce(sum(size),0) FROM "
                             "(SELECT DISTINCT integrity,size FROM versions)").fetchone()
    if size > shutil.disk_usage(target.parent).free:
        raise ValueError("Insufficient space for archive export")
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        stage = Path(temp) / "objects"
        stage.mkdir(mode=0o700)
        for key, src, _, _ in archives(db, source):
            dest = stage / key
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(src, dest)
        verify_objects(db, source, stage)
        # Reserve the destination exclusively, including when another export finished meanwhile.
        target.mkdir(mode=0o700)
        if count:
            (stage / "archives").rename(target / "archives")


def copy_field(value):
    """PostgreSQL COPY text. The source schema only uses integers, text and NULL."""
    if value is None:
        return r"\N"
    if isinstance(value, int):
        return str(value)
    if not isinstance(value, str) or "\0" in value:
        raise ValueError("Unsupported database field")
    return value.replace("\\", "\\\\").replace("\t", r"\t").replace("\n", r"\n").replace("\r", r"\r")


def stream_sql(db, send, commit=False):
    """Stream directly to psql. No SQL file, no row output, no republishing."""
    check_schema(db)
    send("BEGIN;\nSET LOCAL search_path = pg_catalog, public;\n")
    send("LOCK TABLE public.schema_migrations, " + ", ".join("public." + t for t in TABLES)
         + " IN ACCESS EXCLUSIVE MODE NOWAIT;\n")
    send("DO $$ BEGIN IF (SELECT array_agg(version ORDER BY version) FROM public.schema_migrations)"
         " IS DISTINCT FROM ARRAY[1,2,3,4] THEN RAISE EXCEPTION 'schema'; END IF;\n")
    for table in TABLES:
        send(f"IF EXISTS (SELECT 1 FROM public.{table}) THEN RAISE EXCEPTION 'not empty'; END IF;\n")
    send("END; $$;\n")
    for table in TABLES:
        cursor = db.execute(f"SELECT * FROM {table}")
        cols = [item[0] for item in cursor.description]
        if not all(re.fullmatch("[a-z][a-z0-9_]*", name) for name in cols):
            raise ValueError("Unexpected columns")
        names = ", ".join('"' + name + '"' for name in cols)
        send(f"COPY public.{table} ({names}) FROM STDIN;\n")
        count = 0
        for row in cursor:
            send("\t".join(map(copy_field, row)) + "\n")
            count += 1
        send("\\.\n")
        send(f"DO $$ BEGIN IF (SELECT count(*) FROM public.{table}) <> {count} "
             "THEN RAISE EXCEPTION 'count'; END IF; END; $$;\n")
        if table in IDENTITIES:
            high = db.execute(f"SELECT coalesce(max(id),0) FROM {table}").fetchone()[0]
            prev = db.execute("SELECT seq FROM sqlite_sequence WHERE name=?", (table,)).fetchone()
            next_id = max(int(high), int(prev[0]) if prev else 0, 0) + 1
            send(f"ALTER TABLE public.{table} ALTER COLUMN id RESTART WITH {next_id};\n")
    # Regenerate all derived documents from the original archives. The shared profile disables
    # the optional v1 CDN mirror. Rebuild only the derived queue, never change versions.entry_json.
    send("""DELETE FROM public.jobs WHERE kind IN ('mirror','docs');
UPDATE public.versions SET doc_status='pending';
INSERT INTO public.jobs(kind,payload,status,run_after,created_at)
SELECT 'docs', package || '@' || version, 'pending', 0, published_at FROM public.versions;
""")
    send("COMMIT;\n" if commit else "ROLLBACK;\n")


def import_postgres(db, service, commit):
    if not re.fullmatch(r"[a-zA-Z0-9_-]+", service):
        raise ValueError("Use a named PostgreSQL service")
    # The operator's PostgreSQL client resolves the service and authentication locally.
    # Suppress database diagnostics because COPY errors may include application data.
    with subprocess.Popen(["psql", "-X", "-w", "-q", "-v", "ON_ERROR_STOP=1", "-f", "-"],
                          env=dict(os.environ, PGSERVICE=service, PGCLIENTENCODING="UTF8"),
                          stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                          text=True, encoding="utf-8") as process:
        try:
            stream_sql(db, process.stdin.write, commit)
            process.stdin.close()
            if process.wait():
                raise RuntimeError("Import failed")
        except BaseException:
            if process.poll() is None:
                process.kill()
            raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    for action in ("plan", "objects", "verify", "postgres"):
        cmd = sub.add_parser(action)
        cmd.add_argument("snapshot", type=Path)
        if action != "plan":
            cmd.add_argument("objects", type=Path)
        if action == "postgres":
            cmd.add_argument("--empty-service", required=True)
            cmd.add_argument("--commit", action="store_true", help="Commit the transfer. Default is ROLLBACK.")
            cmd.add_argument("--bucket-verified", action="store_true", help="Confirm an external byte comparison")
    args = parser.parse_args()
    if args.action == "postgres" and args.commit and not args.bucket_verified:
        parser.error("Verify the uploaded bucket before --commit and confirm with --bucket-verified")
    source = args.snapshot
    versions = snapshot.verify(source)
    with snapshot.readonly(source / "registry.db", True) as db:
        check_schema(db)
        count, size = db.execute("SELECT count(*), coalesce(sum(size),0) FROM "
                                 "(SELECT DISTINCT integrity,size FROM versions)").fetchone()
        print(f"schema=4 versions={versions} archives={count} bytes={size}")
        if args.action == "objects":
            export_objects(db, source, args.objects)
        elif args.action in ("verify", "postgres"):
            verify_objects(db, source, args.objects)
        if args.action == "postgres":
            import_postgres(db, args.empty_service, args.commit)
            print("Transaction committed." if args.commit else "Rehearsal complete. Transaction rolled back.")
    print(args.action + " OK")


if __name__ == "__main__":
    os.umask(0o077)
    try:
        main()
    except (OSError, sqlite3.Error, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        sys.exit(f"Migration stopped ({type(error).__name__}). Check the snapshot, objects and destination before retrying.")
