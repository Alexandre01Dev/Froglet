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
| Readers | Home (search, recently updated, most downloaded), package pages (README rendered safely, versions, dependencies, dependents, capabilities and what changed since the previous version, the terminal commands it provides with the `frog tool install` line and their sandbox (`ffi` marked « native code », which asks before it runs), licence, upstream, size, SHA-256, signature, yanked and cooldown state), publisher pages (verified badge, signing keys, packages) |
| Docs | each version's **documentation package** (`docs/` in the archive: `frogdoc.json`, Markdown pages, `api.json`, examples), validated at publish time and shown by the registry: guide pages, the API by module with links between symbols, a search, the examples |
| AI agents | `/llms.txt` for the registry, `/docs/<p>/llms.txt` per package, and per version `llms.txt`, each page's `.md`, `api.json` as shipped and `api.md`; the packages' [AI skills](#ai-skills), reviewed, served as plain text, reportable |
| Publishers | Accounts, API tokens with scopes (`publish`, `yank`, `keys`, `read`), an optional list of packages (`acme.*` for an owner's) and an expiry; Ed25519 signing keys; owners; yank and restore |
| `frog` | Protocol v1 unchanged (any frog speaks to frogpkg), plus `frog key`, `frog yank`, signed `frog publish`, signatures checked and pinned in `frog.lock`, `frog doc --json` |
| Operators | One binary, SQLite or Postgres, disk or any S3 bucket, a static mirror of v1 for a CDN, backups, jobs shared by every node, health and readiness routes; a private mode where reading needs a token (`--private`) |

## The site

Written in Froglet: components in `.fletx` and one MOSS style sheet (`Froglet.Registry/Web/Ui/`), rendered on the
server by LilyFrame's FletServerPage, without a framework, a CDN, or any external font or script. The pages are
ready HTML at the first byte and work without script, which a site for a package registry needs (search engines,
`curl`, readers who block scripts) and which keeps the CSP strict. `site.moss` holds the design tokens (type, an 8 px
space grid, radii, motion, zinc neutrals with frog green as the accent only, syntax colours) — the same tokens as
frog-docs' theme and frog-site's — then the components; MOSS compiles it once at start-up, served as
`/static/site.css` with its hash in the URL. The pages read models built in C# (`Web/SiteModels.cs`, `Web/Pages.cs`):
counts, dates and addresses formatted and checked there, the components only lay them out; a publisher's Markdown
reaches them as a tree of a closed list of kinds (`SafeMarkdown.Model`), never as HTML. Building the registry needs a
LilyFrame checkout (`LILYFRAME_ROOT`) for the Froglet web compiler and MOSS. Light by default, dark by
`prefers-color-scheme` or the reader's toggle, AA contrast, down to 360 px, reduced motion respected. `theme-init.js` and `app.js` only enrich pages (copy buttons, the theme toggle, `/` and
Ctrl+K to search, suggestions under both search boxes); every page works without them, and they build elements
without HTML strings. The suggestions are `GET /search/suggest?q=` (JSON: the query as read, cut to 200 characters,
and the search's first 8 hits in its order, each with its name, latest version and description); the boxes become
ARIA comboboxes (arrows, Enter opens the package, Escape closes), each option a copy of the list's hidden
model option, filled as text. The CSP allows scripts, styles and images from the site's own files
only (`script-src 'self'`, nothing inline, no `eval`), and requests to the site only (`connect-src 'self'`).

Code is coloured on the server, in a README's code blocks (by the block's info string: an id, an alias or an
extension) and in the Code tab (by the file's name, then its extension, the language named above the file). Froglet
and its variants (`.flet`, `.fleti`, `.fletx`, `*.web.flet`...) go through the compiler's own lexer (`Web/Ui.cs`,
`FrogletHighlighter`). Every other language goes through its TextMate grammar (`Web/Highlight`): Froglet's languages
of `Editors/Languages/*/language.json` with their grammars from `Editors/VSCode/syntaxes` (MOSS, project.pad; a
language without a grammar is coloured from the comments and quotes its language.json declares), and those of
`Web/Grammars/languages.json`: JSON, JSON with comments, TOML (the registry's own grammar), Markdown (with the
languages of its code blocks), C, Rust, shell, PowerShell, Python, JavaScript, TypeScript, CSS, XML, INI, diff, C#,
Lua. The third-party grammars are the files Visual Studio Code ships, listed with their upstream commit and licence
in `Web/Grammars/THIRD-PARTY-NOTICES.txt`; all are built into frogpkg.dll. The grammars run on .NET's `Regex`, not
Oniguruma: `Oniguruma.Translate` rewrites what the two read differently (`\h`, possessive quantifiers, `{,n}`,
nested and POSIX classes, `(?m)`, named groups numbered in order, `$` before the line's end, `\g<name>` inlined two
levels deep), and a pattern .NET cannot read (`\K`, `\X`, absent operators, class intersections) drops its rule,
which colours less, never wrongly. A publisher's file is untrusted: every match has a
40 ms timeout, a text 400 ms in all, a line past 4,000 characters and a text past 64 KB stay plain, and a rule that
makes no progress is stepped over; past a limit the rest is plain, and the pieces always put back the text exactly.
Scopes become a dozen kinds (keyword, string, number, comment, type, function, punctuation, constant, heading,
strong, emphasis, deleted), coloured by the `syn*` tokens of each theme, light and dark.

Package pages have tabs (Readme, Code, Versions, Dependencies, Dependents, AI skills when the version has some, Docs)
and a side card, as npm's: the `frog add` line, and for a package with commands the `frog tool install` line; the
repository and homepage of its manifest (`repository`, `homepage`), links only when they are http(s) addresses (with
`rel="nofollow noopener noreferrer"`), plain text otherwise; the weekly downloads (the last seven days) and a chart of
the last 12 weeks, each bar one of nine heights of the busiest week shown (style variants, no number written into the
page), its count in its title; signature, publisher, licence, capabilities, upstream, size, SHA-256, docs, owners,
keywords; for a package with commands, each command and what it does, and its sandbox, one line per key with what it
grants in words (`nothing` when it grants nothing). A version that ships or builds native code (`ffi`, native
libraries) carries a « native code » badge beside its name. Above the README, what changed since the previous
version also lists the commands added and removed and every sandbox grant the commands gain (`fs cwd`, `net host`):
an update that reaches further says so before it is installed. Cards carry a « commands » badge, the command names in
its title. `GET /api/v2/packages/{name}` gives each version's `repository` and `homepage`. Every tab shows the version
chosen in the version menu, which keeps the tab (and the Code tab's file) from one version to another; the side card's
Source is the tag and commit the version was published from (Docs/PACKAGES.md, `source`), a link to that commit on
GitHub, GitLab or Codeberg, text elsewhere; the v2 API gives it as `source`.

READMEs and docs pages are Frogdoc Markdown (Docs/FROGDOC-MARKDOWN.md): CommonMark with GitHub's tables, the
package's own images (a README's from `/packages/{name}/{version}/assets/{path}`, checked by their first bytes, served
inert and cached for good), admonitions (`> [!NOTE]`), tabs (`:::: tabs`), badges drawn from their text
(`![build: passing](badge:ok)`, `![](badge:version)`) and titled code blocks; never HTML, a script or a file from
elsewhere. Docs pages have three columns (navigation,
content at 75 characters, On this page). `Web/frog-docs-style.css` is the same design for frog-docs' own
`assets/style.css`, proposed on the `docs-frogpkg` thread.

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
| `--backup-every` | — | minutes between SQLite backups to the blob store |
| `--open-registration` | off | accounts are created by an administrator until moderation exists |
| `--no-worker`, `--no-mirror` | | a node that serves only; no static copy of v1 in the bucket |
| `--private` | off | reading needs a token: see [Private registries](#private-registries); implies `--no-mirror`, refuses `--archive-base`, `--playground` and `--open-registration` |

Every option also reads `FROGPKG_<OPTION>` (`FROGPKG_DB`, `FROGPKG_BLOBS`…). `frogpkg help` lists the admin
commands: `user add`, `token add`, `verify`, `reserve`, `org`, `alias`, `domain`, `jobs`, `audit`, and `frogpkg backup`
([Owners](#owners) covers `org`, `alias` and `domain`). `RegistryOptions.LegacyNames` (no command-line switch, off)
lets new packages take a name without an owner again; only the tests turn it on.

### Reservations of names from before owners

`reserve` takes a name or a prefix ending in `*`: `frogpkg admin reserve 'frog_*' --owner frogengine` gives every new
`frog_` name to that publisher and refuses it to everyone else, administrators included; an exact reservation, then the
longest prefix, decides. The built-in prefixes `frog_`, `lilyframe_` and `froglet_` (and the names in
`ReservedNames`) are kept for administrators. All of this concerns **names without an owner** only: with owners, a
name is held by its owner, and `frogengine.*` is the organisation `frogengine`'s. They keep working while packages
without an owner exist, that is until the migration below is complete; then they are retired: the `reserve` command,
the `reservations` table, `ReservedNames` and `ReservedPrefixes` go, and `ReservedOwners` (below) is what remains.
An exact reservation of an `owner.name` still refuses that name to the owner's other members until then.

Reservations are matched letter for letter today, which is enough for the project's registry on the local network,
where accounts are by invitation (the user's decision of 2026-12-05). The look-alike check (`FrogNames.AreConfusable`)
only compares a new name with packages that already exist, so `fr0g_gpu` or `1ilyframe_core` is refused once
`frog_gpu` or `lilyframe_core` is published, not before: until then, anyone may take the name that imitates it.
**Before any public registry**, the reservation check will compare normalised names instead, keeping `_` as the
boundary of a prefix: case ignored, `0` read as `o`, `1` as `l`, `-` as `_`. Then `frog_*` refuses `fr0g_gpu` to
others from the start, while `froggy` stays free, because without the `_` it is not under the prefix.

## Owners

A package is named `owner.name` ([PACKAGES.md](PACKAGES.md#package-names)). The owner is an **account** or an
**organisation**; both share one namespace. A new `owner.name` is published by the account `owner`, or by a member
of the organisation `owner`; so is every later version. The per-package owner list (`package_owners`) governs only
the packages without an owner. A name without an owner is refused for a new package (`has no owner`); an existing
one keeps publishing until it is moved.

**Owners nobody takes.** An account or organisation name is refused (sign-up, `user add`, `org add`) when it is:

* `std` or `froglet`, the language's (to everyone, administrators included; no package can be published under them);
* one of `ReservedOwners` (`frog`, `frogpkg`, `frogengine`, `lilyframe`, `lily`, and route names such as `admin`,
  `api`, `docs`), unless an administrator creates it;
* taken by an account or an organisation;
* the name of a package without an owner, or of an alias: `import paged_map.…` would then read two ways;
* a look-alike (`FrogNames.AreConfusable`: a typo, `0`/`o`, `1`/`l`, a dropped `_`) of an existing owner, of the
  language's owners, or (unless an administrator) of a reserved owner. Two owners never look alike, so
  `alice.json` beside `bob.json` is no typosquatting, and package names need no look-alike check of their own.

**Organisations.** `frogpkg admin org add <name> --admin-user <account> [--display "Name"]` creates one with its
first admin; `org member <org> <account> [--role admin|member]` adds a member or changes a role; `org remove <org>
<account>` removes one; `org show <name>` lists members, badge and packages. An organisation always keeps an admin:
the last one can be neither removed nor made a member. Members publish under the organisation; admins manage it.

**Verified domains.** A domain is a badge on the owner, never part of a name. `frogpkg admin domain claim <owner>
<domain>` makes a fresh challenge and prints the record to create: a TXT record at `_frogpkg.<domain>` whose value
is `frogpkg-owner=<owner> <challenge>` (owner and challenge, so a record made for one owner proves nothing for
another; `RegistryService.DomainRecordMatches`). A new claim drops the previous badge. The registry on the local
network makes no outgoing request: an administrator reads the record (`dig +short TXT _frogpkg.example.com`) and
records the result, `frogpkg admin domain verified <owner>` (or `unverified`), kept as `admin:<who>`. A public
registry would read the record itself (`dns`) and check it again from time to time.

**Aliases: moving the packages that have no owner.** `frogpkg admin alias <old> <owner.name>` makes an old name stand
for an existing `owner.name` package. From then on:

* `/v1/packages/<old>` keeps its versions (frogs from before owners still install them) and gains `movedTo`; frog
  resolves the new package for the old name, warns that it is deprecated, and pins the canonical name in `frog.lock`;
* nothing more is published under the old name, and no new version may depend on it (the refusal names the new one);
* an alias is one step: its target exists, has not moved, and no name points at the alias itself.

**Moving the project's packages.** The packages published before owners (lilyframe_webview, lilyframe_jsbridge,
paged_map, paged_list, paged_queue, file_storage, bounded_cache, append_log, block_storage, byte_buffer, lz4_block)
move to the organisation `frogengine`, one at a time and in dependency order (leaves first):

1. `frogpkg admin org add frogengine --admin-user <publisher>` (once; `frogengine` is a reserved owner);
2. in the package's sources: `frog migrate --owner frogengine` (the `name` line and its own imports; its dependencies
   already moved are rewritten too), raise the version, `frog publish`: a new signature over the new name, since a
   signature binds the name;
3. `frogpkg admin alias <name> frogengine.<name>`;
4. projects run `frog migrate`.

Once every package has moved and the projects that matter have migrated, the reservations above are retired.

**API.** `GET /api/v2/owners/{name}`: `name`, `kind` (`user` or `organisation`), `displayName`, `verified`, `domain`
(`{name, verifiedAt, by}` once verified, else null), `members` (`{name, role}`), `packages`. `GET
/api/v2/packages/{name}` gains `owner` (null without one), `movedTo` and `aliases` (the old names pointing at it).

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
configuration of each profile. There is no public registry yet, and frog has no
address of its own: `frog setup --only registry --registry <https address or folder> --yes` names yours.

## Protocol

**v1** is unchanged: `GET /v1/packages/{name}`, `GET /v1/packages/{name}/{version}.zip`, `GET /v1/search?q=`,
`PUT /v1/packages` (Docs/PACKAGES.md). The index has one more optional field per version, `signature`
(`{algorithm, keyId, publicKey, value}`), and one at its top, `movedTo` (the `owner.name` an old name now stands
for, [Owners](#owners)); older clients ignore both. A version also lists, when it has them, `commands`
(`[{name, description}]`) and `sandbox` (key → values), read from its archive's manifest by the registry, which
refuses a command whose entry function is missing, not exported or of the wrong shape; search hits carry the
commands' names. The page's « what changed » lists commands added or removed and sandbox entries widened, as
`frog tool update` asks about them. A publish may carry the header
`Frog-Signature: keyid=…, pub=…, sig=…`.

**v2** lives under `/api/v2` (`GET /api/v2` describes it): package details with each version's yank state, signer,
capabilities and docs status; dependents; `POST …/{version}/yank` and `…/unyank` (scope `yank`, owner); publisher
details with their keys; `POST /api/v2/me/keys` (scope `keys`). Discovery: `GET /.well-known/frogpkg.json`.

## Packs

A pack (Docs/PACKAGES.md, "Packs") is stored as kind `froglet-pack`; a package keeps the kind its first version had.
Its index entry carries `"kind": "pack"`, and its members are its `dependencies`, so an older frog installs them.
Before storing one the registry runs the same checks as `frog publish` (`Froglet.Packages/FrogPackRules.cs`): no
`.flet` or native file in the archive; each member published under the name written (an alias is refused), with a
version its range takes that is not yanked; the members resolvable together; the pack's `capabilities` line covering
everything they bring. A refusal is a 400 that says which member and why.

What the page needs, in `GET /api/v2/packages/{name}`:

* `pack` (null for a library): what the latest version brings today, `{version, capabilities, members, brings,
  error}`. Each member is `{name, range, resolved}`, `resolved` being `{name, version, kind, capabilities, signer,
  owner, publisher, yanked, young}` for the newest version its range takes (`young`: published within the cooldown,
  so `frog add` asks before taking it); `brings` lists, in the same form, what the members depend on in turn; `error`
  says why the members no longer resolve together, and nothing is resolved then.
* each version's `members` (null for a library): `{name, range}` as that version's manifest asks.
* `GET /api/v2/packages/{name}/dependents` gives each dependent's `kind`, so a member's page can list the packs that
  bring it apart from the libraries that use it; search hits carry `kind: "pack"` for a pack.

The site shows it (`PackPageTests`): a pack's page carries a `pack` pill, and its Dependencies tab becomes Packages,
for the version chosen in the version menu: what a pack is and the `frog add` line, then each package with the range
the pack asks, the version that range takes today and who published it, signed or not, yanked, within the cooldown,
a pack itself, and the capabilities it declares; then, under Also installed, what those packages depend on in turn.
When they no longer resolve together the tab says why, and the packages have no version. A package's Dependents tab
lists the packs that bring it (In packs) apart from the packages that use it (Used by); cards in search and on the
home page mark packs. The tab and the API's `pack` are both written from `RegistryService.PackOfAsync`.

## Documentation packages

A library's docs travel in its archive under `docs/` (`Froglet.Packages/FrogDocPackage.cs`):

| File | What |
|---|---|
| `docs/frogdoc.json` | `{"format": "frogdoc/0", "package": {name, version}, "pages": [{path, title}…], "api": "api.json", "examples": [{path, title}…]}`: the pages in navigation order |
| `docs/*.md`, `docs/**/*.md` | the pages; a link to a symbol is `[`json.quote`]` or `[text](sym:json.quote)`; relative links go to other pages, examples and images of the package only |
| `docs/api.json` | the symbols in frog-docs' common model (`frog-docs-model/1`), from the sources by the parser |
| `docs/examples/*` | examples, shown and served as text |
| `docs/**/*.png` (jpg, gif, webp) | images pages may show; never SVG |

`frog publish` makes it (api.json always regenerated; `frogdoc.json` unless the project writes its own; the README as
`index.md` when there is no `docs/index.md`) and checks it exactly as the registry will; `frog doc` writes it to
`.frog/doc`. The registry refuses an invalid package with its code (FD001 no manifest … FD009 another package's
docs) and the reason, and renders a valid one in a job. The format is frog-docs' (`FORMAT.md`); until its v0 is
published, frogpkg reads the shape agreed on the `docs-frogpkg` thread.

### Generating pages with the self-hosted frog

From the repository root, try the [receipt library](../Examples/modular/library-doc/README.md):

```sh
frog doc Examples/modular/library-doc --frogpkg -o .frog/receipt-doc
frog translate Examples/modular/library-doc/README.md --from froglet --to Examples/modular/library-doc/receipt.fgram
frog doc Tools/FletSelfHost/Bundled/froglet.grammar/froglet.fgram --examples --filter loop
```

Open `index.md` in the generated folder to see the same call in two tabs.
`library/` describes public modules, `components/` describes exported screen
components, and `languages/` contains the `.fgram` guide, the compiler's
Froglet, Fletx and Moss references and registered project languages.
`*-examples.md` groups checked examples by task when the grammar supports
generation. The page states which checks ran. A syntax check does not verify
types. Generating the package runs neither examples nor kernels.

The **Code language** search starts with Froglet. Pick a language to switch
compatible examples together. The choice is kept for that package version
in the current tab. **Reference** and **Examples** open the corresponding
guide pages. The original code stays available in each example's tabs.
Without JavaScript the page shows every variant under its label.

To prepare translations using another publisher's language, unpack a trusted
public bundle in a separate folder and run:

```sh
frog doc my-library --frogpkg --language-bundle path/to/bundle -o staging/docs
```

Choose an empty staging directory or a previous documentation package. The
command replaces the contents of a generated package, including obsolete
pages. Keep your source files elsewhere. The writer checks for symbolic
links in the output path and directory, including Windows reparse points.
On Unix it also refuses files with multiple hard links. Use a directory that
no other process can change while the command is running.

The folder must have `language.json` with `analyzer: "workbench"`, a matching
language id and a `workbench.grammar` file. Only declarative grammars without
kernels, runtimes or library calls qualify. Repeat `--language-bundle` for
more translations (eight example tabs total). Put the language id in the
package name, keywords or description so registry search can find it. The
site displays at most eight results at a time. References from another
package are for reading; only translations verified and shipped with the
current guide can replace its examples.

For projects with screens or registered languages, `frog doc` adds these
pages automatically unless `docs/frogdoc.json` supplies custom navigation.
`--frogpkg` also works for other libraries and appends generated pages to a
copy of custom navigation. `--json` alone still gives the API model.
Choose a dedicated output folder: subsequent runs replace its contents.
To prepare a package for the registry, use this output as `docs/` in a
staging copy. Publishing regenerates `api.json`; keep any essential usage
notes in the Markdown pages too.

`frog translate` prints Markdown to standard output. It keeps the original
code, including a `run` flag, and adds a tab only when it can translate the
operations and verify the result. The Froglet adapter currently covers a
subset of expressions, imports and calls. Incompatible blocks and existing
tabs stay intact. If no block can be translated, the standalone command
fails without printing a partial page. Reverse the languages with
`--from path/to/source.fgram --to froglet` to translate a guide written
in the other language.

## Runnable examples

A package's README and docs pages may mark examples readers can run in their browser, with the package plugged in
(the user's decision of 2026-12-03):

````markdown
```froglet run
import json.{field};
print(field("city", "Lyon"));
```

```output
"city": "Lyon"
```
````

- **Checked by the author.** `frog publish` runs every `froglet run` block against the package about to be published,
  in the same kind of project the browser uses, and refuses one that does not compile, fails, or prints something
  else than its `output` block — like cargo's doc tests. The output a page shows next to Run is the output the code
  gives. The registry never runs package code.
- **Nothing loads on a page view.** The page shows the highlighted code and the expected output, and names the
  playground in `<meta name="froglet-run" content="/run/b/{build}/">`; the site's `app.js` reveals the Run bar
  ("Run · 1.4 MB": what the first run downloads). No request more than a page without examples.
- **Run loads what running needs**, once per page and in parallel: `froglet-runnable.js`, the code block
  (`froglet-code.js` and its stylesheet, a few kB), the runtime frame, the .NET runtime and its worker, the version's
  closure. The output appears under the block. Every example of the page shares that runtime; Stop or a time limit
  replaces its worker.
- **The values of a run.** After a run, each line shows at its end, greyed, what it assigned (`i = 9 ×10` in a loop:
  the last value and the number of passes; a click lists the values) or, on a line that assigns nothing, what its
  expression computed. The compiler and the VM provide them (a bounded trace, `FletValueTrace`), not the output. They
  are text only, marked stale as soon as the code changes; `values=off` on a fence turns them off for that example.
- **Edit is the block itself**: a click into the code (or Edit) turns the highlighted block into its editor, with the
  same font, colours and tokens, so nothing moves and nothing flashes. No frame, no third-party code, nothing more to
  download than Run: line numbers, Tab and Shift+Tab, indentation on Enter, closing brackets, undo and redo,
  Ctrl+Enter to run, the compiler's errors underlined (their message on hover), completion from the runtime's
  language server. One editor at a time.
- **Cached once per build.** Pages load the playground from `/run/b/{build}/` (the build id changes with any of its
  files), served `immutable` for a year; archives are immutable by version.
- **The runtime frame** (`runtime.html`) comes from the **run origin**, another host than the registry's
  (`--run-origin https://frogpkg-run.example`; on a local registry, `http://run.localhost:{port}`): a real origin, so
  their worker starts and their files stay in the HTTP cache, and not the registry's, so its cookies, storage and
  pages are out of reach. They stay sandboxed (no navigation, popups or forms); the run host serves only the frames'
  files, the runnable API and the archives, and only the registry may frame it. A public registry without
  `--run-origin` keeps its examples static. The registry's cookies are host-only (no `Domain`; `__Host-` under
  HTTPS), so a run origin on a subdomain of the registry gets none of them; another site is stronger still. The page and the frames speak `froglet-embed/1`
  (`Docs/froglet/embed-protocol.md`). The runtime frame gets the version's closure from
  `GET /api/v2/packages/{name}/{version}/runnable`
  (the packages resolved as frog resolves them, with the integrities their index publishes), downloads the archives,
  and hands them to the Froglet playground's runtime, which checks each against its integrity and unpacks it as an
  install does into .NET's in-memory file system (`FrogRunnableWorkspace`). `import json` then resolves as for an
  installed package; the language server sees the same files. Runs keep the playground's budgets (instructions,
  5 s, an output cap).
- **Pure Froglet only.** A package that declares a capability or ships native libraries shows its examples with the
  reason it cannot run there.
- **Hosting.** `--playground <dir>` names the published playground (`dotnet publish Web/Froglet.Playground.Wasm -c
  Release`, its `wwwroot`), served by the registry itself: no CDN. Without `--playground`, examples stay static.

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

## Private registries

`frogpkg serve --private` hosts packages only some people may read (a company's, a team's):

```bash
frogpkg serve --private --allow-remote --public-url https://pkg.example.com
frogpkg admin token add ci --scopes read --packages acme.*      # reads acme's packages, nothing else
frogpkg admin token add alice --scopes publish,yank,keys         # publishes, and reads what it may publish
```

* Every route of the protocol (`/v1`, `/api`) needs `Authorization: Bearer <token>`: none, or an unknown, expired or
  revoked one, answers `401` with « reading it needs a token. Run: frog login <registry-url> ». A token reads with the
  `read` scope or the `publish` scope (a publisher reads what it may publish); a token with neither answers `403`.
* A token's package list (`a`, `acme.*`) limits what it reads: a package outside it answers `404`, the same answer as a
  name that does not exist, so a token learns no private name it was not given. Search and dependents list only the
  packages it covers; a route about no package in particular that would list names (a publisher's page) answers
  `403` to a limited token.
* The site, the docs and `llms.txt` need a signed-in account (anything else redirects to `/login`); a signed-in account
  sees every package. `/healthz`, `/readyz`, `/.well-known/frogpkg.json` (which says `"private": true`), the login and
  registration pages and `/static` stay open.
* Nothing hands an archive out behind the gate: `--private` turns the static mirror off, and refuses `--archive-base`
  (a public bucket) and `--playground` (runnable examples load archives without a token). Answers carry
  `Cache-Control: private` and no CORS header.
* `--private` refuses `--open-registration`: every account reads, so an account anyone may create would open the
  registry to anyone.
* The site's session cookies are HttpOnly and SameSite=Strict, unsafe methods check the origin, and the protocol
  routes take a token only (never a cookie): another site can neither read a private page nor act for a signed-in
  reader.

On the reader's side, `frog login https://pkg.example.com` stores the token for that address only, and a project names
the registry under `registries` (PACKAGES.md, [Private libraries](PACKAGES.md#private-libraries)). `frog registry
serve --private` gives the same to a folder registry served by frog itself, with tokens of `--scope read`.

## AI skills

A package may carry AI skills (`ai-skills/*.md`): text an AI coding agent reads to use it. They are untrusted
third-party text, so frogpkg checks them, shows them and lets readers report them; frog keeps them off in a project
until the user reads and enables one ([PACKAGES.md, AI skills](PACKAGES.md#ai-skills)).

**At publish.** The registry runs the same checks as `frog publish` (`FrogAiSkills.Review`, rules version 1),
with the package's upstreams, repository and the registry's own address as the hosts a skill may link to, and makes
the generated skill again from the archive's `docs/api.json` (FAI030 when the copy differs). A refused skill refuses
the publish: 400 with each code and line, and an `ai-refused` entry in the audit log
(`<name>@<version>`, `<path>:<code>@<line> …`). A published version's review — origin (`generated` or
`hand-written`), SHA-256, description, globs, every finding with its severity — is stored with it
(`skill_reviews`), and the v1 index gains an optional `ai` list per version:
`[{"name", "origin", "sha256", "findings", "quarantined"}]`. Older clients ignore it.

**Visible.** `GET /api/v2/packages/{name}/{version}/ai` lists the skills with their review, whether they are held
back and why, the number of reports, and — when the previous version had a skill of that name with other bytes —
that version and the difference as typed lines (`[{"kind": "added"|"removed"|"context", "text"}]`). `GET /api/v2/packages/{name}/{version}/ai/{skill}` serves a skill's text as
`text/plain; charset=utf-8` with `X-Content-Type-Options: nosniff` and `Content-Security-Policy: default-src 'none';
sandbox`: read as its bytes, never rendered. The package page has an "AI skills" tab for a version with skills (`?tab=ai`, Web/Ui/ai.fletx): each skill's origin, hash, findings, quarantine and reports, the difference with the previous version as coloured lines, a link to its text and the `frog ai enable` command; the publisher's words are text, never markup.

**Reports.** `POST /api/v2/packages/{name}/{version}/ai/{skill}/report` with `{"reason": "…"}` (1 to 500
characters) and any account's token. Refused to the package's owners (403), once per account and skill (409), 10 a
day per account (429), and counted against the address's API write limit. Answers 201
`{"reported": true, "quarantined": …}`.

**Quarantine.** Three reports since the skill was last released hold it back automatically when they come from three
distinct accounts, each at least 7 days old when it reported, none an owner of the package, from three distinct
addresses. A held skill is marked `quarantined` in the index; frog disables it in every project and refuses to enable
it, until an administrator reviews it and releases it or leaves it held. The owners (the owner account, or the
organisation's members) are notified when a skill is held back or released: `GET /api/v2/me/notifications`
(frogpkg sends no mail).

**Administrators.**

```
frogpkg admin ai quarantine <name>@<version>/<skill> --reason <text>   # hold a skill back directly
frogpkg admin ai release <name>@<version>/<skill>                       # release it
frogpkg admin ai reports [--package <name>]                             # the reports, newest first
frogpkg admin ai held                                                   # every skill held back
frogpkg admin ai refusals                                               # publishes refused by the checks
```

Each action is in the audit log (`ai-report`, `ai-quarantine`, `ai-release`). A publisher who contests a refusal
writes to the administrators with the package, version, code and line; frog applies the same rules locally, so
there is no per-package exemption: a false positive is fixed in the rules, for every package, in a new release.

## Security

The registry takes archives from publishers it does not trust and serves pages to readers who trust it: class A in
the project's rules. What guards each surface, and the tests that hold it (`Tests/Froglet.Registry.Tests`):

| Surface | Guard | Tests |
|---|---|---|
| Archives | the same extraction as frog: no absolute, escaping, duplicate (case-insensitive) or unportable name (control characters, `<>:"\|?*`, trailing dots, Windows device names), at most 10 000 entries, 50 MiB packed, 200 MiB unpacked, never more read than an entry declares; the central directory read inside the guard | `ArchiveSecurityTests`, `FuzzTests` |
| Pages | every hole of every page HTML-encoded by construction (`Html.Of`), Markdown with raw HTML disabled and links filtered in the syntax tree (`SafeMarkdown`), no image loaded from elsewhere (a README's own images served only when their bytes are PNG, JPEG, GIF or WebP, at most 1 MiB, nosniff, `default-src 'none'; sandbox`), a Content-Security-Policy without script on the site | `WebSecurityTests` (30 payloads through README, doc comments, keywords, upstream, search), `FrogdocMarkdownTests` |
| Docs | the documentation package read like any archive content: paths checked, every size and count bounded (500 pages of 512 KiB, 20 000 symbols, 200 images of 2 MiB, 24 MiB in all), strict UTF-8, api.json checked (schema, references, modules of this package); pages rendered by `SafeMarkdown`, relative links resolved inside the package or to nothing, images only the package's own; no script on any docs page | `DocPackageTests` |
| Accounts | PBKDF2-SHA256 600 000 iterations, sessions of 256 random bits stored hashed, cookies HttpOnly, SameSite=Strict, `__Host-` and Secure over HTTPS; sign-in limited per address and per account (across nodes) | `WebSecurityTests` |
| CSRF | a token per session (double-submit before sign-in), Origin and Sec-Fetch-Site checked | `WebSecurityTests` |
| Tokens | 256 random bits, stored as SHA-256, scopes, package lists, expiry, revocation, last use | `WebSecurityTests` |
| Reading (`--private`) | every protocol route behind a token with the read or publish scope, a package outside its list answered as absent, names filtered from search and dependents, the site behind an account, no mirror, CDN or playground | `PrivateRegistryTests` |
| Paths | blob keys never become paths (each blob is stored under the SHA-256 of its key), docs paths validated, the theme folder bounded | `WebSecurityTests` (12 traversal forms) |
| Names | reserved names and prefixes, owners only, confusable names refused to others | `SignatureAndNameTests` |
| Owners | owner.name published by its owner or members; language, reserved and look-alike owners refused; aliases one step, never published under nor depended on; an organisation keeps an admin; domain badge only once verified | `OwnerTests`, `FrogOwnerNameTests`, mutants M89 to M113 |
| Limits | publishes counted per address before the token is read, and per account; Kestrel limits on bodies, forms, headers | `WebSecurityTests`, `ArchiveSecurityTests` |
| AI skills | text only, checked by frog's rules on raw, folded and decoded text (two families refused, the rest flagged), the generated skill made again, served as sandboxed plain text, reports limited and counted only from distinct, aged, non-owner accounts and addresses | `AiSkillCheckTests`, `AiSkillFuzzTests` (bypasses: look-alike letters, split words, Markdown tricks, nested encodings), `AiSkillGuardTests`, `AiSkillProjectTests`, `AiSkillRegistryTests` |

Fuzzing: `FuzzTests` mutate archives, package JSON, the lock, the token file, the signature header, Markdown and the
publish route from fixed seeds (`FROGPKG_FUZZ_ITERATIONS` raises the count). It found two defects of the archive
reader that the existing tests had not, now fixed with regression tests.

## Code map

| Piece | Where |
|---|---|
| Options, command line | `Froglet.Registry/RegistryOptions.cs`, `Program.cs` |
| Routes (v1, v2, site, docs), Kestrel limits | `RegistryApp.cs` |
| Publish, tokens, keys, names, yank, the v1 index, what a pack brings (`PackContentsAsync`) | `RegistryService.cs`; the pack rules `Froglet.Packages/FrogPackRules.cs` |
| Store (SQLite and Postgres, one SQL), every query | `Store/RegistryDb.cs`, `Store/Repository.cs` |
| Blobs (disk, S3 with SigV4) | `Store/Blobs.cs` |
| Docs jobs: documentation packages rendered, search, llms.txt | `Docs/DocBuilder.cs`; the package format `Froglet.Packages/FrogDocPackage.cs` |
| Jobs, mirror, backups, download batches | `Worker.cs` |
| Pages, sessions, CSRF, headers | `Web/Pages.cs`, `Web/Layout.cs`, `Web/WebAuth.cs` |
| HTML and Markdown safety, passwords, secrets | `Security/` |
| Signatures, the doc model (shared with frog) | `Froglet.Packages/FrogSignatures.cs`, `FrogDocModel.cs` |
| `frog doc`, `frog key`, `frog yank` | `Tools/FrogCli/Cli.Registry.cs` |
| AI skills: reviews, reports, quarantine, notifications | `RegistryService.AiSkills.cs`, `RegistryApp.AiSkills.cs`, `Store/Repository.AiSkills.cs`; the checks `Froglet.Packages/FrogAiSkills.cs`, `FrogAiRules.cs` |
