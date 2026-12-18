# Take a substring between two positions

`substring(start, length)` takes a start and a **length**, not an end index as in Kotlin, Java and JavaScript. For the text from `start` to `end`, write `substring(start, end - start)`.

Output:
```text
World
Hello
```

Not: `text.substring(start, end)` — fails when it runs: `FLET3002: substring length must remain within the String bounds.`

Keywords: substring, slice, substr, part of string, range, start end, cut, subSequence
