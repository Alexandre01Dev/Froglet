# Count how often each word appears in a text

Split the text on spaces by hand (Strings have `indexOf` and `substring(start, length)`, no `split`), lower-case each word, and count in a `Map<String, Int>`, which keeps the order words first appeared in. `map.get(word, 0)` reads a count that may be missing.

Output:
```text
{the: 3, frog: 1, and: 2, toad: 1, pond: 1}
{} {one: 1}
```

Not: `for (word in words(text)) without toLower()` — prints `{the: 2, frog: 1, and: 2, THE: 1, toad: 1, pond: 1}` instead of `{the: 3, frog: 1, and: 2, toad: 1, pond: 1}`.

Keywords: word count, word frequency, histogram, Counter, collections.Counter, groupingBy, split words, Map
