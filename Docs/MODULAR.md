# Modular Froglet

Run the examples from the repository root with a locally built frog on PATH.
For a source checkout, replace `frog` with `dotnet run --project Tools/FrogCli --`.

## A syntax package

```sh
frog run Examples/modular/counting/main.flet
```

The example prints 42. The package claims `repeat` only in modules where
`demo.loops` is active. Two active owners produce FLET1745. A denied owner
does not participate. The ordinary extension pattern delimits a statement.
A `grammar` declaration names a package-relative .fgram file with
`forms = embedded`. The grammar receives the complete construct. Set
`passthroughCapture` to a tokens capture to pass only the inside of its braces.
The same Workbench engine handles files, snippets and `frog lower --map`.
The compiler parses the result as plain Froglet. No executable lowering grant
is needed for a grammar. A `froglet` lowering still needs `lowering-code`.

Use `{local.left}` in a grammar template for a private temporary. Repeated
references on one rule node agree. Each expansion gets fresh identifiers,
including when a caller already uses the generated spelling. JSON name
templates and name expressions, and generated Froglet code, use the reserved
prefix `__local_` for temporaries. Keep public names literal or captured.
Public declaration collisions still report FLET1716.
