# Get a character's code and turn a code back into a character

`toUtf8(text)` gives the bytes (`List<UInt8>`), one per ASCII character, and `fromUtf8(bytes)` turns bytes back into text. To shift letters, wrap with `% 26` or `Z` becomes `[`.

Output:
```text
65 B A
```

Not: `[code + by]` — prints `65 B [` where the example prints `65 B A`.

Keywords: ord, chr, charCodeAt, fromCharCode, char code, ASCII, code point, toUtf8, Caesar
