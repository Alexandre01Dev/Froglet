# Paged collections: Froglet packages

> Set FROG to a native compiler. The managed registry server and signing workflow remain recoverable at aa94f6bcfba4. See [native branch instructions](../HANDOVER-native.md) first.

General-purpose packages for collections that live mostly on disk. Each is a `frog` package of its own, with a
manifest, a README with a runnable example, and tests.

| Package | What it is | Depends on |
|---|---|---|
| [`byte_buffer`](byte_buffer/README.md) | bytes in and out of a `List<UInt8>`: integers (Apache Fory XLang encodings), floats, Adler-32 | |
| [`lz4_block`](lz4_block/README.md) | the LZ4 block format, with a bounds-checked decoder | |
| [`block_storage`](block_storage/README.md) | the narrow storage interface, and its in-memory implementation | |
| [`file_storage`](file_storage/README.md) | that interface on real files (a small C file built at install; capability `ffi`) | `block_storage` |
| [`append_log`](append_log/README.md) | an append-only log of byte records in checksummed LZ4 blocks, indexed by position and key | `byte_buffer`, `lz4_block`, `block_storage` |
| [`bounded_cache`](bounded_cache/README.md) | a cache folder bounded in size and age, cleaned at open and at close | `block_storage` |
| [`paged_list`](paged_list/README.md) | a list with `List`'s members whose older pages live in storage, under a memory ceiling | `byte_buffer`, `block_storage`, `append_log` |
| [`paged_queue`](paged_queue/README.md) | a first-in first-out queue with its backlog in storage | `paged_list` |
| [`paged_map`](paged_map/README.md) | a map with its keys in memory and its values in storage | `paged_list` |

Also here, apart from the paged family:

| Package | What it is | Depends on |
|---|---|---|
| [`flint`](flint/README.md) | opt-in strict project validation and declarative syntax restrictions, shared by compiler and LSP | |
| [`frog_memory`](frog_memory/README.md) | a soft memory budget for a program: a tree of nodes and accounts, releasers and stops run on their own thread (frog-memory's C library, built at install; capability `ffi`) | |
| [`lilyframe.*`](lilyframe/README.md) | LilyFrame's six native libraries (JavaScript worlds, the site compiler, SVG, web views' life cycle, the page host, Chromium's network stack), bound by `frog bind`, and the pack `lilyframe.all` (prebuilt libraries; capability `ffi`) | |

Names use `_` because a package name is also an import root (`import paged_list.{PagedList};`).

Everything but `file_storage` is plain Froglet with no capability, and runs wherever Froglet runs, the browser
playground included (with `MemoryStorage`). Trees and graphs on disk are out of scope.

## Documentation

Each package documents itself, in the form `frog publish` packs and frogpkg shows (`docs/*.md` beside the code,
the README as the first page, the API reference generated from the `///` comments):

| Page | In | Says |
|---|---|---|
| README | every package | what it is, a runnable example, the members |
| `docs/how-it-works.md` | every package | the bytes on disk, the path of a write and of a read, what is in memory, the decisions and their reasons, limits and guarantees |
| `docs/design.md` | `append_log`, `paged_list` | the decisions in full: explicit paged collections, Fory, deltas, LZ4 rather than zstd, what was set aside (columns, trees, graphs), with the size and speed measurements and their conditions |
| `docs/guarantees.md` | `append_log`, `paged_list` | damaged files, sudden stop, refused writes, concurrent use, hosts without a disk |
| `docs/packages.md` | every package | the family: which package rests on which, which to choose |
| `docs/examples.md` | every package | one short example per public declaration, each a program with its output: the examples of the `///` comments, written out by `tools/doc-examples.py` |

Every example marked `froglet run` is run by `frog publish` and its output compared.

**Examples in the code.** Every public class and function has a short example in its `///` comment, where each
`print` line ends with what it prints. `python3 -I Packages/tools/doc-examples.py` writes them out as
`docs/examples.md`, so `frog publish` runs each one, and `run-tests.sh` refuses a page that is not what the
sources give. A new public function gets its example the same way (the script's header says how to have the
outputs filled in). Two exceptions: the methods of `MemoryStorage` and `FileStorage` that implement
`block_storage.Storage` carry their example on the interface, and the examples of `file_storage` need a real
folder, so its page shows them without a Run button and `file_storage_test.flet` checks them instead. `frog doc` in a package
folder writes the documentation package to `.frog/doc`.

## First consumer

The packages are general; the first intended use is the history of the Scalpel process inspector, which today
lives in the JavaScript model of its launcher, capped at 60 points per pane. That model moves to Froglet with
Scalpel v4; `PagedList` plugs in then. Its surface covers what the history needs: append (`add`), the last N
points (`slice(-n, length)`), `length`, and an older range when the user goes back (`slice`, or `beginRange` /
`paged_list.future` to stay responsive). No JavaScript binding is written.

## Running the tests

```sh
dotnet build Tools/FrogCli/FrogCli.csproj -c Release -p:SkipNativeEngineBuild=true
Packages/run-tests.sh                  # publishes to a private folder registry, in order, and tests each package
Packages/run-tests.sh append_log       # one package
MEASURE=1 Packages/run-tests.sh none   # the size measurement of measurements/
python3 -I Packages/tools/mutants.py --frog <frog> --report report.md    # the mutation pass
```

`run-tests.sh` works in a temporary folder with its own `FROG_HOME`: neither these sources nor `~/.frog` are
touched, and nothing leaves the machine. Publishing also runs every README example and compares its output.

## How the pieces fit

```text
your elements ──PageCodec (fory.encode, or your own)──► page bytes ──► append_log block (LZ4, checksums)
      ▲                 ▲                                                        │
      │          DeltaTransform (optional)                                       ▼
 PagedList  ◄── pages loaded on demand, least recently used evicted ◄── Storage (MemoryStorage | FileStorage)
```

- [`measurements/`](measurements/README.md): what each layer saves on a realistic process history
  (40.3 → 5.6 bytes per sample).
