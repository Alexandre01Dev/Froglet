# Publishing a package on frogpkg

What a Froglet library must provide for `frog publish` to send it and for the registry to accept it, and what its
page then shows. `Docs/FROGPKG.md` describes the registry; this page is for package authors.

## Checklist

| Piece | Where | Checked by |
|---|---|---|
| Manifest | `project.pad` at the root | `frog publish` and the registry (refused if invalid) |
| Sources | `.flet` files under the short name: for `alice.json`, `json.flet` is module `alice.json`, `json/x.flet` is `alice.json.x` | the compiler, as a package (`CompileAsPackage`) |
| Documentation | `///` comments on what the modules export, a `README.md`, pages under `docs/` | `frog doc`, then the registry (`FD001`…`FD015`) |
| Runnable examples | ```` ```froglet run ```` fences in the README or `docs/`, each followed by an ```` ```output ```` block | `frog publish` runs each one and refuses a wrong output |
| Tests | `*_test.flet` files | `frog test` (run them before publishing; not sent to readers) |
| Signature | a key from `frog key generate`, registered with `frog key register` | the registry, once a publisher has a key |

### The manifest

```froglet
// project.pad
project alice.json {                        // owner.name: your account or organisation, then the name; never reused
    version     = "1.0.0"                   // semantic version; a version is immutable once published (yank, never replace)
    froglet     = "0.1"                     // the language version it is written for
    description = "Write simple JSON objects from Froglet"
    license     = "MIT"                     // an SPDX expression
    keywords    = ["json", "format"]
    repository  = "https://example.org/json" // http(s) only
    include std                             // the modules it uses (a package reaches nothing it does not include)
    capabilities fs                         // only if it needs one: fs, net, process, env, time

    dependencies {
        alice.text = "^0.1.0"               // one entry per dependency, by owner.name, with a version range
    }
}
```

The owner is your frogpkg account or one of your organisations: only its members publish under it, and `std` and
`froglet` belong to the language (Docs/PACKAGES.md, "Package names"). Each part is lowercase letters, digits and `_`,
starting with a letter. Names are descriptive English words (`append_log`, `paged_history`, `bounded_cache`), not
brand names; a brand belongs in the owner, whose verified domain shows as a badge (Docs/FROGPKG.md, "Owners"). A package that
declares no `capabilities` line is held to none: compiling it with `CompileAsPackage` refuses any use of the file
system, the network, processes or the environment (FLET1736).

### Documentation

`frog doc` writes the documentation package (`docs/frogdoc.json`, the pages, `api.json`) from the `///` comments and
the `docs/` pages; `frog publish` adds it to the archive. Every exported function, type and member should have a
comment whose first paragraph says what it does: it is what the API page, the search, the hover in runnable examples
and completion show. Links to symbols are written ``[`json.field`]``.

### Runnable examples

````markdown
```froglet run
import json.{field};
print(field("city", "Lyon"));
```

```output
"city": "Lyon"
```
````

`frog publish` compiles and runs every example against the package about to be published, like cargo's doc tests,
and refuses one that fails or prints something else. On the site the reader can run it, edit it (completion, hover,
signatures and errors from the compiler in the page), and see each line's values after a run. Fence options:
`surface=…` (only `console` exists today), `values=off` (no values after a run, for an example whose values would only
distract), `tiers=vm,il` (the tiers `frog examples check` runs it on, as `example.json`'s `tiers`; `vm` when
absent). `frog=check,main.flet` (with `file=…` to name the block's file) makes the block a frog command's example:
the page shows it as code with its output, without Run, `frog publish` leaves it alone, and `frog examples check`
runs that command on it and compares what frog prints (Froglet.CodeRun/README.md, « Command examples »).

An example runs in the reader's browser, in a sandbox that offers standard output and nothing else: no file, no
network, no process, no environment, no native code. A package that declares a capability or ships native libraries
keeps its examples on its page, highlighted, with the reason they cannot run there.

## Packages that keep data on disk

A library that writes files (a journal, a paged history, a cache on disk) declares `capabilities fs`. Its page says
so, in the capability list of the version, and its examples cannot run in the browser as they are. Two ways to keep
them runnable:

1. **Storage as a parameter** (preferred). The library takes where it stores its data as an interface, and ships two
   implementations: one on the file system, and one in memory. The examples use the memory one, so they run in the
   browser and show their values; the README says in one sentence which implementation to use in a real program. If
   the file-system part lives in a sub-module (`append-log.files`), the core module stays free of `fs` and the
   capability can be declared only by a companion package (`append-log-files`), which keeps the core runnable.
2. **Desktop only.** An example that must touch the disk is written as a plain ```` ```froglet ```` fence (not `run`):
   it is shown highlighted, never run, and `frog publish` does not run it either. Say "desktop only" in the text above
   it.

Where a package keeps its data (a folder name, a file layout, a format version) belongs in its README, under a heading
"Data on disk": the page shows it with the rest of the README.

## Platform dependencies

A package with native libraries declares them with `native` and `library` lines; it can only run where they are
built, and the page lists those platforms. The coming `platforms` line (froglet-platforms, P8) will add badges and a
platform filter; until then, say the platforms in the README.

## What the page shows

Once published, the package page has the README (with its runnable examples), the API reference built from the
documentation package, the dependencies and the dependents, every version (yanked ones marked), the capabilities and
the signer. Nothing is shown that the registry did not check.
