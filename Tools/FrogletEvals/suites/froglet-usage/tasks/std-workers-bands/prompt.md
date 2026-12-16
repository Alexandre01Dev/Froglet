# Split a range of rows evenly between workers

`bands(count, parts)` cuts the indices 0 to count - 1 into at most `parts` `Band`s of near-equal size, the first ones taking the remainder; each band's `end` is excluded. Dividing by hand drops the remainder.

Signatures:
```froglet
module std.workers
export record Band { start: Int, end: Int }
export fun bands(count: Int, parts: Int): List<Band>
```

Output:
```text
[0..4, 4..7, 7..10]
[0..1, 1..2, 2..3, 3..4] []
```

Not: `start = i * (height / workers)` — prints `[0..3, 3..6, 6..9]` instead of `[0..4, 4..7, 7..10]`.

Keywords: bands, Band, chunk, split range, partition, divide work, threads, std.workers
