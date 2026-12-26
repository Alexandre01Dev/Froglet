# std.json in Froglet

`decoder.flet` and `encoder.flet` contain the shared functions used by `json.decode<T>` and
`json.encode<T>`. Edit them here. From this directory run `frog run generate.flet` to update
`../../Compilation/JsonLibrary.flet`. Set `FROG_JSON_CHECK=1` to check the file without writing it.

The compiler runs both with and without a CLI host surface. It embeds these functions so a
program needs no access to the compiler's source tree. `Compilation/FletSourceSynthesisDetection.flet`
selects the caller's alias in place of `__jdom` and still generates the functions specific to its
types (records, optional values, lists, maps and entry points). The emitted helper text, including
line breaks, is unchanged from `f96af5b52`.

## Standalone reader

`reader.flet` implements `parse`, `tryParse`, `quote` and tree access without importing `std.json`.
It indexes one UTF-8 byte list, keeps numbers as written and decodes escaped strings and property
names when accessed. It preserves the first position and last value of a repeated name. `has`
stops on the first match; `get` must search to the end. This matters when a later name contains
an invalid surrogate escape.

The comparison uses `Value` with methods such as `text()` in place of host properties such as
`Json.text`. Its number conversions use the native runtime's conversion of strings through `Any`.
This reader is outside the public host surface. The native `Json` in `Tools/FletLlvm/runtime/fletllvm-json.h`
still provides object identities, dynamic member dispatch and worker restrictions. Web programs
continue to use `Tools/FrogCliSelfHost/web/froglet-vm.js`.

## Reproduce

From the repository root, with a dedicated work directory:

```sh
python3 Tools/FrogCliSelfHost/tests/JsonLibrary.py /path/to/frog /path/to/work \
    --runtime /path/to/runtime-root --limits --corpus --measure
```

By default the test checks the embedding with three aliases, runs the reader against the 194
texts and static member cases from `Json.sh`, and runs the typed test with the supplied compiler.
Use a rebuilt compiler for the last test to exercise the new embedding through normal compilation.
`--limits` includes the 32 MiB, one million value and 256 level boundaries. `--corpus` compares
both readers on 4,509 inputs including mutations and truncations. `--measure` alternates the
two compiled programs for five timed runs after warmup. Each process parses 30,000 documents,
looks up duplicate keys, indexes an array, converts numbers and quotes an escaped Unicode string.
The times include process startup and exclude compilation.

On macOS with the editor frog and the `froglet-fgram` runtime, the first comparison gave:

| Reader | Total | Median | Executable size (bytes) |
| --- | ---: | ---: | ---: |
| Native | 600000 | 18.31 ms | 195944 |
| Froglet | 600000 | 88.24 ms | 282864 |

This workload took 4.8 times as long in Froglet. Keep the native reader enabled until both the
performance gap and the host object requirements are addressed.
