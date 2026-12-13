# Data in Froglet

## Runtime values

Run `frog run Examples/modular/data/runtime.flet` from the repository root. This VM example
reads and writes CSV, INI, TOML, KDL, XML and YAML and reads JSON through the existing
`std.json`. These modules consume text. File access is still the caller's responsibility.

```flet
include std.csv as csv;
include std.json as json;

var rows = csv.parse("id,name,price\n1,potion,25");
print(rows.at(0)?.get("price")?.int ?? 0);
print(csv.stringify(rows));
```

Each new module provides `parse(text: String): Json` and `stringify(value: Json): String`.
The CLI and language server register these VM modules with the standard Json type.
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

## Dotenv defaults and external configuration

Run `frog run Examples/modular/environment/main.flet`. It prints `Froglet demo`, `eu` and `9090`.

* `include "defaults.env.example" using interop.env as defaults;` embeds the declared
  strings at build time. It works without a manifest. Use only public values here.
  Changing the example file after compilation has no effect on a built artifact.
* `include std.dotenv as dotenv;` provides `parse` and `stringify` for text. The program
  explicitly reads `config/local.env` via `std.fs` at startup, under the manifest grant
  `capability fs-read "config"`. If the file or a key is absent the example uses the
  embedded default. Change PORT in that file and run the program again.
* `std.env` is separate and still checks the process environment grant.
  No reader automatically opens .env, changes process variables, executes commands or
  substitutes references. Treat secrets as external input and keep local secret files out of Git.

Use NAME=value lines with an optional export prefix and ASCII variable names.
All values stay strings, including 001, false and empty values. A # starts a comment
outside quotes. Single quotes are literal. Double quotes use JSON escapes. Duplicate names
and malformed lines fail. The sample config/local.env contains public demonstration data only.

## Select a reader on one include

Run `frog run Examples/modular/explicit/main.flet`. This example has no project.pad.
The same syntax works inside a project. A reader on the include overrides the suffix mapping
for that input. Project and file denials still apply. The selected file must stay within the
project (the including directory for a standalone file), without symbolic links. Use one reader
per physical file in a compilation.

```flet
include "settings.ini" using interop.ini as sound;
include "settings.toml" using interop.toml as display;
include "settings.yaml" using interop.yaml as movement;
print(sound.audio.volume);
print(display.window.width);
print(movement.player.speed);
```

`using` chooses the data language and `as` names the module. The editor offers the available
readers after `using` and completes fields on the alias even in a standalone file.

## Compile files into a module

From the repository root, run any of the following commands. The first example consumes all
seven files. The second looks up a string id. The lower commands show the exact source
and maps the compiler generates.

```sh
frog run Examples/modular/data/main.flet
frog run Examples/modular/data/roles.flet
frog run Examples/modular/data/query.flet
frog run Examples/modular/data/nested.flet
frog lower Examples/modular/data/items.csv --map
frog lower Examples/modular/data/roles.dataset --map
frog lower Examples/modular/data/settings.ini --map
frog lower Examples/modular/data/settings.toml --map
frog lower Examples/modular/data/settings.kdl --map
frog lower Examples/modular/data/settings.xml --map
frog lower Examples/modular/data/settings.yaml --map
frog lower Examples/modular/data/settings.json --map
frog build --bytecode Examples/modular/data/main.flet -o build/data.fletbc
```

The example opts in by suffix in project.pad. The suffix may be project-specific.
A dataset name is a project-relative alias for a data module and remains an explicit include.

```pad
project data {
    include std
    languages {
        csv = "interop.csv"
        json = "interop.json"
        dataset = "interop.dataset"
    }
    datasets { stock = "items.csv" }
}
```

```flet
include stock as items;
include "settings.json" as ui;
print(items.byId(1)?.price ?? 0);
for (item in items.all()) { print(item.name); }
print(ui.language);
```

The workbench lowers these files at compile time. The compiler sees only ordinary Froglet
types, record constructors, literals and functions. There is no runtime file read.
Changing a file requires rebuilding. Embedded values can be recovered from the compiled
program, so keep secrets out of the input. Project syntax.deny applies to the mapped
language or suffix. The language server uses project mappings for outlines, diagnostics,
completion of aliased exports and navigation. Data maps point to matching key text where
available. A reader error without a key points to the start of the document.

* Objects export structured constants. With `include "settings.toml" as display;`,
  read the width with `display.window.width`.
  YAML, JSON, INI sections, KDL and XML support the same dot notation. The compiler resolves
  a complete path to its leaf at compile time. The editor offers children and navigates to keys.
  No flattened aliases are generated. Use `movement.player.speed` for nested YAML keys.
  A key written as `APP_NAME` or `player_speed` in the input keeps its underscores.
  XML @name becomes attr_name and #text becomes text. Name collisions fail the build.
  Keys must produce unique non-keyword Froglet identifiers. A scalar root exports value.
* A nonempty array of scalars becomes a function returning a fresh typed List.
  Elements must have the same type. Null and nested arrays cannot be inferred.
* A top-level array of flat objects exports Row and all(). Rows must agree on field names
  and types, with 1 to 128 fields. If there is an id column it also exports byId(key): Row?.
  This convenience function scans a fresh list and returns null for an unknown key.
  Use ordinary List operations for other queries, for example
  `items.all().filter(row -> row.price < 10).count()`. The query example prints
  the first name, the count of low prices, the sum of prices and the price of a potion.
* The experimental interop.json mapping treats JSON as data only. The separate
  [JSON programming example](MODULAR.md#experimental-interopjson) maps the suffix to
  a project grammar for arithmetic and control flow. Neither mapping changes std.json.
* interop.dataset reads a JSON array with a required, unique id on each row.
  All ids must be Int or all must be String. CSV and JSON rows use the same id rule
  when an id column is present. For runtime input, use `include std.dataset as dataset;`
  and `dataset.index(rows)` once to build a Json object. Look up integer keys by
  decimal spelling, e.g. `index.get("1")`. See runtime.flet for an example.

The generated module is subject to the workbench expansion budget. These examples target
small project resources and configuration. Use the runtime modules for data
that changes independently of a build. Invalid data fails lowering with FLW1002.
Check the negative fixtures with `frog check Tests/Froglet.Conformance/modular/duplicate-id/main.flet`
and `frog check Tests/Froglet.Conformance/modular/bad-column/main.flet`.
