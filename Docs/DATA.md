# Data in Froglet

## Runtime values

Run `frog run Examples/modular/data/runtime.flet` from the repository root. This VM example
reads and writes CSV, INI, TOML, KDL, XML and YAML and reads JSON through the existing
`std.json`. These modules consume text. File access is still the caller's responsibility.

```flet
include std.csv as csv;
include std.json as json;

var rows = csv.parse("id,name,price\n1,potion,25");
print(rows.at(0).get("price").int);
print(csv.stringify(rows));
```

Each new module provides `parse(text: String): Json` and `stringify(value: Json): String`.
The CLI and language server register the six VM modules with the standard Json type.
Custom VM hosts can register StandardJsonModule followed by the desired modules from
`Froglet.StandardLibrary.Data`. The bound on input is 4,194,304 UTF-16 code units.
Invalid input and unsupported output shapes report FLET3309. Writers produce normalized
text and do not preserve layout, comments, quoting or distinctions lost in the Json model.

| Module | Supported data |
| --- | --- |
| `std.csv` | Comma-separated rows with a required unique header, doubled quotes, embedded line breaks and consistent widths. Writing requires a nonempty array of flat objects. |
| `std.ini` | Global key=value lines and one level of [sections]. Full-line comments begin with # or a semicolon. |
| `std.toml` | Tomlyn tables, arrays and scalars. Dates become strings in the shared model. TOML cannot represent null. |
| `std.yaml` | One data document with scalar keys, maps and sequences. Quoted values stay strings. No tags, anchors, alias expansion or multiple documents. |
| `std.xml` | One root, @attributes, #text for leaf text with attributes, repeated child names as arrays. No mixed text and child elements or DTDs. |
| `std.kdl` | KDL v2 nodes with distinct names. Properties and child nodes share one namespace. Arguments become a scalar, an array or a $args field alongside children. Up to 128 opening braces and 128 block comment openers. |
| `std.json` | Existing Json API, including parse, tryParse, decode and encode. |

CSV, INI, XML and plain YAML scalars infer lowercase booleans, canonical signed decimal
integers and finite floating-point values. Leading-zero integer identifiers such as 001
stay strings. In CSV, quoting protects delimiters and line breaks. It does not force the type.
