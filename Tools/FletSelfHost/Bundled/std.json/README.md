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
It indexes UTF-8 byte ranges with one `Int` per value or property name. The packed offsets and
counts rely on the 32 MiB and one million value limits. ASCII documents of at least 256 KiB can
use the original `String` and a 16 KiB byte window because byte offsets are also string offsets.
The reader skips whole blocks inside strings after checking for quotes, backslashes and all 32
control characters. On access only backslashes matter. After eight nonsequential window requests
the reader switches to one byte list. Smaller documents and non-ASCII text use that list from
the start. So do documents whose first block suggests several escaped strings: a backslash
followed by a quote before the midpoint, outside a root string. For non-ASCII text the reader
checks for possible replacement characters before decoding the bytes to verify the original UTF-16.

The reader keeps numbers as written. It normally decodes escaped strings and property names on
access. It validates complete escapes with offsets local to the current byte window. A single
escape stays lazy. At the second escape, if more than a window remains, the reader can decode
one string from its first escape: the root or a string spanning at least half the document.
For a nested string it adds half the document size to the opening quote's offset, then looks
backwards from there. Finding a quote rules out probing other strings up to that position.
An escaped quote can leave a nested string on the ordinary path.

The decoder ends each block between characters, even when a surrogate pair spans the nominal
boundary. It saves the text only on reaching the closing quote. On malformed syntax the scanner
replays at most the current block to locate the error. The whitespace scan tracks line numbers
and byte offsets. An unpaired surrogate saves its position instead of text: syntax validation
continues and only a member that reads the string reports the surrogate error.

In an ASCII document the byte range gives the UTF-16 length of an unescaped string. Other strings
are counted with the same surrogate checks as decoding. The document remembers the last successful
count so repeated length queries can skip that scan. The reader preserves the first position and
last value of a repeated name. `has` stops on the first match; `get` must search to the end. This matters
when a later name contains an invalid surrogate escape.

The comparison uses `Value` with methods such as `text()` in place of host properties such as
`Json.text`. It reads integers of up to 18 digits directly. Longer integers and floating-point
conversions use the native runtime's conversion of strings through `Any`.
This reader is outside the public host surface. The native `Json` in `Tools/FletLlvm/runtime/fletllvm-json.h`
still provides object identities, dynamic member dispatch and worker restrictions. Web programs
continue to use `Tools/FrogCliSelfHost/web/froglet-vm.js`.

`frog examples check` uses this reader through `Cli/ExampleJson.flet`. Each example has its own
`Json` handles. A child keeps its document alive, and each successful lookup returns a fresh
handle. Calls through `Any` use the same reader and report the dynamic member name on failure.
The compiler emits `decode<T>` and `encode<T>` as ordinary code under the example's instruction
budget. None of these calls grants access to files, environment variables or processes.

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
both readers on 4,509 inputs including mutations and truncations, plus 63 cases covering the
index, integer conversion, window boundaries and UTF-8 diagnostics. It also checks repeated
string lengths, duplicate names with thousands of escapes, scattered reads, late escapes,
deferred surrogate errors and invalid UTF-16 passed to `tryParse`.
`--measure` alternates the two compiled programs for five timed runs after warmup. Each process
parses 30,000 documents, looks up duplicate keys, indexes an array, converts numbers and quotes
an escaped Unicode string.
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

Eleven alternating runs on macOS compared the reader at `af9653492` with the windowed reader
using the same self-hosted compiler. Reading a file containing a quoted string of eight
million `x` characters, parsing it and taking the length of its text went from 87.37 to 30.48 ms
CPU and from 209.84 to 19.19 MiB peak RSS. The integer array went from 54.45 to 52.93 ms CPU
and from 135.64 to 22.33 MiB. The mixed case rose from 56.42 to 58.82 ms CPU. Scattered reads
can also cost more when they trigger conversion of the whole document after parsing.

The native reader used 15.77 ms CPU on the mixed case in the last comparison. Keep it enabled
until both the performance gap and the host object requirements are addressed.

On macOS, eleven alternating runs compared `533da20ef` with the reader that saves a single
decoded string. Reading a file containing 300,000 repetitions of `\u0041\n` inside quotes,
parsing it and taking the length of its text went from 28.48 to 22.35 ms median CPU and
64.31 to 9.45 MiB median peak RSS. A single `\n` after four million `x` characters took
16.64 and 16.67 ms respectively. The 800,000 scattered reads over 262,144 integers took
35.28 and 34.98 ms. For arrays of several escaped strings where only the array length and
endpoints were read, the additional checks cost up to 2% CPU in nine paired runs.

A follow-up on macOS alternated `533da20ef`, `5dfba21e8` and the reader with local window
offsets. Across six arrays of escaped strings (14 rounds each), reading the length and two
integer endpoints took 3.85% less CPU than `5dfba21e8` and 2.47% less than `533da20ef`
by median paired change. The dense text above took 28.40, 22.60 and 22.32 ms median CPU
respectively (12 rounds). Appending an invalid `\u123X` before its closing quote took
27.23, 53.13 and 22.70 ms (10 rounds). Tracking line breaks costs time on whitespace-heavy
inputs: 1.2 million CRLF pairs between array elements took 1.64% more CPU than `5dfba21e8`.
