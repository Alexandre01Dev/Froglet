# A palette of Moss tokens

Run `frog run main.flet` in this folder with a self-hosted frog that ships the Moss grammar pieces. The program lists the
names in `pond.palette` in source order:

```text
color.water
color.leaf
space.row
```

`palette.fgram` borrows the `tokens` block and calls it `palette`. It takes the Moss names, values, declarations and
block rules from `Tools/FletSelfHost/Bundled/froglet.grammar/`. It reads one block, so `style` and `page` are unavailable.
The two templates turn the names into a Froglet function. Run `frog lower pond.palette` to see it.

Try changing `3px` to `3pt` or dropping the closing parenthesis of `mix`. Even though the catalogue uses only the
names, the grammar checks every value. Colour mixing and token lookup belong to the style compiler.

Try `palette { ink: ; }`. The `EmptyEntry` pattern underlines `ink: ;` when `MossDeclaration` fails.
`@highlight(MossDeclaration, entry)` selects the part labelled `entry` for the diagnostic.
