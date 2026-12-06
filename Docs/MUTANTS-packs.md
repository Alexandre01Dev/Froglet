# Mutation testing of packs

Tool: Stryker.NET 5.2.0 on the Linux agents VM, concurrency 3. Only the lines `feat/packs` added since its merge of
`main` and `feat/owner-names` (b29e99d4) are mutated, whole files for new ones (`FletPackManifest.cs`,
`FrogPackRules.cs`). Three runs, one per project:

- `Froglet` (the manifest, the lock's kind, visibility, FLET1748): tests `FrogPackTests`;
- `Froglet.Packages` (pack rules, the installer's bound, resolver hint, publish rules, the folder registry, the block
  editor): tests `FrogPackTests` (pass 1 also `FrogForbidTests`);
- `Froglet.Registry` (publish checks, the API fields, dependents' kind): tests `Froglet.Registry.Tests.PackTests`.

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile are not
counted. The three runs take about 10 minutes together.

| Pass | Froglet | Froglet.Packages | Froglet.Registry |
|---|---|---|---|
| 1 (723c2f5, per-test coverage) | 66.2 % | 66.2 % | 42.0 % |
| 2 (292b8e9, 59 + 5 tests, coverage `all`) | 88.5 % | 81.4 % | 58.0 % |
| 3 (292b8e9, spans in characters) | 88.6 % (117 killed, 15 survived) | 81.7 % (177 killed, 2 timeouts, 32 survived, 8 not covered) | 73.1 % (38 killed, 14 survived) |

## Two traps of the tooling

- **Spans in bytes.** `scripts/stryker-added-lines.sh` computed character offsets with `awk`, and the VM's awk is
  `mawk`, which counts bytes: in a file with `→`, `…` or `é` before a changed line, the spans drift forward, mutating
  lines nobody changed and missing changed ones (pass 2's registry survivors were signature and download-count lines
  this branch never touched). Pass 3 computed the spans in characters with a small Python equivalent, which the
  script now runs itself (UTF-16 code units, as Roslyn counts them; the byte order mark left out, a CR kept). Checked
  on the VM with a file holding `→ … é`, a BOM and CRLF: each span covers exactly the added lines, where mawk's were
  8 characters off. The `forbid` and `grants` results (`MUTANTS-forbid.md`, `MUTANTS-grants.md`) used the old script.
- **Per-test coverage** attributed the async tests' code to the wrong tests (pass 1): mutants on lines a test asserts
  word for word survived because only other tests ran against them. Passes 2 and 3 run every filtered test on every
  mutant (`coverage-analysis: all`), which the small filters allow.

Even so, a group of mutants Stryker reports as survivors are killed when applied by hand: the messages of the
installer's bound (`FrogInstaller.cs` 591, checked: `APackageOverThePacksBoundIsRefusedAtInstall` fails), and, by the
same reading, the kind-mismatch message (464, asserted word for word by `AnIndexThatHidesAPacksKindIsCaughtByItsArchive`),
the nesting message (600) and the capability message of `FrogPackRules` (87–93, asserted word for word). All sit in
`throw new …(a + b, hint)` inside async code; not looked into further.

## What survives pass 3, and why it stays

- **Equivalent**: `ConfigureAwait(true)`; `ArgumentNullException.ThrowIfNull` removed (no caller passes null);
  `FirstOrDefault` → `First` where the item is always there; `?? []` removed where every package has an entry;
  `return false` → `true` after a refusal already reported (the manifest has failed; nothing later depends on it);
  `continue` removed after an unparsable range (the next line skips it too); `depth + 1` → `depth - 1` in
  `PackDepth` (the depth guard only stops cycles, which a lock cannot hold); the `[pack]` entry's third word flag.
- **Order**: member checks in descending order report another bad member first when there are several.
- **Messages and hints** not asserted clause by clause ("Widen the range…", the 64-package message, the lowering's
  examples).
- **Covered elsewhere**: the header check's `||` (`ManifestGoldenTests`), a library missing a grant (FLET1737, the
  supply-chain tests), the empty-metadata check of `FletPackageMetadataBuilder` (manifest tests), the forbid check of
  the installer (`FrogForbidTests`), the dependents query limit (registry tests).
- **The registry's kind list** (`Kinds`): mutating another kind's name to `""` changes nothing a pack test sees.

Found by the passes and fixed: a pack holding a native file was refused with the file quoted twice.
