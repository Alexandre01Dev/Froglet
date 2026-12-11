# canon.text

Text and bytes in plain Froglet.

- `StringBuilder`: `append`, `appendChar`, `appendInt`, `appendFloat`, `appendLine`, `toString`.
- `StringView`: a slice of a string's UTF-8 bytes, without copies: `slice`, `trim`, `split`, `lines`, `indexOf`,
  `startsWith`, `codePointAt`, `parseInt`.
- `charAt`, `byteAt`, `fromCodePoint`, `isDigit`, `isLetter`, `isSpace`.
- `split`, `lines`, `join`, `repeat`, `padStart`, `padEnd`, `format("{} and {1}", values)`.
- `parseInt` / `parseIntOrNull` (with `TextError`), `intToString(value, radix)`.
- `base64Encode` / `base64Decode` (standard and URL-safe), `hexEncode` / `hexDecode`.
- `canon.text.number`: `parseFloat`, `formatFloat` (shortest form that reads back the same), `formatFixed`, through
  frogsys.

```froglet
import canon.text.{StringBuilder, TextError, split, parseInt, format, padStart, describeError};

fun doubled(csv: String): Result<String, TextError> {
    var builder = StringBuilder();
    for (word in split(csv, ",")) {
        Int number = parseInt(word)?;
        builder.appendInt(number * 2).append(" ");
    }
    return Ok(builder.toString().trim());
}

print(doubled("3,4,5"));
match (doubled("3,x")) {
    Ok(text) => print(text),
    Err(error) => print(describeError(error))
}
print(format("{} frogs on {} pads", [12, padStart("7", 3, "0")]));
```

```output
Ok(6 8 10)
invalid character at byte 0
12 frogs on 007 pads
```
