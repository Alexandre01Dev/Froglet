# Questions for the user about the documentation site

The answers are recorded under each question, with their date. The open ones are at the end.

## S1. Language of the site — answered

**Answer (2026-12-22)**: ten languages, English (the source), French, Spanish, Brazilian Portuguese, German, Russian,
Simplified Chinese, Japanese, Korean and Arabic. First the interface, the front pages and the Book in all ten, then the
rest, French first.

**Answer (2026-12-06)**: several languages. English is the source (`Site/content/en/`); each translation lives in
`Site/content/<language>/` and records the English page it was translated from, so the build lists missing and outdated
translations.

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

**Since**: `frog-v0.1.1` and `frog-v0.1.2`, both of 7 December 2026, are in the C# frog. What came later, the frog
written in Froglet among it, is in `main` and in no release: a page says so.

## S5. Features that are only on a branch — answered

**Answer (2026-12-06)**: yes, documented now with an "upcoming" badge naming the branch.

**Since**: every branch that was named then is merged (checked at 0e6089a8, 22 December 2026). Three rows of
`coverage/features.jsonl` still wait for a branch, `claude/interop-zero-config-e4e5f1` and `claude/interop-jvm`;
`coverage/check.mjs` says when one is merged.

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

## S8. Licence — answered

**Answer (2026-12-19)**: two parts, written in `LICENSE` at the root. What builds, checks, edits or analyses programs
is under MPL-2.0. What ends up inside a program, the examples, the documentation and the site are under MIT or
Apache-2.0, at the reader's choice. `Site/tools/` is under MPL-2.0, like the other scripts.

## S9. Private addresses on a public page — answered

Some commands and installers are set to the home network's machines: the frogpkg registry at a local-network
address, the private forge, an SSH address. On a public site these would reveal the home network and would not work
for a reader anyway. **Answer (2026-12-06)**: no home address on the site (registry, forge, SSH); it never prints them; it says "your registry's address" and explains the
settings that choose it (`FROG_REGISTRY`, `--registry`, the `registry` line of `project.pad`).

---

# Open on 2026-12-22

The master plan of that day asks eight questions. The site does what the last column says until each is answered.

| | Question | Until the answer |
|---|---|---|
| Q1 | Which frog do the pages describe? | The one written in Froglet. The C# frog is named only where it alone has something, in the first line of the page. |
| Q2 | Which look, and which logo? | The pages are written without waiting; the interface is not finished. |
| Q3 | Write now, or after the merge of `claude/parite-frog-33e3df`? | Both: the pages that it does not change now, the others after. |
| Q4 | Where does MOSS live? | `web/moss` says how a page uses a style sheet. The language itself goes to lilyframe.dev. |
| Q5 | Is "open" the one idea of the home page: to other languages, to your own syntax, to AI? | Yes. |
| Q6 | Enterprise: the price, what the support covers, the contact address. | The page shows "to be decided". |
| Q7 | Where does one report a security fault, and how soon is it answered? | `security/reporting` is not written. |
| Q8 | pond and Ribbit Language Studio: here, or on sites of their own? | One sentence for each, no page. |
