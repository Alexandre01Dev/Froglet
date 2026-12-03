# append_log

An append-only log of byte records, written to a `block_storage.Storage` in checksummed, compressed blocks, with
an index by position and by key.

```froglet run
import append_log.{AppendLog, LogOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var log = AppendLog(storage, "events", LogOptions());
log.open();
for (second in 0..500) {
    List<UInt8> record = [second % 256, 7, 7, 7, 7, 7, 7, 7];
    log.appendWithKey(record, 1000 + second * 5);       // the key: a time
}
log.flush();
print(log.length, "records in", storage.totalBytes(), "bytes");
print(log.read(499));
print("first record at or after time 2001:", log.seekKey(2001));

// Damage one byte of the file: the read is an error, not a wrong record.
List<UInt8> file = storage.files["events.000001.seg"];
file[40] = (file[40] + 1) % 256;
var reopened = AppendLog(storage, "events", LogOptions());
reopened.open();
print(reopened.read(499));
```

```output
500 records in 1085 bytes
Ok([243, 7, 7, 7, 7, 7, 7, 7])
first record at or after time 2001: 201
Err(Error(LogError): a block's checksum does not match its content (-11))
```

## Install

```sh
frog add append_log
```

## What it gives

`AppendLog(storage, name, options)`, then:

| Result form | Int form | Does |
|---|---|---|
| `open()` | `start()` | finds the segments, rebuilds the index; the number of records |
| `append(record)`, `appendWithKey(record, key)` | `put(record, key)` | appends; the record's position |
| `flush()` | `sync()` | writes the records waiting in memory as one block |
| `read(position)` | `fetch(position, into)` | one record |
| `readRange(start, end)` | `fetchRange(start, end, into)` | several, all or nothing |
| | `fetchKey(position, into)`, `seekKey(key)` | a record's key; the first position whose key is at least `key` |
| | `dropOldestSegment()`, `storedBytes()`, `segmentCount()` | bounding the space |
| | `close()` | writes what waits, then refuses everything |

The Int forms return a negative code on failure (`logErrorText`) and never build a `Result`: they are the ones a
backend without `Result` support can compile. `length` is one past the last position, `firstAvailable` the oldest
position still held, `recoveredBytes` and `lostRecords` what opening found damaged.

`LogOptions`: `blockBytes` (65536), `segmentBytes` (4 MiB), `compress` (true), `maxBlockBytes` (16 MiB).

## What a damaged file gives

- **Cut short** (a crash during a write): the log opens with every record written before the cut. The partial
  block at the end is counted in `recoveredBytes` and overwritten by the next append.
- **A changed byte**: caught by the header checksum when the log opens, or by the payload checksum when the block
  is read. The read returns an error; other blocks read normally.
- **A length that lies**: every length stored in the file is checked against the file's real size and against
  `maxBlockBytes` before anything is allocated or copied, and a block must decode to exactly what its header says.
- **A newer format**: refused at open, not guessed.

The tests cut a log at every byte and change every byte of one: in each case a position reads as the record
written there, or as an error.

## Format

A log is the files `<name>.<six digits>.seg`. A segment starts with `FLOG`, the version (1) and three zero bytes;
then blocks. A block is: the marker `0xB1`, a flags byte (1 = LZ4), the length of the fields, the fields as
variable-length integers (record count, first position, first key, last key, raw length, stored length), the
Adler-32 of everything so far, the payload, and the Adler-32 of the stored payload. The payload, uncompressed, is,
for each record: its key minus the previous key, its length, its bytes. Adler-32 detects accidents, not attacks:
it is not a signature.
