# frogpkg — the Froglet package registry and its site

*Branch `feat/frogpkg`, 2026-12-02. The equivalent of crates.io + docs.rs for Froglet. Security class A (the agents'
rules, §5).*

## 1. What exists (read)

- **`Docs/PACKAGES.md`**: the `froglet.fletproj` manifest, `frog.lock` (format 1, SHA-256 integrity, no registry
  URL), resolution, the HTTP protocol **v1** (`GET v1/packages/{n}`, `GET v1/packages/{n}/{v}.zip`,
  `GET v1/search?q=`, `PUT v1/packages`), the defences (capabilities, the 24-hour cooldown, no code at install time,
  hashed tokens, owners, typosquatting, rate limits, licence and upstream).
- **`Froglet.Packages`**: `FrogArchive` (deterministic zip, hostile extraction: paths, duplicates, sizes, 10,000
  entries, 50/200 MiB), `FrogFolderRegistry` (folder storage, `Describe` validates an archive), `FrogHttpRegistry`
  (the v1 client), `FrogRegistryServer` (`HttpListener`, no dependency), `FrogRegistryTokens` (SHA-256, constant-time
  comparison), `FrogRateLimiter`, `FrogNames.AreConfusable`, `FrogResolver` (yank, cooldown), `FrogInstaller`.
- **`Tools/FrogCli`**: `init add remove install update list search publish run registry serve|token`.
- **L20 / D21** (`LILYFRAME_PLAN.md`): a `.lilypkg` registry signed with Ed25519, written in LilyFrame, Postgres and
  file storage, `lilyframe.*` reserved, yank, publisher accounts, a verified badge. LilyFrame's server side does not
  exist yet (decision of 2026-12-01).

## 2. What is missing

A product, not a stopgap: accounts, tokens with scopes and expiry, signatures, yank by the publisher, reserved names,
web pages (home, package, publisher, account), a README rendered safely, docs per version, an AI mode (`llms.txt`,
`.md`), metadata in a database (dependents, downloads, an audit log), CSRF, security headers, fuzzing, mutants.
`frog registry serve` stays the small self-hosted registry without dependencies; **frogpkg** is the product server.

## 3. Choices (each with its default; what belongs to the user is in `QUESTIONS.md`)

| # | Choice | Default taken | Why |
|---|---|---|---|
| F1 | One registry for every kind of package | **Yes**, a `kind` column (`froglet-library` today; `lilyframe-plugin`, `native-c`, `native-rust`, `native-csharp` reserved); one archive validator per kind | one account, one search, one security policy; D21 plugs in as one more kind |
| F2 | Server language | **C# now** (ASP.NET Core / Kestrel, HTML rendered on the server, no JavaScript required); D21 (LilyFrame) once its server side exists | reuses `FrogArchive`, `Describe`, `FrogNames` as they are: client and server validate the same way. The protocol is documented and versioned: rewriting the server changes nothing for clients |
| F3 | Storage and redundancy (**the user's decision, 2026-12-02**: redundant, "millions of users like npm", "a simple option without a big setup, free at first, for example Cloudflare's S3") | **One binary, two profiles chosen by configuration**, with no code change: metadata in **SQLite** or **Postgres** (the same SQL, one dialect); files on **disk** or in **S3 object storage** (Cloudflare R2, AWS S3, Backblaze B2, MinIO…). See §3b | the simple profile fits a small machine and free tiers; the large one adds stateless nodes behind a load balancer |
| F4 | Compatibility | **protocol v1 unchanged** (byte for byte on the index) + **v2** under `/api/v2/`; discovery at `GET /.well-known/frogpkg.json` | no existing client breaks; the index's new fields (`signature`) are optional and ignored by older clients |
| F5 | Signatures | **Ed25519** (BouncyCastle, MIT, managed); the publisher signs `frogpkg-sig-v1\n<name>\n<version>\n<sha256>\n`; header `Frog-Signature` on `PUT v1/packages` | binds the signature to the name and version (no replay on another package). .NET 10 has no standalone Ed25519; no home-made cryptography |
| F6 | What a signature guarantees | once a publisher has a key, **the server refuses their unsigned publishes** (a stolen token alone publishes nothing); the client checks the signature, **pins the key in `frog.lock`** (`signer`) and refuses a key change, or a return to unsigned, without `--allow-signer-change` | a compromised registry can change the index and the archive, but not the key pinned in existing projects (trust on first use, as with SSH) |
| F7 | Verified publisher | a badge set by an administrator (`frogpkg admin verify <publisher>`), dated and logged; a verified domain is a second badge, on the owner (F10: a DNS TXT record, recorded by an administrator on the local network) | the server makes no outgoing request (it listens on 127.0.0.1 only) |
| F8 | Tokens | `frogpkg_` + 256 bits, stored as SHA-256, **scopes** (`publish`, `yank`, `keys`), an optional list of packages, an **expiry** (90 days by default), revocable, last use recorded | least privilege; a CI token does not manage keys |
| F9 | Accounts | PBKDF2-SHA256 passwords with 600,000 iterations; a random `__Host-` session cookie (stored hashed), `HttpOnly`, `SameSite=Strict`, 14 days; CSRF by a synchronizer token plus `Origin` / `Sec-Fetch-Site` checks | OWASP practice, no dependency |
| F10 | Names and owners (**the user's decision, 2026-12-05**: « propriétaire.nom ») | A package is **`owner.name`**, exactly two parts, and that is its import path. The owner is an account or an **organisation** (members publish under it; it always keeps an admin); accounts and organisations share one namespace. `std` and `froglet` belong to the language (nobody, administrators included); `ReservedOwners` (`frog frogpkg frogengine lilyframe lily` and route names) go to administrators only; a new owner that looks like an existing, reserved or language owner (`FrogNames.AreConfusable`) is refused. A **verified domain** is a badge on the owner (TXT `_frogpkg.<domain>` = `frogpkg-owner=<owner> <challenge>`), never part of a name; on the local network an administrator records it. The packages without an owner move by **alias** (`frogpkg admin alias`, `movedTo` in the v1 index): the old name resolves, installs with a deprecation note and is locked under the new one; `frog migrate` rewrites projects. The reserved names and prefixes from before (`lilyframe_`, `frog_`, `froglet_`) hold names without an owner only, and are retired once the migration is done | owners make a name's authority visible (npm scopes, JSR, Go modules) without a deeper hierarchy; look-alikes are checked once per owner, not per package; D21 |
| F11 | README and docs | Markdig with **raw HTML disabled**, URLs filtered in the syntax tree (http, https, mailto, safe relative paths), external images not loaded, `rel="nofollow noopener noreferrer ugc"`; a strict CSP without inline script | XSS impossible by construction, not by a blacklist |
| F12 | Docs per version (**the user's decision, relayed on 2026-12-02**: frog-docs need not generate a site; "a file format that frogpkg can understand and display properly") | A **documentation package** in the archive, under `docs/`: `frogdoc.json`, Markdown pages (symbol links ``[`sym`]``), `api.json` (frog-docs' model, format 1), examples. `frog publish` builds it; the registry **validates it at publish time** (codes FD001-FD009, a clear refusal) and **shows it with its own theme**: pages, the API by module, cross-links, a server-side search, examples. The AI mode comes from the package. The format is frog-docs' `FORMAT.md` (v0 awaited); the registry follows the shape proposed on the `docs-frogpkg` thread | one rendering, safe (no script, sanitized Markdown), and docs readable without the registry |
| F13 | Exposure | listens on **127.0.0.1 only**; any other address needs `--allow-remote`; no service installed | the agents' rules; deployment is a question (Q4) |
| F14 | Yank | `POST /api/v2/packages/{n}/{v}/yank` (and `unyank`), `frog yank`; a yanked version stays downloadable for existing locks and is no longer picked by a range | cargo's semantics |
| F15 | The site's look (asked on 2026-12-03: "a bit dated"; the aim is jsr.io, crates.io, Next.js docs, Starlight) | Rendered on the server, no framework, no CDN; a theme of design tokens shared with frog-docs and frog-site; light and dark; two small scripts that only enrich pages under `script-src 'self'`; Froglet coloured on the server by the compiler's lexer | credibility without weakening the security model: still no inline script, no external request |

## 3b. Two profiles, one binary

| | **Simple (free to start)** | **Large** |
|---|---|---|
| Server | one `frogpkg serve` node (a small VM, or the homelab behind Cloudflare Tunnel) | N identical stateless nodes behind a load balancer |
| Metadata | SQLite (WAL); **online backup to R2** every 15 minutes (`--backup-every`) | managed Postgres (Neon or Supabase free tiers to start, then a primary and replicas); `--db-read` for public reads; migrations under an advisory lock |
| Archives, index, docs | **Cloudflare R2** (10 GB free, free egress) or disk | R2 / S3 |
| `frog`'s reads | served by the node, or **directly by the CDN**: the object store receives a static copy of `v1/packages/<n>` (the index) and `v1/packages/<n>/<v>.zip` on every publish and yank, so `frog install` still works with every node down | a CDN in front of the bucket (Cloudflare, free); the nodes serve only writes, the site and search |
| Sessions, rate limits | in the database (shared by every node); login and publish attempts counted in the database (a brute force cannot spread over nodes); read limits at the edge (CDN, proxy) | the same |
| Jobs (docs) | a `jobs` table, claimed by any node (`FOR UPDATE SKIP LOCKED` on Postgres), retried with a growing wait | the same, with dedicated `--worker` nodes if needed |
| Download counts | aggregated in memory per node, written in batches every 30 s (`downloads_daily`) | the same |
| Cache | index: `ETag` + `Cache-Control: max-age=60`; archives: `immutable`, one year | the same |

What lets it scale without a rewrite: no state a node keeps in memory matters, archives are immutable and named by
their version (and checked by their SHA-256 on the client), the index is static and served by a CDN, and SQLite and
Postgres run the same SQL. `deploy/frogpkg/` holds both configurations, commented; nothing is deployed (Q4).

## 4. Architecture

```text
Froglet.Packages/   (client and shared rules)  FrogSignatures · FrogDocModel · FrogDocPackage · FrogHttpRegistry (+v2, signatures)
Froglet.Registry/   (the frogpkg executable, ASP.NET Core)
  RegistryApp.cs    routes: protocol v1 (compatible), v2 (JSON), discovery, the site, the docs; Kestrel limits
  RegistryService   publish, tokens, keys, names, yank, the v1 index
  Store/            RegistryDb (SQLite | Postgres, one dialect, migrations), Repository, blobs (disk | S3 signed with SigV4)
  Security/         passwords, secrets and scopes, SafeMarkdown, Html (encoding by default)
  Web/              pages, layout, sessions and CSRF, security headers, the theme and scripts (Assets/), the highlighter
  Docs/             DocBuilder (documentation packages rendered, search), llms.txt
  Worker.cs         jobs (docs, the static mirror), backups, download batches
Tools/FrogCli/      frog doc [--json] · frog key · frog yank · signed publishing
Tests/Froglet.Registry.Tests/   protocol, pages, security, seeded fuzzing, end to end, mutants.py
```

## 4b. Runnable examples (2026-12-03)

A `froglet run` fence in a README or docs page is an example the reader can run in the browser with the package
plugged in; `frog publish` runs each one first and refuses a wrong output, so the output shown is the code's. The
playground is "smart" (the user's word): a page view loads nothing (the playground is named in a meta tag, the Run
bars are revealed by `app.js`, the Run button says what the first run downloads); the first Run loads the runtime,
its worker and the package's closure in parallel, digest-checked; the editor is the code block itself
(`froglet-code.js`, a text area over the highlighted code, no frame and no third-party code; completion from the
runtime's language server), and after a run each line shows the values it computed (the compiler's and the VM's
bounded trace); one runtime per page serves every example; everything is fetched from fingerprinted, immutable URLs
(`/run/b/{build}/`). The runtime frame comes from a run origin, another host than the registry's (a real origin: its
worker starts and the cache holds; the registry's cookies stay out of reach), still sandboxed; the host page and it speak
`froglet-embed/1`
(`Docs/froglet/embed-protocol.md`). The registry never runs package code.

### Later: running an unmodified example without the compiler (the user's question of 2026-12-03)

Today Run and Edit download the same 1.88 MB (Brotli) once for every page of the site: about 1.3 MB is .NET's
browser runtime and class libraries (`dotnet.native.wasm` 421 KB, `System.Private.CoreLib` 410 KB, the JS glue 103 KB,
`System.Text.RegularExpressions` 95 KB, then Text.Json, Linq, IO.Compression, Uri, Numerics: 10 to 32 KB each), 511 KB
is Froglet's compiler and VM, 56 KB the playground and its language server. The build already trims fully, uses
invariant globalization and timezones and relinks the runtime with `-Oz`.

What would make a first Run of an unmodified example cost tens of kilobytes: compile each example when the version is
published, and send the browser only what runs it. The measured way is "route 2" (`Web/FrogletWasmRoute2`): Froglet's
C backend emits C, Emscripten compiles it with `froglet-rt.c` to wasm, about 6 KB of wasm and 3 KB of glue in Brotli
for a benchmark kernel. Missing before it can serve examples: the C backend emits 5 of the 24 benchmark kernels (no
package imports, a subset of strings and collections); the values of a run need a trace in the C runtime (or are
computed at publish time by the VM and shipped as data, signed with the documentation package); the registry must
build the wasm itself (it never runs package code; compiling is not running, but Emscripten on the server is a new
dependency) or check one built by `frog publish` (a wasm module given only print and a clock has no other power).
Edit keeps loading the compiler, for the language help. Smaller steps, each measured by the budget test of
`runnable.mjs`: Regex out of the compiler and the language server's interface reader (95 KB, about ten patterns to
hand-write), a run-only assembly without the language server (part of the playground's 56 KB and of Text.Json).

### Later: live preview and third-party embed (not built; the user's direction of 2026-12-03)

What is ready:
- **Pluggable outputs.** Run events (`started`, `stdout`, `stderr`, `diagnostics`, `exit`) go to a surface behind
  `registerSurface(name, factory)`; the console is one. An example names its surface on its fence
  (`surface=…`); an unknown one is shown as not runnable, so pages written for a preview already parse.
- **Run-on-edit.** A new `run` cancels the one in progress (`reason: "cancelled"`); the host debounces edits
  (`data-run-on-edit`, 400 ms).
- **The embed is a contract.** `froglet-embed/1`: versioned messages, one parser shared by both sides and tested on
  seeded random input, a stable `/run/` address beside the immutable one, a module (`enhance()`) for other sites.

What is missing:
- **A preview surface.** Most likely a third sandboxed frame the browser draws (LilyFrame's web target renders pages
  as real DOM, lilyframe `docs/spec.md` §1.2), with the Froglet logic in WASM; or a canvas from `Web/FrogStudioWeb`
  (the engine on browser-wasm, WebGL2). It needs run events beyond text (a page tree, frames), so a
  `froglet-embed/2` or new event kinds; FrogLight (Rust) has no WASM target.
- **More than one file** in `run` (the shape `files: {}` is there; the runtime takes `main.flet` only).
- **Third-party sites.** `frame-ancestors` stays the registry's own origin. Opening it, public hosting of the
  playground and a licence for embedding are the user's decisions; then a site needs only the module and the frames.

## 4c. AI skills in packages (2026-12-06)

The user asked for packages to carry skills an AI coding agent loads, defended against hostile ones, in six layers:
text only; checked at publish; everything visible on frogpkg; off by default and enabled per project after reading
(the lock pins each accepted skill by hash); provenance (signature, cooldown, yank, reports, quarantine); generated
from the API docs by default. Built on `feat/ai-skills`; the user-facing account is PACKAGES.md and FROGPKG.md,
"AI skills".

Decisions:
- **One rule set, two places.** frog and frogpkg run the same checks (`FrogAiSkills`, `FrogAiRules`, rules version
  1), at pack, publish, install, enable and export. A registry therefore cannot exempt one archive: a contested
  refusal goes to the administrators (`frogpkg admin ai refusals`), and a false positive is fixed in the rules.
- **Two families refused, the rest flagged** (the user, 2026-12-06): downloading and running code or turning
  confirmations off (FAI011), and reading or sending credential stores (FAI012), plus everything that hides text
  from a reader. Other findings are published, shown, and accepted with `--accept-findings` when enabling.
- **Normalise, then match.** Patterns run on the raw text, on a folded copy (confusables, width, leet, letters
  spelled one at a time, split words) and on decoded copies (percent, entities, escapes, base64, hex, ROT13, nested
  to depth 4, also in place within a line). Fuzzed with the bypasses a publisher would try.
- **Generated skill checked, not declared.** `ai-skills/generated/api.md` (`frog-api/1`) is a pure function of
  `docs/api.json` and the manifest; the registry makes it again and refuses a copy that differs (FAI030).
- **The guard.** frog, never the package, wraps each package's exported skills in fixed English text between
  `BEGIN/END THIRD-PARTY SKILL <nonce>` (48 random bits per export that changes a skill); look-alikes refused.
  Only in the body an agent loads on use, once per package; header about 90 tokens, footer about 11, held by a test.
  It lowers the risk and is no guarantee.
- **Lock format 2** (shared with the other lots that add fields): `aiSkills` per package; a lock without the new
  fields is written as format 1, byte for byte as before.
- **Auto-quarantine** (the user, 2026-12-06): three reports since the last release, from three distinct accounts
  at least 7 days old, not owners, from three distinct addresses; reports limited to 10 a day per account; the
  owners notified (`/api/v2/me/notifications`; frogpkg has no mail); administrators hold and release directly.
- **Later:** the AI tab of the package page (with the new site), notifications shown on the site, a review by a
  model at publish (needs the user's approval to call an external service).

## 5. Security (class A): what is tested before the merge

Extraction (zip slip, bombs, sizes, duplicates, links), package JSON (seeded fuzzing), XSS (README, docs, manifest
fields), authentication (tokens, scopes, expiry, sessions), CSRF, path traversal (`/docs`, archives), rate limits,
typosquatting, reserved names, signatures (forged, replayed, another key, missing once a key exists), AI skills (the checks fuzzed for bypasses, the guard, reports and quarantine). Mutants on the
security files. An independent review after the merge, on master (the agents' rules, §5).
