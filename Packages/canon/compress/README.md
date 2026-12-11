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
import canon.compress.{gzip, gunzip, zstdCompress, zstdDecompress, crc32, CompressError, describeError};
import canon.text.{repeat};

fun roundTrip(text: String): Result<String, CompressError> {
    List<UInt8> packed = gzip(toUtf8(text), 6);
    List<UInt8> unpacked = gunzip(packed, 1048576)?;
    return Ok(fromUtf8(unpacked));
}

fun zstdSizes(text: String): Result<String, CompressError> {
    List<UInt8> small = zstdCompress(toUtf8(text), 3)?;
    List<UInt8> back = zstdDecompress(small, 1048576)?;
    return Ok("${small.length < 100} ${back.length}");
}

String song = repeat("ribbit ", 200);
match (roundTrip(song)) {
    Ok(text) => print(text == song, crc32(toUtf8("ribbit"))),
    Err(error) => print(describeError(error))
}
print(zstdSizes(song));
// A limit stops a bomb: 1400 bytes may not grow past 100.
match (gunzip(gzip(toUtf8(song), 6), 100)) {
    Ok(bytes) => print(bytes.length),
    Err(error) => print(describeError(error))
}
```

```output
true 1512136024
Ok(true 1400)
too large: more than 100 bytes
```

What it does not do yet: DEFLATE without lazy matching comes out about 8% larger than zlib's level 6; zip64,
encrypted entries and methods other than stored and DEFLATE are refused as `Unsupported`.
