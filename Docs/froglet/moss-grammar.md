# Reading a Moss sheet with `.fgram`

`Tools/FletSelfHost/Bundled/froglet.grammar/moss.fgram` reads a sheet from the first character through `EOF`.
Its `layout = source` returns the original Moss text. The compiler still reads `.moss` with `Moss/MossParser.flet`;
that path supplies recovery, Moss diagnostics, style resolution and CSS generation.

## Take just the forms you need

The [palette example](../../Examples/modular/moss-grammar/) reads a single group of tokens:

```text
include "moss-text.fgram"
include "moss-values.fgram"
include "moss-declaration.fgram"
include "moss-block.fgram"
include "moss-tokens.fgram" { "tokens" = "palette" }
```

The first two includes are groups. `moss-text` supplies names, numbers and dimensions, colours, strings and spacing.
`moss-values` supplies comma lists, sequences, calls and arithmetic. `MossDeclaration` labels the property `name` and
its `value`; `MossBlock` labels each declaration `members`. `MossTokens` labels the optional theme `theme` and the
block `body`. The example lowers `palette.body.members` to a list of names.

In a whole sheet each top-level form adds an alternative to `MossItem`. Inside a style, `moss-member.fgram` says
which forms different bodies share. For example, `moss-when.fgram` adds `when` to `MossPageRuleMember`, so a style
also accepts it. `moss-variant.fgram` adds `variant` only to `MossStyleMember`.

Spaces and comments count in `f(1)` versus `f (1)`, `:hover` versus `: hover`, and `1-2` versus `1 -2`. The grammar
keeps them as tokens. `MossGap` allows both, `MossLines` also allows line breaks, and `MossLayout` also allows
semicolons. A signed number spans `MOSS_SIGN` and the number or dimension that follows it.

## Compare the readers

From the checkout root, with a self-hosted frog on the path:

```sh
FROG="frog run" bash Tools/FletSelfHost/tests/moss_grammar.sh
```

The test assembles the sources in a temporary folder and runs a Froglet driver. It reads the cases under
`Tools/FletSelfHost/tests/moss_grammar/` and every tracked `.moss` file present in the checkout. `PROOF_INPUT` can
point to a second checkout. Set `PROOF_LIST` to the absolute path of a file with one path per line relative to
`PROOF_INPUT` to repeat a smaller comparison.

For accepted inputs it checks token text and positions, ordered children and their fields against `mossParse`, the
complete tree of the compiled grammar against the interpreted one, and the verbatim text and source map. Every rule
except the diagnostic pattern `MossMemberError` must occur in an accepted case. The test also exercises the
workbench's outline, definition, hover and completion and runs the palette example with its freshly lowered module.

`refused.cases` gives the first Moss diagnostic code. The other reader must report a workbench lexical or syntax
error, and the compiled grammar must defer. The first diagnostic spans must agree. `@start+length` also pins
the expected zero-based UTF-16 range. For example, both readers underline the `:` and the name in `:hvoer`,
and just `hover` in `: hover`. The `MossMemberError` pattern selects these ranges with
[`@highlight`](../LANG-WORKBENCH.md#34-annotations) after a failed parse. The workbench keeps its own messages and recovery.

`MOSS_NUMBER` and `MOSS_DIMENSION` use the `finite` token option. Both grammar readers reject overflowing
decimals. The workbench reports `FLW1001` on the same signed number and unit as the Moss scanner's `LF1006`.
