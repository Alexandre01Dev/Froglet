# canon.compress

Compression for Froglet programs. Errors are `Result<_, CompressError>` values (`Corrupt`, `TooLarge`,
`Unsupported`, `Invalid`).

- DEFLATE (RFC 1951) in Froglet: `deflate(data, level)` (stored, fixed or dynamic blocks, whichever is smallest;
  hash chains whose length grows with the level) and `inflate(data, limit)`, which refuses to grow past `limit`
  bytes (a zip bomb stops there).
- zlib (RFC 1950): `zlibCompress`, `zlibDecompress`; gzip (RFC 1952): `gzip`, `gunzip` (several members, CRC and
  size checked). `crc32`, `adler32` and the `Crc32` class.
- zstd, by the reference library inside frogsys: `zstdCompress(data, level)`, `zstdDecompress(data, limit)`.
- `canon.compress.zip`: `ZipArchive.read(bytes)` lists the entries and `extract`s them (CRC checked); `ZipWriter`
  builds an archive in memory; `safePath(name)` says whether an entry name stays inside the folder it is
  extracted to.

```froglet
import canon.compress.{gzip, gunzip, CompressError};

fun roundTrip(text: String): Result<String, CompressError> {
    List<UInt8> packed = gzip(toUtf8(text), 6);
    return Ok(fromUtf8(gunzip(packed, 1048576)?));
}
```

What it does not do yet: DEFLATE without lazy matching comes out about 8% larger than zlib's level 6; zip64,
encrypted entries and methods other than stored and DEFLATE are refused as `Unsupported`.
