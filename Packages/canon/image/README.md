# canon.image

Pictures for Froglet programs, every codec written in Froglet. Errors are `Result<_, ImageError>` values (`Corrupt`,
`Unsupported`, `TooLarge`, `Invalid`).

- `Image`: `width` × `height` RGBA pixels, 8 bits a channel (`red`, `green`, `blue`, `alpha`, `setPixel`, `hexAt`).
- `decodePng(bytes, limit)`: grey, grey and alpha, RGB, RGBA and palette pictures, 1 to 16 bits a sample,
  interlaced (Adam7) or not, `tRNS` transparency; every chunk's CRC is checked. `encodePng(image, level)` writes RGB
  or RGBA and picks each row's filter.
- `canon.image.jpeg.decodeJpeg(bytes, limit)`: baseline and extended sequential JPEG, grey or YCbCr, any sampling,
  restart markers. Its pixels stay within two levels of ffmpeg's on the test pictures.
- `detectFormat(bytes)` names PNG, JPEG, GIF, WebP and BMP from their first bytes.

```froglet
import canon.image.{Image, ImageError, decodePng, encodePng, describeError};

fun firstPixel(bytes: List<UInt8>): Result<String, ImageError> {
    Image picture = decodePng(bytes)?;
    return Ok(picture.hexAt(0, 0));
}

fun gradient(): Result<List<UInt8>, ImageError> {
    Image picture = Image.create(16, 16)?;
    for (y in 0..16) {
        for (x in 0..16) {
            picture.setPixel(x, y, x * 16, y * 16, 128);
        }
    }
    return Ok(encodePng(picture, 9));
}

match (gradient()) {
    Ok(png) => {
        List<UInt8> bytes = png;
        print(firstPixel(bytes), bytes[1:4]);
    }
    Err(error) => print(describeError(error))
}
match (Image.create(100000, 100000)) {
    Ok(_) => print("allocated?"),
    Err(error) => print(describeError(error))
}
```

```output
Ok(#000080ff) [80, 78, 71]
too large: 100000 × 100000 pixels, the limit is 67108864
```

A picture larger than the limit (64 million pixels unless given) is refused from its header, before anything is
allocated. Not read: progressive, lossless and arithmetic-coded JPEG, CMYK, APNG animation, GIF, WebP; colour profiles,
gamma and the EXIF orientation are ignored.
