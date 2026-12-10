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
import canon.text.{StringBuilder, split, parseInt};

var builder = StringBuilder();
for (word in split("3,4,5", ",")) {
    builder.appendInt(parseInt(word)? * 2).append(" ");
}
print(builder.toString());   // 6 8 10
```
