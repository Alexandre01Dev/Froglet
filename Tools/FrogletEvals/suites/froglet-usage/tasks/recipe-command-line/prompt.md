# Parse a small command line of flags and options

Walk the arguments with an index so an option can take the next one as its value; keep the result in a record updated with `with { ... }` (record fields are immutable), and give a typed list field `List<String>()`, since `[]` is a `List<Any>` (FLET1275). `Int("8080")` does not compile: parse digits yourself.

Output:
```text
true 8080 [a.txt, b.txt]
Options(false, 80, [])
```

Not: `the --port branch without i = i + 1` — prints `true 8080 [8080, a.txt, b.txt]` instead of `true 8080 [a.txt, b.txt]`.

Keywords: command line, argv, argparse, flags, options, getopt, CLI arguments, parse args, record with
