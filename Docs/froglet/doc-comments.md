# Writing documentation comments

Put `///` immediately above the declaration a reader will look up. Start with a
short sentence that makes sense on its own. Give each new public API a small
example showing what a caller can expect.

````froglet
/// Distances on a square grid.

/// Counts the steps in a walk along two axes.
///
/// @param x Number of horizontal steps.
///   Count each square once.
/// @param y Number of vertical steps.
/// @returns Total steps in the walk.
///
/// @example
/// ```froglet
/// print(steps(3, 4));  // 7
/// ```
export fun steps(x: Int, y: Int): Int {
    return x + y;
}
````

In a package module, the block at the very top of the file followed by a
blank source line describes the module. For a declaration, `frog doc --json`
uses the first **paragraph** as `summary`. A line containing just `///`
separates it from the longer `doc`. A blank source line ends the attachment.
Leave one space after the slashes and keep any extra indentation in examples.
Start `@param` with the exact parameter name. The signature supplies its type.
Continue a parameter or return description with two more spaces after `/// `.
Put `@example` before a fenced example. Tags in a fence stay literal. The
editor also understands the older `` `x`: Horizontal distance in squares. ``
for parameter help.

`frog doc --json` stores the first description of each matching parameter in
`params[].doc` and the return description in `returns.doc`. Unknown parameter
names and repeated tags stay in the prose, so a rename cannot silently hide
their text. The declaration name supplies the title. No `@title` is required.

## Which declaration gets the comment?

Write the comment before the first annotation. Keep the annotations and the
declaration together, with no blank lines or intervening notes.

```froglet
/// The number of sides of a square. Example: `print(sides()); // 4`
@symbol("grid_sides")
export fun sides(): Int { return 4; }
```

When two blocks surround an annotation, `frog doc --json` takes the one
closest to the declaration. Use one block above the annotations so that
[library bindings](libraries.md) can read it too.

Only the first declaration on a line can own the block above it. For example,
`export enum Color { Red, Blue }` leaves room for a comment on `Color` alone.
Give a field, variant or method its own line to document it separately.

```froglet
/// A point on the grid. Example: `Point(x: 3, y: 4)`.
export record Point {
    /// Squares to the right of the origin.
    x: Int,
    /// Squares below the origin.
    y: Int
}
```

Use `//` for implementation notes. In Froglet, `/** … */` is an ordinary
block comment. Put tutorials and longer examples in `README.md` or `docs/`
and [link to the API](../FROGPKG.md#documentation-packages).

## Checking examples

For a package, run `frog doc --json` to inspect the extracted text. Test the
example in a `*_test.flet` file as well: generating the API does not run it.

In a `.fgram` file, put `///` above `language` or the rule it explains. Tag
an example's code fence with the language identifier. Run
`frog doc file.fgram --check` to check the examples without running them and report missing
descriptions for forms and operators. See [the tally grammar](../../Examples/modular/grammar-doc/tally.fgram)
for an example with a statically checked `output` block.
