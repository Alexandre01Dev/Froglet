# Design decisions

Why these collections look the way they do, what was set aside, and the measurements behind the choices.

## An explicit paged list, not a hidden behaviour of `List`

A `List` promises things a disk cannot: an indexed read that cannot fail, takes no time to speak of and is safe
in a real-time callback. A list that silently kept part of itself on disk would break all three behind the
program's back: `history[i]` could wait on a file, or fail on a damaged one, with no place in the type to say
so. It would also need decisions only the program can make: where the files go, how elements become bytes, how
much memory is allowed, what is kept across runs.

So paging is a separate collection that says what it is. Its reads have a fallible form (`tryGet`), its
construction takes the storage, the codec and the ceiling, and a `List` stays a `List`. The members that can be
the same are the same (`add`, `length`), so moving a history from one to the other is a small change.

## Fory for the elements

The list stores whatever the program's elements are, so it needs a way to turn any record into bytes without
the stored type supplying code. The compiler already knows every record's fields, and the host's `fory` module
turns that metadata into the Apache Fory XLang format: variable-length integers, strings once, a documented
format other languages read. Writing a second serializer inside the package would duplicate it, and could not
be done in Froglet source anyway (a program cannot read a String's characters as numbers, and generic code does
not know its element type).

The package does not import `fory`, though: the codec is two functions the caller passes. That keeps the
package free of host requirements, so it runs where `fory` does not exist (the browser playground, for one),
with the plain codecs of `paged_list.codecs` or a hand-written one. A whole page is encoded in one call, so the
type's name is written once per page, not once per element.

## Deltas

Histories are mostly things that move slowly: a timestamp that advances by five seconds, a counter, a memory
size that changes by a few pages. Stored as differences, they become small numbers, which Fory's
variable-length integers write in one byte, and long runs of identical bytes, which LZ4 removes. The transform
is the caller's (`forward`, `backward`) because only the caller knows which fields move slowly. Each page
starts with a full element, so a page never depends on another.

## LZ4 per page

Compression is per page so that reading one page never needs another. LZ4 rather than zstd because the block
format is small enough to write and to bound in a language without bit operators; `append_log`'s design page
has the full reasoning.

## Least recently used pages

The requirement was "newest in memory by default; reading old elements loads their page and unloads the newest".
Least-recently-used eviction gives exactly that without a special case: while a program only appends, the
oldest pages are the least recently used; when it goes back, the pages it reads become the most recent and the
newest sealed ones go.

## What was set aside

- **Column storage** (all the timestamps of a page together, then all the names, …). It would compress better
  than row order, since each column is more regular than a row. It needs the package to take records apart
  field by field, which is the serializer's job and needs the type's metadata; the caller's delta plus LZ4 get
  a good part of the gain with none of that. A program that wants columns today can keep one `PagedList` per
  field. Not measured.
- **Trees and graphs on disk.** They need in-place updates: page rewriting, free-space management, a
  write-ahead log to survive a crash mid-update. That is a database engine, a different design from an
  append-only log. `paged_map` covers key lookup with an in-memory key index.
- **Measuring real memory.** Froglet has no way to size a value; the estimate is what could be done in the
  language.
- **A background thread for I/O.** Froglet's workers are shared-nothing; a list handed to a worker would be
  copied. Loads are instead cut into page-sized steps.

## Measurements

### Size

A simulated process history: 150 processes, one sample each (pid, name, memory, CPU, time in milliseconds)
every 5 seconds for 2 hours, 216 000 samples. Bytes are what the list wrote to its storage, block headers and
checksums included; the history was read back and compared. Pages of 1024 samples.

| Layers | Bytes | Bytes per sample | Of raw |
|---|---:|---:|---:|
| raw fixed-width fields (4 + 1 + name + 8 + 8 + 8) | 8 725 993 | 40.3 | 100 % |
| Fory | 7 090 157 | 32.8 | 81 % |
| Fory + delta (time against the previous sample) | 6 012 649 | 27.8 | 69 % |
| Fory + LZ4 | 2 200 894 | 10.1 | 25 % |
| Fory + delta + LZ4 | 1 212 195 | 5.6 | 14 % |

Stored as one element per instant (a snapshot holding 150 samples, 16 per page, each process's memory as the
difference from the previous snapshot): 32.8, 26.1, 9.7 and 5.9 bytes per sample. The model: two thirds of the
processes keep their memory from one sample to the next, most are idle, one process is replaced every forty
instants or so. A real machine will differ.

### Speed

On the virtual machine tier (`frog run`, a Debug build of `frog`, a shared 16-core Linux VM under load; one run
each: orders of magnitude):

| Operation | Speed |
|---|---:|
| `add`, `Int` elements, plain codec, LZ4 | 31 000 elements/s |
| `add`, 5-field record, Fory codec, LZ4 | 10 800 elements/s |
| `get` at random indexes in 200 000 records, 1 MiB ceiling | 53 reads/s (19 ms each) |
| `slice` of 5000 old records | 11 900 elements/s |
| `each` over 200 000 records | 13 200 elements/s |

A random read almost always loads a page: one storage read, two checksums, LZ4, Fory decoding of 256 records,
the bookkeeping. At 19 ms that is fine for a person scrolling and too slow for a tight loop, which is why
ranges can be read a page per step. The typed IL tier ran the LZ4 part three times faster; no host with native
code was measured for the list itself.
