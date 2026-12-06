# Questions for the user about the documentation site

Each question has a default, applied at its deadline without an answer. They join frog-site's Q1 to Q3 (domain,
hosting, language, deadline 2026-12-09), which ask the same about the main site.

## S1. Language of the site — deadline 2026-12-09

**Default**: English, as every repository; a French translation is a separate later project (the site's structure
keeps one folder per language so a translation can be added without moving pages).

## S2. Hosting and address — deadline 2026-12-09

frogpkg is on the local network only (decision of 2026-12-05). **Default**: the site is built as static files and
served on the local network beside frogpkg until a public domain is chosen; links stay relative, so it also opens
from the disk (examples then show their expected output, because browsers refuse to run them from `file://`). The
examples run on a separate origin (`runOrigin`, a build setting).

## S3. Where the site lives — deadline 2026-12-09

**Default**: in the froglet repository, folder `Site/`, so each Froglet version carries its documentation;
frog-site (the main site) links to it, and the std pages are rendered from the bundled std packages' doc packages.

## S4. Versions — deadline 2026-12-09

There is no git tag. `frog` says 0.1.0, the NuGet packages 0.2.0-preview.1, the editor extensions 0.9.0, the
specification calls itself a draft of 0.1, and one commit calls lots A1 to A7 "the 0.2 language features".
**Default**: the site documents `main` as "Froglet 0.1 (in development)"; the changelog is written by dated periods
until the first `frog-v0.1.0` release tag, after which each release gets its page and its frozen copy of the site.

## S5. Features that are only on a branch — deadline 2026-12-09

122 features are on branches not merged into `main` (84 of them on `feat/fletx-moss`: `.fletx`, MOSS, `std.ui`,
`std.system`). **Default**: they are documented now, with an "upcoming" badge naming the branch; the badge goes
when the branch is merged. The site itself is written in fletx and MOSS, so its build needs `feat/fletx-moss` (and
`feat/frogpkg-ui` for rendering pages to HTML on the build machine) until they are merged.

## S6. When the specification and the compiler disagree — deadline 2026-12-09

The reading found about forty disagreements (examples: the precedence of `??`, the fields of `Error`, the reserved
words, which collections the native backend accepts, codes used for two different errors such as FLET2031 and
FLET3306). **Default**: the site documents what the compiler does, since every example runs; each disagreement gets
a note on its page and a line in `reference/spec-differences`, and the list is sent to the language's owners to fix
the specification or the compiler.

## S7. "How Froglet was made": naming the author — deadline 2026-12-09

**Default**: the history names no person ("the author", "the team"); no e-mail, no private address, no machine
name. Commit dates and decisions are told; the decision log is quoted only in substance.

## S8. Licence — deadline 2026-12-16 (with the open question on licences)

Sources disagree (a README says "All rights reserved", the NuGet previews are proprietary, one tool says MIT).
**Default**: the site states no licence until the question is answered, and its own pages carry none.

## S9. Private infrastructure on a public page — deadline 2026-12-09

`frog setup`, `frog update --self` and the installers point at a private forge and a local-network registry by
default. **Default**: the site never shows a private address: it writes "your registry's address" and documents the
settings (`FROG_REGISTRY`, `--registry`, the manifest's `registry` line) instead.
