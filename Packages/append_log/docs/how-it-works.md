# How it works

What `append_log` keeps in memory, what it writes, byte by byte, and the path of a write and of a read. The
[overview](index.md) shows how to use it; [Guarantees and limits](guarantees.md) says what holds when things go
wrong; [Design decisions](design.md) says why it is built this way.

## The files

A log named `events` is the files `events.000001.seg`, `events.000002.seg`, … of its storage: its **segments**,
in order. A segment is a header and a series of **blocks**; a block holds one or more **records**. Records are
never changed once written, and the only deletion is dropping a whole segment from the old end.

```text
events.000001.seg   [segment header][block][block][block]…
events.000002.seg   [segment header][block][block]…          ← the one being written
```

### Segment header: 8 bytes

| Offset | Bytes | Meaning |
|---:|---|---|
| 0 | `46 4C 4F 47` | the letters `FLOG` |
| 4 | `01` | format version |
| 5 | `00 00 00` | reserved, must be zero |

### Block

| Part | Size | Content |
|---|---|---|
| marker | 1 | `B1` |
| flags | 1 | `00` payload stored as is, `01` payload LZ4-compressed |
| field length | 1 | how many bytes the six fields take: 6 to 54 |
| record count | 1–9 | variable-length unsigned integer, at least 1 |
| first position | 1–9 | position of the block's first record |
| first key | 1–9 | variable-length signed integer (ZigZag) |
| last key | 1–9 | the same; never below the first key |
| raw length | 1–9 | payload size once uncompressed |
| stored length | 1–9 | payload size in the file |
| header checksum | 4 | Adler-32 of every byte above, little-endian |
| payload | stored length | the records, compressed or not |
| payload checksum | 4 | Adler-32 of the stored payload, little-endian |

The payload, once uncompressed, is for each record: its key minus the previous record's key (unsigned
variable-length; zero for the first), its length (the same encoding), its bytes.

The variable-length integers are those of `byte_buffer`: seven bits per byte, least significant first, the high
bit meaning "more follows", a ninth byte carrying eight bits. They are the Apache Fory XLang VAR_UINT64 and
VARINT64 encodings.

This example writes one record and shows the file:

```froglet run
import append_log.{AppendLog, LogOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = LogOptions();
options.compress = false;
var log = AppendLog(storage, "events", options);
log.open();
List<UInt8> record = [10, 20, 30];
log.appendWithKey(record, 1000);
log.flush();
print(storage.files["events.000001.seg"]);
```

```output
[70, 76, 79, 71, 1, 0, 0, 0, 177, 0, 8, 1, 0, 208, 15, 208, 15, 5, 5, 131, 2, 157, 16, 0, 3, 10, 20, 30, 64, 0, 117, 0]
```

Read it with the tables: `70 76 79 71 1 0 0 0` is the segment header; `177` the marker, `0` "not compressed", `8`
the length of the fields; then one record, first position 0, first key 1000 and last key 1000 (`208 15` each, ZigZag),
raw length 5, stored length 5; four bytes of header checksum; the payload `0 3 10 20 30` (key step 0, length 3,
the bytes); four bytes of payload checksum.

## What is in memory

- **The index**: seven integers per block (first position, record count, segment, offset, size, first key, last
  key), in position order. No record content.
- **The records waiting for their block** (`pending`): what was appended since the last block was written.
- **One decoded block**: the block read last, so that reading neighbours costs nothing more.
- **Per segment**: its number and its size.

Everything else is in storage. A log of a million 100-byte records in 64 kB blocks keeps about 1500 index
entries.

## The path of a write

1. `append(record)` copies the record into `pending`, with its key (the position, when none is given). It
   refuses a key lower than the previous one, and a record larger than `maxBlockBytes`.
2. When the waiting bytes reach `blockBytes`, or on `flush()`, the block is built: payload, optional LZ4 (kept
   only if smaller), header, checksums.
3. If the current segment would pass `segmentBytes`, a new segment file is started (its 8-byte header first).
4. The block is written in **one** `write` at the end of the segment, then the index gains its entry and
   `pending` is emptied.

If the storage refuses a write, nothing is forgotten: the records stay in `pending`, still readable, and the
next `flush` writes them at the same offset.

## The path of a read

1. `read(position)`: a position in `pending` is answered from memory.
2. Otherwise a binary search of the index finds the block; if it is the cached one, the record is returned.
3. Otherwise the whole block is read in **one** `read` (the index knows its offset and size), then checked in
   this order, any failure ending the read with an error:
   the header parses and its checksum matches; its position and count are those the index holds; the payload
   checksum matches; the payload decompresses to exactly the raw length; it holds exactly the announced number
   of records, ending exactly at its last byte; the keys add up to the header's last key.
4. The block becomes the cached block and the record is copied out.

`seekKey(key)` is a binary search of the blocks' last keys, then a scan of one block's keys. A key equal to a
block's first key is answered from the index alone.

## Opening

`open()` lists the storage, keeps the files named like this log's segments, and reads **only the block headers**
of each, hopping from block to block by the stored length. So opening costs one small read per block and no
decompression. A header that cannot be trusted ends its segment there:

- in the last segment, that is the tail of a write a crash cut short: the file is truncated to the last sound
  block (`recoveredBytes` says how much was cut) and the next block is written there;
- in an older segment, the records behind it are lost (`lostRecords`); the following segments keep their
  positions, since every block carries its first position.

Payloads are checked when they are read, not at open: a damaged payload is discovered by the read that needs it.

## Dropping the old end

`dropOldestSegment()` deletes the oldest segment file and removes its blocks from the index; `firstAvailable`
moves to the first record that is left. Positions never shift: record 5000 is still record 5000. The segment
being written is never dropped.
