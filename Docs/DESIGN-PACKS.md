# Packs: one package that brings many

Status: design of 2026-12-05, branch `feat/packs`; the user took the six defaults of §10 (Q24, « Defaut »), and part 2
implements it (§11 says where the code differs from this text). The user's
request: « je veux qu'on puisse faire des packs, dans le sens un package qui dépend t'integre pleins d'autres
package ».

Two decisions of the same night shape it (`DECISIONS.md`, 05/12):

- **The manifest** is the project block of `Docs/MANIFEST.md` (branch `feat/manifest-froglet-block`), in the file
  `project.pad`. Packs are only written in the block: a new feature does not go into the line format being retired.
- **Package names are `owner.name`** (« ouai propriétaire.nom »): `frogengine.gpu`, two parts and never more, and the
  name is also the import path (`import frogengine.gpu`). Only the owner (a frogpkg account or organisation) publishes
  under its name. Session `pkg-owner-names` (branch `feat/owner-names`) implements the naming; this design only uses
  it. Every name below is in that form; the eleven published packages become `frogengine.<name>`.

## 1. What a pack is

A **pack** is a package that has no code of its own. Its manifest names other packages, each with a version range;
adding the pack adds all of them.

```flet
// project.pad of the pack
pack frogengine.gamekit {
    version      = "1.0.0"
    froglet      = "0.1"
    description  = "Everything a small 2D game starts with"
    license      = "MIT"
    capabilities ffi                 // the union of the members' (§4), checked by frog publish
    packages {
        frogengine.gpu       = "^0.3.0"
        frogengine.ecs       = "^0.2.0"
        frogengine.paged_map = "^0.1.0"
    }
}
```

```bash
frog add frogengine.gamekit
#   frogengine.gamekit 1.0.0 brings 3 packages:
#     frogengine.gpu 0.3.2         [ffi]   signed ed25519:29c8…
#     frogengine.ecs 0.2.1                 signed ed25519:29c8…
#     frogengine.paged_map 0.1.0           signed ed25519:29c8…
#   granted: frogengine.gpu 0.3.2 may use ffi (native code through extern, which can do anything the program can)
```

- **The header word `pack`** instead of `project` says what the file is at a glance, to the reader and to every
  tool. Inside, the grammar is the project block's (its names already allow the dot); the members go in
  `packages { owner.name = "range" }`, the shape of `dependencies { }`.
- **Members of any owner.** A pack of `frogengine` may bring a package of `alice` (`alice.tilemap = "^1.2.0"`): each
  member stays published, owned and signed by its own owner, and `frog add` shows each member's owner and signer.
  Owning a pack gives no right over its members.
- **A pack never carries code.** Its archive holds the manifest, a README, a licence file and `docs/` (pages only,
  no `api.json`); the registry and `frog publish` refuse `.flet` files, `native`, `include`, `startup`, `upstream`,
  a `dependencies` block (the members are the dependencies) and Git members. So a pack adds no code to audit, owns no
  module namespace, and reaches nothing by itself.
- **A pack is not a library that re-exports.** Re-exporting needs a language feature (`export import`) that changes
  name resolution in the compiler, the language server and the docs, and it blurs who reaches what (a capability is
  charged to the package whose code uses it). A library that wants to bring others can still depend on them as today.
  A re-export form can come later if a real case needs it (§10, Q2).
- **Packs may include packs** (`frogengine.gamekit` brings `frogengine.ui_kit`, itself a pack). Each pack is resolved
  and locked like any package; visibility (§2) follows the chain of packs.
- **Limits**, as for any untrusted manifest: 64 members per pack, packs nested 4 deep.
- **A name is a name.** Packs and libraries share one namespace, on the registry and in the installed packages'
  folder; a name is a pack or a library for all its versions (the registry refuses a change of kind, as it refuses one
  today for its `kind` column, F1 of `DESIGN-FROGPKG.md`).
- **Full names only.** A member is written `owner.name`. The old names that stay aliases during the migration
  (`paged_map` for `frogengine.paged_map`) are refused in a pack, so no pack is published that a later end of the
  aliases would break.

## 2. How code sees the members

Members are imported **by their own `owner.name`**, exactly as if the project had added each of them:

```froglet
import frogengine.gpu.{Device};
import frogengine.paged_map.{PagedMap};
```

- **One name per module.** No `import frogengine.gamekit.gpu`: a second name for the same module would split
  diagnostics, go-to-definition, docs links and search results, the code would change the day the project replaces
  the pack by a few direct dependencies, and it would give a package name three parts where the naming decision
  allows two. With their own names, moving between a pack and its members changes no import.
- **The visibility rule** (`SourceModuleGraph.TryLocateModule`, today: the importer's own dependencies, else
  `FLET1734`) becomes: the importer's dependencies, **plus the members of every pack among them, through nested
  packs**. It applies the same way to a library that depends on a pack. A package a member itself depends on stays
  invisible (`FLET1734`, as today).
- **`import frogengine.gamekit`** is an error with its own code, `FLET1748`: « 'frogengine.gamekit' is a pack and
  has no code: import its packages (frogengine.gpu, frogengine.ecs, frogengine.paged_map) ».
- **Name clashes cannot happen between members**: a graph holds one version of one package per name, and the owner
  in every name keeps two owners' `gpu` apart. What remains is today's rule: a module of the project's own folder
  wins over a package of the same name.

## 3. Resolution and `frog.lock`

To the resolver, a pack is a package whose dependencies are its members. The registry index lists them in each
version's `dependencies`, so resolution needs no new case, and a frog older than packs still installs a pack's
members (it only cannot import them: `FLET1734`).

```json
"frogengine.gamekit": {
  "dependencies": { "frogengine.ecs": "0.2.1", "frogengine.gpu": "0.3.2", "frogengine.paged_map": "0.1.0" },
  "froglet": "0.1",
  "integrity": "sha256:…",
  "kind": "pack",
  "signer": "ed25519:29c8…",
  "version": "1.0.0"
},
"frogengine.gpu": { "capabilities": ["ffi"], "integrity": "sha256:…", "signer": "ed25519:29c8…", "version": "0.3.2", … }
```

- **Each member is locked on its own**: version, integrity, signer, granted capabilities, natives. The pack's entry
  pins its own archive and signer; it holds no grant (no code). `kind: "pack"` is new and optional: the lock reader
  ignores fields it does not know, so the format stays 1 and older frogs read the file.
- **A pack pins ranges, never copies code.** Members come from the registry like any package, checked against their
  own integrity and signature; a pack cannot ship a modified copy of a member.
- **Diamonds.** A member is one package of the graph: the pack's range, a direct dependency's range and any other
  package's range must all hold, and one version satisfies them all. A direct `frogengine.gpu ^0.4.0` beside a pack
  that asks `^0.3.0` is today's conflict, and its explanation names the pack:

  ```text
  No version of 'frogengine.gpu' satisfies all of these at once:
    • frogengine.gpu ^0.4.0   ← required by your project
    • frogengine.gpu ^0.3.0   ← required by frogengine.gamekit 1.0.0 (pack)
  → Update the pack (frog update frogengine.gamekit), or remove the project's own frogengine.gpu line.
  ```

  There is no override: a project that wants another version than the pack allows stops using the pack, or waits for
  the pack's next version. Two packs sharing a member work the same way.
- **`frog remove frogengine.gamekit`** removes the pack, and its members unless something else still needs them
  (today's pruning). `frog list` shows members under their pack.

## 4. Capabilities and `forbid`

- **A pack declares the union of what it brings**, its members' and their own dependencies', as an upper bound
  written in its manifest.
  `frog publish` resolves the members and refuses a `capabilities` line that misses one of them, with the line to
  write. The index carries it like any package's, so `frog search`, the registry page and `forbid` see a pack's reach
  before anything is resolved.
- **At install, a member may not reach more than its pack declares.** A member whose new version adds `net` to a
  pack that declared only `ffi` is refused, with the chain (`your project → frogengine.gamekit 1.0.0 →
  frogengine.gpu 0.3.3 wants net, which frogengine.gamekit does not declare`), until the pack publishes a version that
  declares it. This adds to the per-package check of today, which still applies: every member's capability is
  granted to that member alone, in `frog.lock`, and only `frog add` grants without asking.
- **What `frog add` shows before installing**: every member with its version, its owner, its capabilities and its
  signer, then the union (the example of §1).
- **`forbid` applies to each member**, through the resolution and the archive checks of branch `feat/caps-forbid`:
  members are dependencies, so a pack under `forbid net` that brings a `net` member is refused before any download,
  with the chain. `forbid package frogengine.paged_map` refuses every pack that brings it. Nothing is installed in
  part: a pack comes whole or not at all.

## 5. The registry

- **Publishing.** `frog publish` in a pack folder: the archive is packed as for a library (the same deterministic
  zip, the same signature). The registry accepts it as kind `froglet-pack` after its own checks: no code (§1), every
  member written `owner.name` (no alias), published and not yanked, each range met by at least one published version,
  members resolvable together, the `capabilities` line covering their union. The registry and `frog publish` run the
  same rules (`FrogPublishRules`), as today.
- **Names.** A pack name is a package name, under the naming of `feat/owner-names`: only `frogengine` publishes
  `frogengine.gamekit`, `std` and `froglet` stay the language's, and lookalike owners are refused. Nothing more is
  needed for packs.
- **What the API gives the page** (the pages themselves are rewritten by session `frogpkg-ui`):
  - `GET /api/v2/packages/{name}`: `kind`; for a pack, per version, `members: [{name, range, resolved: {version,
    capabilities, signer, owner, yanked}}]` (resolved against the registry at the time of the request, cooldown
    included) and `capabilities` (the declared union);
  - `GET /api/v2/packages/{name}/dependents`: each dependent's `kind`, so a member's page can list « in packs:
    frogengine.gamekit, alice.rpg_kit » apart from the libraries that depend on it, and the count of each;
  - `GET /v1/search` and `/api/v2/search`: `kind` per hit; the v1 index: `kind` per version (optional, ignored by
    older clients).
- **Counts.** Installing a pack downloads each member's archive, so each member's download count grows as today; the
  pack's own count is its archive's.

## 6. Versioning and updating

- **A pack's version follows what its users see**: a member added is a minor version, a member removed or a member's
  range moved to a new major (`^0.3` → `^0.4`, `^1` → `^2`) is a major version (minor before 1.0), a range widened or
  narrowed within a major is a patch. `frog publish` compares with the pack's previous version and suggests the bump
  (a warning, not a refusal: the author knows better).
- **In a project that uses a pack**: `frog update frogengine.gamekit` takes the pack's newest version and
  re-resolves its members; `frog update frogengine.gpu` moves one member within the ranges, as for any package;
  `frog update` does both.
- **In the pack's own folder**: `frog update` resolves the members to their newest versions (the pack's own
  `frog.lock`, not published, shows what users get today) and lists the members whose newest release falls outside
  their range, with the line to change and the version bump it implies. `frog add frogengine.audio` and
  `frog remove frogengine.paged_map` edit `packages { }` there.

## 7. What changes, piece by piece (part 2)

| Piece | Change |
|---|---|
| Manifest (`Froglet/ProjectSystem/Manifest/`, after `feat/manifest-froglet-block` lands) | the `pack` header, `packages { }`, the refusals of §1 (`FLET1524`, `FLET1525` for the limits); `FletPackageMetadata.IsPack`, `Members` |
| Compiler (`SourceModuleGraph`) | visibility through packs (§2), `FLET1748` for `import <pack>`; a pack folder owns no namespace |
| Lock (`FletDependencyLock`) | optional `kind` on an entry |
| Resolver (`FrogResolver`) | nothing for resolution; the requirer label `frogengine.gamekit 1.0.0 (pack)` and the hint of §3 |
| Installer (`FrogInstaller`) | the member-within-pack capability bound (§4), the summary of `frog add` |
| Publish rules (`FrogPublishRules`), `frog publish` | the pack checks of §5 (aliases refused), the capability union, the version bump hint |
| CLI (`Tools/FrogCli`) | `frog new --template pack`, `frog add` / `remove` / `update` in a pack folder, `frog list` under packs |
| Registry (`Froglet.Registry`) | kind `froglet-pack`, the publish checks, the API fields of §5; no page |
| Tests | resolution (members, diamonds with a direct dependency, two packs sharing a member, nested packs, members of another owner, conflicts naming the pack), the lock (round trip, older reader), visibility (`FLET1734` for a member's own dependency, `FLET1748`), capabilities (union, a member over the bound, `forbid` of a capability and of a member), refusals (code in a pack, a Git member, an alias member, a missing or yanked member, another owner's name, a change of kind), the registry API |
| Example | `Examples/FrogPacks/`: a pack of three pure packages and a project that uses it, run by a test |

Security class A (capabilities, resolution, the registry's checks): tests and mutants of the touched files before
the merge, an independent review after it.

## 8. Order and dependencies

1. Part 2 starts on `feat/manifest-froglet-block` and `feat/owner-names` merged into `main` (the pack is written in
   the block, with `owner.name` names). If one has not landed by then, `feat/packs` merges it in and follows it,
   without editing its files; questions about the naming go through the coordinator to session `pkg-owner-names`.
2. The `forbid` behaviour of §4 needs `feat/caps-forbid`; the same rule applies.
3. The registry is redeployed from `main` after the merge, before anyone publishes a pack.

## 9. Not in this design

Optional members (`frog add frogengine.gamekit --without frogengine.paged_map`), a pack that overrides a member's
version, packs of Git sources, a lock shared between the pack and its users, and re-exports (§1).

## 10. Questions for the user

| # | Question | Default |
|---|---|---|
| Q1 | The words: `pack frogengine.gamekit { packages { … } }`? Alternatives: `project frogengine.gamekit { kind = pack … }`; `includes { }` or `members { }` for the list (`include` already names auto-included modules, so `includes` reads close to it) | `pack` header, `packages { }` |
| Q2 | A pack has no code of its own (no glue code, no re-export); a library keeps depending on others as today | yes; re-exports later if a case needs them |
| Q3 | Members are imported under their own `owner.name` (`import frogengine.gpu`), never through the pack (`import frogengine.gamekit.gpu`, which would also give a name three parts) | yes |
| Q4 | The pack's `capabilities` line is a bound its members may not exceed at install (a member that grows past it is refused until the pack publishes a new version) | yes |
| Q5 | No override: a project that needs another version of a member than the pack allows leaves the pack or waits for its update | yes |
| Q6 | Packs may include packs (4 levels at most) | yes |

## 11. As implemented (part 2)

Where the code differs from the text above, and why:

- **Codes.** The refusals of §1 are `FLET1749` (a pack's manifest holds what a pack cannot, or a project has
  `packages { }`), not `FLET1524`, which keeps its meaning (a known key in the wrong shape); the 64 members are
  `FLET1525` as planned. `import <pack>` is `FLET1748`.
- **An empty pack loads.** `frog new kit --kind pack` (or `--template pack`) writes the manifest with an empty
  `packages { }`, a README and a `.gitignore`, no code; `frog add owner.name` fills it. A pack that brings nothing is
  refused by `FrogPublishRules.Validate`, so by `frog publish` and by every registry, not when it loads. The kind
  refuses what only code has (`--ui`, `--targets`, `--platforms`) and `--forbid`; `--dep` takes names in full;
  `frog init --template pack` refuses a folder that holds Froglet code.
- **The bound covers everything a pack brings**, its members' own dependencies included, at publish and at install
  (§4 said "members"): a member's dependency that starts to reach the network is the same escalation as the member
  doing it, and the pack's line is what its users read.
- **The archive.** A pack is refused when it holds a `.flet` or `.fleti` file or native code; its `docs/` is
  whatever `frog publish` packs there (pages, and the API reference of a package that has no code), which runs nothing.
- **The registry's `pack` field** resolves the newest versions the ranges take, without the cooldown, and marks
  each `young` when it falls within it: a brand-new pack's page shows what it brings rather than an error.
- **Not done here**: the registry's pages (session `frogpkg-ui`, from the API fields of §5).
- **The example** is `Examples/FrogPackages/packs/`, beside the other package samples: four libraries (one brought
  only through another), the pack, and an app; `run.sh` drives the real `frog`, `FrogPackTests` checks it.
- **Merging `feat/owner-names` with `feat/caps-forbid`**: resolving an old name read the index of every name, a
  forbidden one included, where caps-forbid refuses a forbidden name before reading its index
  (`FrogForbidTests.AForbiddenPackageIsRefusedByNameDirectOrTransitive`); `FrogResolver` now returns a forbidden
  name as written. Whichever branch reaches `main` second needs the same line.
