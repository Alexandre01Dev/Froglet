# frogpkg — the Froglet package registry

frogpkg is the hosted registry of Froglet packages and its site, the way crates.io and docs.rs are Rust's: people
search and read packages on the site, `frog` installs them, and every published version gets its docs. It is one
executable, `frogpkg` (`Froglet.Registry/`), in C# on ASP.NET Core. The design and the decisions behind it are in
[`DESIGN-FROGPKG.md`](../DESIGN-FROGPKG.md); the client side (`frog`, the manifest, the lock, protocol v1) is in
[`PACKAGES.md`](PACKAGES.md).

`frog registry serve` stays what it was: a small registry with no dependency, for a team or a laptop. frogpkg is
the product: accounts, signed packages, a site, docs, and a storage that grows from one small machine to many.

## What it gives

| For | What |
|---|---|
| Readers | Home (search, recently updated, most downloaded), package pages (README rendered safely, versions, dependencies, dependents, capabilities and what changed since the previous version, licence, upstream, size, SHA-256, signature, yanked and cooldown state), publisher pages (verified badge, signing keys, packages) |
| AI agents | `/llms.txt` for the registry, `/docs/<p>/llms.txt` per package, and per version `/docs/<p>/<v>/index.md`, `api.json` (frog-docs' model) and `llms.txt` |
| Publishers | Accounts, API tokens with scopes (`publish`, `yank`, `keys`), an optional list of packages and an expiry; Ed25519 signing keys; owners; yank and restore |
| `frog` | Protocol v1 unchanged (any frog speaks to frogpkg), plus `frog key`, `frog yank`, signed `frog publish`, signatures checked and pinned in `frog.lock`, `frog doc --json` |
| Operators | One binary, SQLite or Postgres, disk or any S3 bucket, a static mirror of v1 for a CDN, backups, jobs shared by every node, health and readiness routes |

## Running it

```bash
dotnet build Froglet.Registry/Froglet.Registry.csproj -c Release
frogpkg admin user add alice                                # prints a one-time password
frogpkg admin token add alice --scopes publish,yank,keys    # prints a token, once
frogpkg serve                                               # http://127.0.0.1:8790
```

It listens on loopback only; anything else needs `--allow-remote`, on purpose, and belongs behind a reverse proxy
that terminates TLS (`--trusted-proxy <proxy address>` lets it read the client's address from X-Forwarded-For,
from that proxy only). `Examples/FrogPackages/run-frogpkg.sh` runs the whole story on one machine: an account, a
signing key, two packages published signed, the site and the docs, an application installed and run, a yank.

| Option | Default | |
|---|---|---|
| `--db` | `sqlite:frogpkg-data/registry.db` | or `postgres://user:pass@host/db?sslmode=require` |
| `--db-read` | — | a Postgres read replica for public pages |
| `--blobs` | `file:frogpkg-data/blobs` | or `s3://<bucket>?endpoint=https://…&region=…`, keys in `FROGPKG_S3_ACCESS_KEY_ID` and `FROGPKG_S3_SECRET_ACCESS_KEY` |
| `--public-url` | — | the address readers use: links in `llms.txt`, the CSRF origin check |
| `--archive-base` | — | the public address of the bucket (a CDN): archive downloads redirect there |
| `--docs-command` | built-in pages | `frog-docs build --untrusted --root {root} --model {model} --out {out} --version-name {version}` |
| `--theme` | — | frog-docs' theme folder, served under `/static/theme/` |
| `--backup-every` | — | minutes between SQLite backups to the blob store |
| `--open-registration` | off | accounts are created by an administrator until moderation exists |
| `--no-worker`, `--no-mirror` | | a node that serves only; no static copy of v1 in the bucket |

Every option also reads `FROGPKG_<OPTION>` (`FROGPKG_DB`, `FROGPKG_BLOBS`…). `frogpkg help` lists the admin
commands: `user add`, `token add`, `verify`, `reserve`, `jobs`, `audit`, and `frogpkg backup`.

## Two profiles, one binary

| | Simple, free to start | Large |
|---|---|---|
| Nodes | one `frogpkg serve` on a small VM, or at home behind Cloudflare Tunnel | N identical nodes behind a load balancer |
| Metadata | SQLite, copied to the bucket every 15 min (`--backup-every 15`) | managed Postgres (Neon or Supabase have free tiers), then a primary and replicas (`--db-read`) |
| Archives, index, docs | Cloudflare R2 (10 GB free, free egress) or the disk | R2 or S3 |
| frog's reads | the node, or the CDN in front of the bucket | the CDN; nodes serve writes, the site and search |

Nothing a node keeps in memory matters to another node: sessions, rate counters that guard logins and publishes,
jobs, download counts (batched every 30 s) all live in the database. The bucket also receives a static copy of
protocol v1 (`v1/packages/<name>` and `v1/packages/<name>/<version>.zip`, written by the `mirror` job), so a CDN in
front of it keeps `frog install` working with every node down; frog checks each archive against the SHA-256 the
index gives, and the signature against the key `frog.lock` pinned. `deploy/frogpkg/` has a commented
configuration of each profile. Nothing is deployed by this repository (see `QUESTIONS.md`, Q4).

## Protocol

**v1** is unchanged: `GET /v1/packages/{name}`, `GET /v1/packages/{name}/{version}.zip`, `GET /v1/search?q=`,
`PUT /v1/packages` (Docs/PACKAGES.md). The index has one more optional field per version, `signature`
(`{algorithm, keyId, publicKey, value}`), which older clients ignore. A publish may carry the header
`Frog-Signature: keyid=…, pub=…, sig=…`.

**v2** lives under `/api/v2` (`GET /api/v2` describes it): package details with each version's yank state, signer,
capabilities and docs status; dependents; `POST …/{version}/yank` and `…/unyank` (scope `yank`, owner); publisher
details with their keys; `POST /api/v2/me/keys` (scope `keys`). Discovery: `GET /.well-known/frogpkg.json`.

## Signatures

A publisher makes a key (`frog key generate`, kept in `~/.frog/keys/default.ed25519`, readable by its owner only)
and registers its public half (`frog key register`, or the account page). From then on:

* `frog publish` signs `frogpkg-sig-v1\n<name>\n<version>\n<sha256>\n` — the name, the version and the exact bytes —
  so a signature cannot be moved to another package or version;
* frogpkg refuses that publisher's unsigned publishes, and signatures made with any key that is not one of theirs:
  a stolen token alone publishes nothing;
* `frog install` checks the signature of every new or changed package and writes the key id in `frog.lock`
  (`"signer": "ed25519:…"`). A later version signed by another key, or no longer signed, is refused until the user
  passes `--allow-signer-change`; an invalid signature is refused whatever the flags. A taken-over account or a
  compromised registry shows up there.

The cryptography is BouncyCastle's Ed25519 (RFC 8032); nothing of it is written here.

## Security

The registry takes archives from publishers it does not trust and serves pages to readers who trust it: class A in
the project's rules. What guards each surface, and the tests that hold it (`Tests/Froglet.Registry.Tests`):

| Surface | Guard | Tests |
|---|---|---|
| Archives | the same extraction as frog: no absolute, escaping, duplicate (case-insensitive) or unportable name (control characters, `<>:"\|?*`, trailing dots, Windows device names), at most 10 000 entries, 50 MiB packed, 200 MiB unpacked, never more read than an entry declares; the central directory read inside the guard | `ArchiveSecurityTests`, `FuzzTests` |
| Pages | every hole of every page HTML-encoded by construction (`Html.Of`), Markdown with raw HTML disabled and links filtered in the syntax tree (`SafeMarkdown`), no image loaded from elsewhere, a Content-Security-Policy without script on the site | `WebSecurityTests` (30 payloads through README, doc comments, keywords, upstream, search) |
| Docs | frog-docs run without a shell, with PATH and HOME only, 60 s, 2 000 files and 50 MB at most, known file types only, links not followed | `SiteTests` |
| Accounts | PBKDF2-SHA256 600 000 iterations, sessions of 256 random bits stored hashed, cookies HttpOnly, SameSite=Strict, `__Host-` and Secure over HTTPS; sign-in limited per address and per account (across nodes) | `WebSecurityTests` |
| CSRF | a token per session (double-submit before sign-in), Origin and Sec-Fetch-Site checked | `WebSecurityTests` |
| Tokens | 256 random bits, stored as SHA-256, scopes, package lists, expiry, revocation, last use | `WebSecurityTests` |
| Paths | blob keys never become paths (each blob is stored under the SHA-256 of its key), docs paths validated, the theme folder bounded | `WebSecurityTests` (12 traversal forms) |
| Names | reserved names and prefixes, owners only, confusable names refused to others | `SignatureAndNameTests` |
| Limits | publishes counted per address before the token is read, and per account; Kestrel limits on bodies, forms, headers | `WebSecurityTests`, `ArchiveSecurityTests` |

Fuzzing: `FuzzTests` mutate archives, package JSON, the lock, the token file, the signature header, Markdown and the
publish route from fixed seeds (`FROGPKG_FUZZ_ITERATIONS` raises the count). It found two defects of the archive
reader that the existing tests had not, now fixed with regression tests.

## Code map

| Piece | Where |
|---|---|
| Options, command line | `Froglet.Registry/RegistryOptions.cs`, `Program.cs` |
| Routes (v1, v2, site, docs), Kestrel limits | `RegistryApp.cs` |
| Publish, tokens, keys, names, yank, the v1 index | `RegistryService.cs` |
| Store (SQLite and Postgres, one SQL), every query | `Store/RegistryDb.cs`, `Store/Repository.cs` |
| Blobs (disk, S3 with SigV4) | `Store/Blobs.cs` |
| Docs jobs, frog-docs, llms.txt | `Docs/DocBuilder.cs` |
| Jobs, mirror, backups, download batches | `Worker.cs` |
| Pages, sessions, CSRF, headers | `Web/Pages.cs`, `Web/Layout.cs`, `Web/WebAuth.cs` |
| HTML and Markdown safety, passwords, secrets | `Security/` |
| Signatures, the doc model (shared with frog) | `Froglet.Packages/FrogSignatures.cs`, `FrogDocModel.cs` |
| `frog doc`, `frog key`, `frog yank` | `Tools/FrogCli/Cli.Registry.cs` |
