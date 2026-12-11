# canon.data

Data formats in plain Froglet, read with the line and column of any error, and written back.

- `canon.data`: `Value` (null, Bool, Int, Float, String, array, object with ordered keys), built with `set` and
  `add`, read with `get`, `at` and `find("server.ports[0]")`; `DataError`.
- `canon.data.json`: strict RFC 8259 (`parse`, `stringify`, `pretty`); an integer that fits is an `Int`, floats
  are correctly rounded; nesting is limited to 500 levels.
- `canon.data.csv`: RFC 4180 (quoted fields, `""`, line breaks in fields, any one-character separator);
  `parseWithHeader` gives a `Table`; `format` quotes only what must be and ends each line with CRLF, as RFC 4180
  writes it, or with its `lineEnding` (`csv.format(rows, ",", "\n")`).
- `canon.data.ini`: sections, `key = value` and `key: value`, `;` and `#` comments.
- `canon.data.toml`: all of TOML 1.0 (dates and times kept as Strings); keys and tables defined twice are errors.
- `canon.data.xml`: elements, attributes, text, CDATA, comments, entities and character references; the
  document type is skipped and no entity it declares is expanded, so hostile input cannot grow.

```froglet
include canon.data.json as json;
include canon.data.toml as toml;
include canon.data.csv as csv;
import canon.data.{Value, describeError};

match (toml.parse("[server]\nports = [80, 443]\n")) {
    Ok(config) => print(json.stringify(config), config.find("server.ports[1]")?.asInt() ?? 0),
    Err(error) => print(describeError(error))
}
// CSV rows into JSON objects.
match (csv.parseWithHeader("name,legs\nKassina,4\nPipa,4\n")) {
    Ok(table) => {
        var frogs = Value.array();
        for (row in 0..table.length()) {
            frogs.add(Value.object().set("name", Value.ofString(table.get(row, "name") ?? "")));
        }
        print(json.stringify(frogs));
    },
    Err(error) => print(describeError(error))
}
match (json.parse("[1, 2")) {
    Ok(value) => print(json.stringify(value)),
    Err(error) => print(describeError(error))
}
```

```output
{"server":{"ports":[80,443]}} 443
[{"name":"Kassina"},{"name":"Pipa"}]
1:6: expected ',' or ']'
```

A value tree is a class, not an enum with payloads, because the native backend does not compile a recursive enum
yet. Floats go through `canon.text.number` (frogsys), so a program using this package is granted `ffi`.
