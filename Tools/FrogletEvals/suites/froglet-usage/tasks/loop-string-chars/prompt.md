# Loop over the characters of a string

A String cannot be iterated (`FLET1219`), and `word[i]` compiles but fails when it runs (`FLET2503`): take each character with `substring(i, 1)`, whose second argument is a length, not an end index as in Java.

Output:
```text
f
r
o
g
```

Not: `word.substring(i, i + 1)` — fails at run time with `FLET3002: substring length must remain within the String bounds.`

Keywords: characters, chars, for char in string, toCharArray, string iteration, substring, charAt, letters
