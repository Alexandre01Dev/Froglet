# Blocks made of spaces

Run `frog run main.steps` from this folder with a Froglet CLI that includes
indentation support. It prints `10`, `30` and `40` on separate lines. The inner
`when 0` skips `show 20`. The comment at the left margin leaves the outer
branch open.

`steps.fgram` selects `indentation = spaces` in its `language` block.
The default is `off`. A language that uses `extends` inherits the setting
unless it sets its own value. `layout = source` independently controls
whether lowering preserves the text between tokens.

```text
Branch = Condition INDENT Step+ DEDENT
```

In the outer lexer mode, the first retained token of a line determines when
to compare its leading spaces with the current level. The initial level is
zero. Any increase opens one level. A decrease must reach a previous level
and emits one `DEDENT` for each level closed. The lexer closes all remaining
levels before `EOF`, even without a final newline.

Blank lines and lines containing only skipped comments leave the levels
alone. The grammar still decides how to read line breaks: this example skips
them, but a grammar can keep a newline token. Indentation inside a pushed
mode or a Froglet hole belongs to that mode or hole.

`INDENT` and `DEDENT` are reserved only when enabled. Each has empty text
and sits at the start of the next retained token or at EOF. They write
nothing unless you give them templates, as `steps.fgram` does for braces.
A tab in the indentation of a nonblank line or a decrease to an unknown
level produces `FLW1001` at the tab or the offending prefix.
