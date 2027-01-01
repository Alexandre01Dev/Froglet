# LilyFrame's packages

LilyFrame's six native libraries as Froglet packages, each the library's C API bound by `frog bind` (the raw module,
regenerated, never edited) under a facade written by hand (the module named after the package), plus a pack that adds
five of the six in version 0.0.1.

| Package | Library (LilyFrame) | What a Froglet program can do with it |
|---|---|---|
| [lilyframe.jsbridge](jsbridge/README.md) | `native/lilyframe-jsbridge` | run JavaScript in worlds of its own: QuickJS, the emulated DOM, grants, memory and time limits |
| [lilyframe.compiler](compiler/README.md) | `native/lilyframe-compiler` | compile a site's page for a window, and measure what came out |
| [lilyframe.ui](ui/README.md) | `native/lilyframe-ui` | an SVG's natural size and its picture as RGBA |
| [lilyframe.webview](webview/README.md) | `native/lilyframe-webview` | the life cycle that creates, suspends, unloads and restores web views |
| [lilyframe.host](host/README.md) | `native/lilyframe-host` | the page host's settings; a page bundle laid out and read back (not drawn) |
| [lilyframe.cronet](cronet/README.md) | `native/lilyframe-cronet` (`lfnet.h`) | versions, net error names, engines; **no request yet** |
| [lilyframe.all](all/README.md) | | the five above Cronet, added together in version 0.0.1 |

## What is bound and what is not

| Header | Functions bound | Functions skipped | The facade wraps |
|---|---|---|---|
| `lilyframe_jsbridge.h` | 28 | 0 | all of it but the host callbacks (passed NULL) and `lfjs_source_hash` |
| `lilyframe_compiler.h` | 5 | 0 | all of it; a section's bytes are measured, not read |
| `lilyframe_ui.h` | 14 | 20 (and 43 structs) | the SVG engine |
| `lilyframe_webview.h` | 30 | 5 (and 4 structs) | the life cycle and `unavailable`; not the view |
| `lilyframe_host.h` | 37 | 12 (and 23 structs) | the settings, bundles opened and laid out, texts, scroll, cursor, clock |
| `lfnet.h` | 13 | 2 (and 6 structs) | versions, error names, engines with the defaults |

What keeps the rest out is the same few things `frog bind` cannot do yet, each listed in the raw module beside the
function it skipped:

- **A struct by pointer** (`const lfh_site_options *`, `lfnet_request_options *`, `lfh_info *out`): options, and
  results written into a struct. This alone keeps out cronet's requests, host's site folders and webview's views.
- **Arrays of structs** (`const lf_ui_node *nodes, uint32_t count`): most of the UI core.
- **Struct fields that are not numbers** (`const char *url`, nested rects, fixed arrays).
- **C function pointers** (`lfjs_host`, `lfh_host`, wake callbacks): a library that would call the program back. The
  facades pass NULL where the header allows it, which the libraries take as "no host".
- **A pointer with its length as a result** (`lfc_page_bytes`): bound as a bare pointer.
- **A 64-bit unsigned result past Int64's range** (`lfjs_source_hash`).

They are reported to the `frog bind` work; when it can, `frog bind --out .` in each folder regenerates the raw module
and the facades grow.

**Where the raw module lives.** A package's other modules are imported as `lilyframe.<name>.<module>` and read from
the folder named after the package, so each raw module is `<name>/<lib>_raw.flet`: the facade imports it as
`lilyframe.<name>.<lib>_raw`, and so can a program that needs a function the facade does not wrap (checked from a
project that installed the package from a folder registry, on `--vm` and `--native`).

**Regenerating a raw module.** `frog bind --out .` in a package's folder rewrites `<lib>_raw.flet` beside
`project.pad`, `abi_check.c` and `bind.rules` (the same bytes as committed, checked on 06/12), and also writes
`froglet.fletproj` and `<lib>.flet`, its own manifest and facade: move `<lib>_raw.flet` into `<name>/` and delete the
other two (`project.pad` and the hand-written facade are the package's). `frog bind --check` cannot run here yet,
because it looks for `froglet.fletproj`. Then `python3 -I tools/c-api-pages.py` writes the pages of the C API again.

## Documentation

Each package documents itself as frogpkg shows it: its README as the first page, then `docs/01-guide.md` (what it is
for, how it works, what is not bound, threads and platforms), `docs/02-examples.md` (one example per public
declaration, with what it prints) and `docs/03-c-api.md` (the raw module, written by `tools/c-api-pages.py` from it
and the C header). `frog doc`'s API lists the raw module too, but by signature only: the header's comments reach the
raw module as `//`, which `frog doc` does not read, and the rules applied are not there. `frog doc` in a package's
folder shows the result in `.frog/doc` (checked: four pages and two modules a package).

A package with native code has its examples shown without a Run button, and `frog publish` does not run them:
`run-tests.sh` runs every `froglet run` block of the README and the pages on each tier, and compares what it prints
with the `output` block under it.

## Ownership, threads, callbacks

- Every handle is a `Disposable` class (`using var x = … { }`): `World`, `Page`, `Life`, `View`, `Engine`. Each
  owns what the library made and frees it once.
- Text and bytes cross by copy: nothing a facade returns points into the library's memory.
- jsbridge's worlds and host's views belong to the thread that made them, one call at a time; ui's SVG functions keep
  no state; a webview life is used by one thread at a time; cronet runs its own network thread.
- No callback reaches Froglet code: see each README.

## Platforms

| Platform | Built where | Tested | Notes |
|---|---|---|---|
| linux-x64 | `build-natives.sh` (the agents machine) | tests and examples on `--vm`, `--il`, `--native` | the web view has no Linux backend: `unavailable()` says why |
| win-x64 | `build-natives.ps1` (a Windows PC with Rust's MSVC toolchain) | tests and examples on `--vm`, `--il`; `--native` needs clang, not on the PC that built them | a web view also needs `WebView2Loader.dll`, not carried yet |
| macOS | not built yet | | the project.pad files name no macOS library |

`run-tests.sh` and `tools/mutants.sh` also run under Git Bash on Windows (`TIERS="vm il"` without clang; a `python3`
on the PATH for the C API pages' check).

`liblfnet` (Chromium's `//net`) has no build anywhere: `lilyframe.cronet`'s tests run against LilyFrame's stand-in,
kept in `cronet/.native-test/`, which `frog publish` does not pack. `lilyframe.cronet` is not to be published until
the real library is built.

## Testing

```sh
LILYFRAME=~/src/lilyframe Packages/lilyframe/build-natives.sh   # each library into <package>/native/<platform>/
Packages/lilyframe/run-tests.sh                                 # frog test, then every runnable example on each tier
```

`run-tests.sh` works in a temporary folder with its own `FROG_HOME`. Two things it does that a package's user does
not have to: it writes the compiler tests' site folder as an absolute path (`compiler/testdata/site_folder.flet`
stays empty here), and it tells the system's loader and the C compiler where the package's own library is, because
`frog run`, `frog test` and `frog run --native` do not find a project's own native library yet (FLET3102, and `-l`
without its folder). A project that installed the package is not concerned: its `frog run` finds the library on
`--vm` and `--native` (checked from a folder registry).

## Licences

The six current packages and the `lilyframe.all` pack follow [LilyFrame’s terms](LICENSE). Choose one route for the
first-party files in the version you use.

- [GNU Affero GPL v3 only](LICENSES/AGPL-3.0-only.txt) is available to organisations of any size. If you
  modify the program and users interact with that version remotely over a network, section 13 requires a
  prominent offer of its Corresponding Source to those users at no charge.
- [Community](LICENSES/Community.md) allows proprietary use under its terms. For production, group revenue
  must be below EUR 1,000,000 in the last completed financial year. Whoever passes it has 90 days to choose
  another option.
- [Enterprise](LICENSES/Enterprise.md) requires a separate signed agreement.

The revenue test applies only to Community production use. Each archive contains `LICENSE`, the full terms in
`LICENSES/` and the [exclusions](LICENSES/EXCLUSIONS.md). Third-party components keep their own licences.
The [QuickJS notice](jsbridge/LICENSE) and [WebView2 loader notice](webview/LICENSE) travel with their packages.
The two [legacy packages](legacy/README.md) keep their original MIT terms.

### Contributing to the shared code

The shared code does not take outside changes for now. Reports and ideas are welcome, and need no agreement. What
follows applies to the changes that the maintainer has asked for, and to everyone once the code opens.

Before merging first-party code or documentation for these seven packages, maintainers verify each contributor’s
acceptance of the [LilyFrame Core CLA 2.1](CLA.md). If an organisation controls rights in the submission,
obtain its authorised signature on the [corporate schedule](LICENSES/Corporate-CLA.md) as well.

You retain copyright. Section 3 commits the maintainer to making the corresponding contributed source public
under AGPL-3.0-only by the time the contribution is distributed, including in commercial releases. Follow
section 5 to record acceptance against an immutable revision. Keep legal identities and authorisations private.

This process covers intentional contributions to the shared code, including submissions through a public repository.
It does not cover ordinary discussion, bug reports, legacy packages or Froglet itself. You do not need to sign
to use, modify, fork or distribute the software under the AGPL.

### Updating the copies

Use the matching LilyFrame source release to check the licence texts, CLA and corporate schedule from the
Froglet repository root. After an approved change, run the second command, review the diff and repeat the check.
The tool leaves `legacy/` untouched and preserves package-specific third-party notices.

```sh
python3 -I Packages/lilyframe/tools/licences.py ../LilyFrame --check
python3 -I Packages/lilyframe/tools/licences.py ../LilyFrame --write
```
