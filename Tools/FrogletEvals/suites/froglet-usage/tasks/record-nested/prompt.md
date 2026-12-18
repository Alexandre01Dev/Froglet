# Update a field inside a nested record

Nest one `with` inside another: the inner one copies the inner record, the outer one puts that copy in a new outer record. Updating only the inner copy changes nothing in the outer record.

Output:
```text
Piece(rook, Square(1, 2)) Piece(rook, Square(1, 1))
```

Not: `p with { at.rank: p.at.rank + 1 }` — refused with `FLET1103: Expected ColonToken, found DotToken.`; not `var moved = p.at with { ... }` and then `return p` — prints `Piece(rook, Square(1, 1)) Piece(rook, Square(1, 1))` instead of `Piece(rook, Square(1, 2)) Piece(rook, Square(1, 1))`

Keywords: nested record, nested copy, with, deep update, lens, immutable update, data class copy
