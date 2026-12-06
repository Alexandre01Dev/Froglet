# Questions for the user about the documentation site

Answers of 2026-12-06 are recorded under each question. Open ones keep a default, applied at their deadline.

## S1. Language of the site — answered

**Answer (2026-12-06)**: several languages. English is the source (`Site/content/en/`); each translation lives
in `Site/content/<language>/` and records the English page it was translated from, so the build lists missing and
outdated translations. French comes first. **Still open**: which other languages, and in which order
(default: French, then the languages the user names).

## S2. Hosting and address — answered

**Answer (2026-12-06)**: yes. Static files served on the local network beside frogpkg until a public domain is
chosen; examples run on a separate origin (`runOrigin`); links stay relative.

## S3. Where the site lives — decided by default

The user had no preference ("le mieux je ne sais pas"). **Decision**: in the froglet repository, folder `Site/`,
so each tagged Froglet version carries the documentation of that version; frog-site links to it.

## S4. Versions — answered, tag created

**Answer (2026-12-06)**: put a version tag on the language. Proposed: tag `frog-v0.1.0` (the installers' naming,
`frog-v<version>`, and the version `frog` reports) on froglet `main` as it stands when the user confirms. The site
then documents 0.1.0 and marks later work "unreleased" or "upcoming". The user confirmed: tag `frog-v0.1.0` on
07906f3e, created 2026-12-06. Note: the NuGet packages say 0.2.0-preview.1 and the editor extensions
0.9.0; they keep their own numbers.

## S5. Features that are only on a branch — answered

**Answer (2026-12-06)**: yes, documented now with an "upcoming" badge naming the branch.

## S6. When the specification document and the compiler disagree — answered

`FROGLET_SPEC.md` (the written description of the language) says one thing in about forty places and the compiler
does another: for example the specification puts `??` below `||` in priority while the compiler gives them the same
level, and it lists fields of `Error` that the compiler does not have. **Answer (2026-12-06)**: yes. The site describes what the
compiler really does (every example on the site runs, so it cannot describe something that does not work); each
difference is listed on one page, `reference/spec-differences`, so the specification or the compiler can be fixed
later.

## S7. Naming Froglet's creator in "How Froglet was made" — answered

The history part tells how Froglet was built, from the commits and the decision log. **Question**: may it name
you as Froglet's creator, and under which name? **Answer (2026-12-06)**: the history names the creator "Alexandre Taillet", the name only: no e-mail,
address or other personal detail.

## S8. Licence — open, deadline 2026-12-16 (still open on 2026-12-06)

A licence is the text that says what others may do with Froglet: use it, modify it, sell programs made with it,
redistribute it. Examples: MIT or Apache-2.0 (open source, anyone may use and modify it), or "all rights reserved"
(no use without permission). Today the sources disagree: the README says "All rights reserved", the NuGet packages
are marked proprietary, and one tool (FletSelfHost) says MIT. **Default**: the site states no licence until the
user chooses one (this joins the open question Q19).

## S9. Private addresses on a public page — answered

Some commands and installers are set to the home network's machines: the frogpkg registry at a local-network
address, the private forge, an SSH address. On a public site these would reveal the home network and would not work
for a reader anyway. **Answer (2026-12-06)**: no home address on the site (registry, forge, SSH); it never prints them; it says "your registry's address" and explains the
settings that choose it (`FROG_REGISTRY`, `--registry`, the `registry` line of `project.pad`).
