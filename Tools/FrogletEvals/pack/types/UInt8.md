# UInt8

Sources: Editors/Language/froglet-language.json (types: UInt8, its documentation).

Unsigned 8-bit integer with checked boundaries.

No source lists its members.

## Example

Example `text-char-code` (Tools/FrogletEvals/suites/froglet-usage/tasks/text-char-code): Get a character's code and turn a code back into a character. Its output is checked by `verify`.

```froglet
fun shift(letter: String, by: Int): String {
    Int code = toUtf8(letter)[0]
    List<UInt8> shifted = [(code - 65 + by) % 26 + 65]
    return fromUtf8(shifted)
}
print(toUtf8("A")[0], shift("A", 1), shift("Z", 1))
```

Output:

```text
65 B A
```
