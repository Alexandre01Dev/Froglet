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
It indexes one UTF-8 byte list with one `Int` per value or property name. The packed offsets and
counts rely on the 32 MiB and one million value limits. It keeps numbers as written and decodes
escaped strings and property names on access. In an ASCII document the byte range gives the
UTF-16 length of an unescaped string. Other strings are counted with the same surrogate checks
as decoding. The document remembers the last successful count so repeated length queries can
skip that scan. The reader preserves the first position and last value
of a repeated name. `has` stops on the first match; `get` must search to the end. This matters
when a later name contains an invalid surrogate escape.

The comparison uses `Value` with methods such as `text()` in place of host properties such as
`Json.text`. It reads integers of up to 18 digits directly. Longer integers and floating-point
conversions use the native runtime's conversion of strings through `Any`.
This reader is outside the public host surface. The native `Json` in `Tools/FletLlvm/runtime/fletllvm-json.h`
still provides object identities, dynamic member dispatch and worker restrictions. Web programs
continue to use `Tools/FrogCliSelfHost/web/froglet-vm.js`.

## Reproduce

From the repository root, with a dedicated work directory:

```sh
python3 Tools/FrogCliSelfHost/tests/JsonLibrary.py /path/to/frog /path/to/work \
    --runtime /path/to/runtime-root --limits --corpus --measure
```

The test runs the generator on copies in the dedicated work directory, outside the compiler
project's capability restrictions. By default it checks the embedding with three aliases,
runs the reader against the 194 texts and static member cases from `Json.sh`, and runs the
typed test with the supplied compiler.
Use a rebuilt compiler for the last test to exercise the new embedding through normal compilation.
`--limits` includes the 32 MiB, one million value and 256 level boundaries. `--corpus` compares
both readers on 4,509 inputs including mutations and truncations, plus 21 cases covering the
index, integer conversion and UTF-8 buffer boundaries. It also checks repeated string lengths
before and after errors on an unpaired surrogate. `--measure` alternates the
two compiled programs for five timed runs after warmup. Each process parses 30,000 documents,
looks up duplicate keys, indexes an array, converts numbers and quotes an escaped Unicode string.
The times include process startup and exclude compilation.

On macOS with the self-hosted lean frog and the runtime at `cc0a36b03`, `--measure` gave:

| Reader | Total | Median | Executable size (bytes) |
| --- | ---: | ---: | ---: |
| Native | 600000 | 17.59 ms | 196056 |
| Froglet | 600000 | 64.12 ms | 283840 |

In a separate comparison alternating the two Froglet versions for nine timed runs, the median
fell from 86.74 ms at `cc0a36b03` to 63.13 ms with the packed index and updated reader.
Median peak RSS for this small document went from 1.83 to 1.86 MiB. For an array of 999,999
integers (999,998 copies of `1234` followed by `-11`, no spaces), reading the file, parsing it
and accessing the length and first and last integers took 143.25 and 135.67 MiB respectively.

On macOS, a second comparison used the self-hosted compiler and the runtime from `731842d27`.
It alternated the packed reader from that commit, the updated reader and the native reader
for eleven timed runs per program, reversing the order each round. The
median CPU time (user plus system) for the mixed case fell from 60.28 to 57.91 ms. For a file
containing a string of 300,000 repetitions of `\u0041\n`, parsing and querying the length twice
fell from 34.42 to 25.73 ms. Reading the text once instead fell from 33.16 to 27.27 ms. Peak
RSS was essentially unchanged. The integer array took 54.42 and 54.75 ms CPU respectively.

The native reader used 16.06 ms CPU on the mixed case. Keep it enabled until both the
performance gap and the host object requirements are addressed.
