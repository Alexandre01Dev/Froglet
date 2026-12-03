# Guarantees and limits

What `append_log` promises, case by case, and what it does not. Each promise below has a test in
`append_log_test.flet`.

## A read returns the record that was written, or an error

Never something else. This holds for:

- **A file cut short at any byte.** The log opens with the records of every complete block before the cut. The
  test cuts a log at every byte offset: each time the log opens, every record it still has is exact, and it can
  be appended to again.
- **Any single changed byte.** In a block header, the header checksum (or a field check) fails at open and the
  segment ends there. In a payload or its checksum, the read of that block fails. The test changes every byte of
  a log, three ways each: every change is noticed, no position ever reads as another record.
- **A header that lies with a valid checksum** (written by a bug or on purpose): record count, raw length and
  stored length are checked against each other, against the file's real size and against `maxBlockBytes`
  *before* anything is allocated. A count read from disk never sizes an allocation by itself.
- **A payload that contradicts its header**: fewer or more records than announced, a record longer than the
  payload, keys that do not add up, a block that decompresses to another length. All are errors.
- **A segment deleted behind the log's back**: reads of its records answer "this part of the log was dropped".
- **A file from a newer format version**: refused at open, not guessed.

## Sudden stop

- What `flush()` (or a full block) wrote is in the storage. What was appended since is only in memory and is
  lost with the process. Call `flush()` when a record must survive.
- A block is written with one `write` call. A crash during it leaves a partial block at the end of the last
  segment; the next `open` cuts it off. So after a crash the log is a prefix of what was appended: no hole, no
  half record.
- The log does not ask the system to force data to the physical disk (`fsync`): `file_storage` writes through
  the C library and closes the file. After a *power* failure, what the operating system had not written yet can
  be missing; the log then opens as the prefix that did reach the disk.

## A storage that refuses

A failed write loses nothing: the records wait in memory, stay readable, and are written by the next `flush`.
`close()` reports a failed last write and closes all the same.

## Concurrent use

- Froglet runs one thread per runtime; a log object is used from one runtime. Nothing here locks.
- After `close()`, every operation answers "closed" (code -16); closing twice is fine.
- **Two logs on the same files at once are not supported**: each would write blocks at what it believes is the
  end, and the second would overwrite the first. The checksums make the damage visible at the next read or
  open, they do not prevent it. One writer per log name.
- Reading a log that another process is appending to is safe in the sense above (a prefix, or errors), but the
  reader only sees what was there when it opened.

## Hosts without a disk

The log only talks to a `block_storage.Storage`. With `MemoryStorage` everything works and nothing survives the
program; that is what the examples on this site run. A host with another kind of store implements the eight
members of the interface.

## Limits

- **Adler-32 detects accidents, not attackers.** Someone who can rewrite the file can rewrite the checksums.
  What the checks guarantee against a hostile file is that the reader stays within bounds: no oversized
  allocation, no read past a buffer, no record from outside its block. Authenticity needs a signature above
  the log.
- A record is at most `maxBlockBytes` minus 20 bytes (16 MiB by default).
- Keys never decrease. The log is not a general index by key.
- Opening reads one header per block: a very large log of very small blocks opens slowly. Keep `blockBytes`
  in the tens of kilobytes.
- Positions and keys are `Int`s; a log stops at 2^63 records, which is not a practical limit.
