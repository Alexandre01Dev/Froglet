# String

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type String); Editors/Language/froglet-language.json (types: String, its documentation).

Immutable UTF-16 String value.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun contains(search: String): Bool`: Returns whether this String contains search. @param search Text to find. Examples: `text-contains-ignore-case`.
- `fun endsWith(suffix: String): Bool`: Returns whether this String ends with suffix. @param suffix Suffix to test.
- `fun indexOf(search: String): Int`: Returns the first ordinal index or -1. @param search Text to find. Examples: `text-parse-int`, `recipe-word-frequency`.
- `property isEmpty: Bool`: Returns whether the String has no characters. Read-only. Examples: `text-parse-int-safely`, `text-capitalize`.
- `property length: Int`: Returns the number of UTF-16 code units. Read-only. Examples: `text-parse-int`, `recipe-word-frequency`.
- `fun replace(search: String, replacement: String): String`: Returns a new String with ordinal replacements. @param search Text to replace. @param replacement Replacement text.
- `fun startsWith(prefix: String): Bool`: Returns whether this String starts with prefix. @param prefix Prefix to test. Examples: `text-parse-int`, `text-remove-prefix`.
- `fun substring(start: Int, length?: Int): String`: Returns a new String containing the requested range. @param start Zero-based start index. @param length Optional character count. Examples: `text-parse-int`, `recipe-word-frequency`.
- `fun toLower(): String`: Returns an invariant lowercase String. Examples: `recipe-word-frequency`, `text-title-case`.
- `fun toUpper(): String`: Returns an invariant uppercase String. Examples: `text-title-case`, `text-capitalize`.
- `fun trim(): String`: Returns a new String without surrounding whitespace. Examples: `text-parse-int`, `recipe-word-frequency`.
- `property utf8Length: Int`: Returns the number of bytes of this String in UTF-8, a lone surrogate counting as U+FFFD. Read-only.

## Example

Example `text-parse-int` (Tools/FrogletEvals/suites/froglet-usage/tasks/text-parse-int): Parse an integer from a string. Its output is checked by `verify`.

```froglet
fun parseInt(text: String): Int {
    var digits = text.trim()
    var sign = 1
    if (digits.startsWith("-")) {
        sign = -1
        digits = digits.substring(1)
    }
    var value = 0
    for (i in 0..digits.length) {
        value = value * 10 + "0123456789".indexOf(digits.substring(i, 1))
    }
    return sign * value
}
print(parseInt("42") + parseInt(" -7 "))
```

Output:

```text
35
```

Other examples that name it: `recipe-word-frequency`, `text-title-case`, `text-parse-int-safely`, `text-capitalize`, `text-remove-prefix`, `text-replace-first`, `text-palindrome`, `text-count-occurrences` and 200 more.
