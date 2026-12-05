# Deploying frogpkg — examples, not a deployment

Two commented configurations of [frogpkg](../../Docs/FROGPKG.md). Nothing here runs by itself and nothing is
deployed by this repository: where and under which domain the registry lives is the user's decision
(`QUESTIONS.md`, Q4).

| File | Profile |
|---|---|
| `simple.env` | one node, SQLite backed up to Cloudflare R2, archives and the static index on R2 behind Cloudflare's CDN: free to start |
| `large.env` | N nodes, managed Postgres with a read replica, R2 or S3, the CDN serving frog's reads |
| `compose.yaml` | the large profile on one machine to try it (Postgres, MinIO, two nodes, Caddy) |
| `Caddyfile` | TLS and load balancing in front of the nodes |
| `lan/` | **the project's running registry** since 2026-12-05: one node on the agents VM, LAN only, SQLite and disk, a nightly copy (Q4) |

Before exposing anything: a domain, TLS, `--public-url`, `--trusted-proxy`, the bucket's public read limited to
`v1/` and `docs/` (never `backups/` or `archives/`), and the R2/S3 keys in a secret store, never in a file in git.
