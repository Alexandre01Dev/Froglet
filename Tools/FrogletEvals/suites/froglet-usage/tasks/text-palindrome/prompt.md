# Check whether a word is a palindrome

Compare the character at `i` with the one at `length - 1 - i`; forgetting the `- 1` reads past the end, which fails when it runs.

Output:
```text
true false
```

Not: `text.substring(text.length - i, 1)` — fails when it runs: `FLET3002: substring length must remain within the String bounds.`

Keywords: palindrome, reverse compare, mirror, symmetric, two pointers
