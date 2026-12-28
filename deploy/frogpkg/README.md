# Deploying frogpkg

Build the portable server kit from the repository root with the .NET 10 SDK, Python 3.9+ and a LilyFrame checkout.
Set `LILYFRAME_ROOT` to that checkout and choose an output directory outside this repository.

```sh
python3 deploy/frogpkg/server/build.py "$PWD" "$LILYFRAME_ROOT" ../frogpkg-server
cd ../frogpkg-server
./frogpkg preflight pkg.example.org
python3 -B tests_ops.py
python3 -B -m unittest test_monitor test_migration
```

[Server guide](server/SERVEUR.md) · [Storage migration and scaling](server/MIGRATION.md).
The first profile runs on one Linux server with persistent storage. The shared profile requires an external
load balancer, PostgreSQL and S3-compatible storage, and must be qualified on the destination infrastructure.

## Other examples

| File | Profile |
|---|---|
| `simple.env` | one node, SQLite backed up to Cloudflare R2, archives and the static index on R2 behind Cloudflare's CDN: free to start |
| `large.env` | N nodes, managed Postgres with a read replica, R2 or S3, the CDN serving frog's reads |
| `compose.yaml` | the large profile on one machine to try it (Postgres, MinIO, two nodes, Caddy) |
| `Caddyfile` | TLS and load balancing in front of the nodes |
| `lan/` | **the project's running registry** since 2026-12-05: one node on the agents VM, LAN only, SQLite and disk, a nightly copy (Q4) |

Before exposing anything: a domain, TLS, `--public-url`, `--trusted-proxy`, the bucket's public read limited to
`v1/` and `docs/` (never `backups/` or `archives/`), and the R2/S3 keys in a secret store, never in a file in git.
