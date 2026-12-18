# Byte

Sources: Editors/Language/froglet-language.json (types: Byte, its documentation).

Simple byte alias for UInt8.

No source lists its members.

## Example

Example `num-byte-overflow` (Tools/FrogletEvals/suites/froglet-usage/tasks/num-byte-overflow): Add to a Byte (UInt8) past 255. Its output is checked by `verify`.

```froglet
Byte level = 255
Int next = level + 1
Byte wrapped = next % 256
print(next, wrapped)
```

Output:

```text
256 0
```

Other examples that name it: `print-type`.
