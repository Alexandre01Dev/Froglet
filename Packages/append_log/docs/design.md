# Design decisions

Why `append_log` is built the way it is, what was set aside, and what was measured.

## Append-only

A history, a queue, a journal only ever grow at one end. Giving up in-place updates buys three things: a crash
can only damage the end of the last file, so recovery is "cut the tail"; an index entry never changes once
written; and old data can be given back to the system by deleting whole files, with no compaction pass.

## Blocks, with their own lengths and checksums

Records are grouped so that compression has something to work on (a lone 30-byte record does not compress) and
so that one read brings a useful amount. Each block carries everything needed to check it without the rest of
the file. Two checksums rather than one: the header's lets `open` trust the lengths it uses to hop to the next
block *without reading the payload*; the payload's is checked only when the block is read. That is what keeps
opening cheap.

## The index is rebuilt, not stored

The task was "a small index: position or time to block offset". It lives in memory and is rebuilt at open from
the block headers. A stored index file would have to be kept consistent with the data across crashes, which is
a second thing that can be wrong; headers are already there and already checked. The cost is one small read per
block at open.

## Keys beside positions

A caller often wants "the record at 14:32", not "record 81 204". Every record has a key that never decreases
(by default its position); blocks carry their first and last key, so a seek is a binary search of the index and
one block read. Keys are stored as differences inside a block, which costs one byte per record for a regular
time series.

## Segments

One ever-growing file cannot shrink from the front on any ordinary file system. Cutting the log into files of
`segmentBytes` makes "forget the oldest part" a file deletion, which `paged_list` uses for its storage ceiling
and `bounded_cache` for its size and age limits.

## Adler-32

Froglet has no bit operators, so a checksum built on shifts and exclusive-or (CRC-32, xxHash) would cost a
table lookup or a division chain per bit on the virtual machine. Adler-32 (RFC 1950) is two running sums: one
addition per byte. It is weaker than CRC-32 on very short inputs; blocks here are tens of bytes at least, and
every length is cross-checked besides. It does not protect against deliberate changes; nothing short of a
signature would.

## LZ4, not zstd

zstd would compress better: it adds entropy coding (Huffman and FSE) on top of matching. That is exactly the
part that needs bit-level streams, several thousand lines, and a much larger decoder to defend against hostile
input. LZ4's block format is byte-oriented and small: the decoder in `lz4_block` is about seventy lines in which
every length is checked. The layers above remove much of what entropy coding would have found: variable-length
integers and deltas turn small numbers into single bytes before LZ4 sees them. zstd was not implemented or
measured here; the choice is on size of code, speed on a virtual machine and ease of bounding the decoder.

## What was set aside

- **A stored index file**: see above.
- **Rewriting blocks in place** (to update or delete one record): it would bring free-space management and a
  write-ahead scheme for crashes. Not what a log is for.
- **`fsync` control**: the storage interface has no "force to disk". It can be added as a ninth member when a
  caller needs durability across power loss.

## Measurements

On the virtual machine tier (`frog run`, a Debug build of `frog`, on a shared 16-core Linux VM under load; one
run each, so read them as orders of magnitude):

| Operation | Speed |
|---|---:|
| Adler-32 | 4.4 MB/s |
| LZ4 compress, 1 MB of record-like bytes to 415 kB | 0.9 MB/s |
| LZ4 decompress | 1.9 MB/s |

The same LZ4 round trip of 2 MB took 3.3 to 4 s on the virtual machine, 1.2 s on the typed IL tier and 1.3 s as
native C including 0.65 s of C compilation (whole-process times). The test suite of this package (20 tests when measured,
including cutting and corrupting a log at every byte) takes about 20 s on the virtual machine.
