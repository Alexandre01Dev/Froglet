# std.json: reading the JSON a page is sent

`include std.json as json;` gives a program JSON text as a value it walks, as a page's JavaScript gets one from
`JSON.parse`, and writes a String as a JSON string. A page script ([dom.md](dom.md)) receives its models this way: the
host sends a message whose payload is JSON, the script reads it and fills its templates.

```froglet
include std.json as json;

onMessage(fun(channel: String, payload: String) {
    const model = json.parse(payload);
    for (entry in model.get("items").items()) {
        console.log(entry.get("label").text + " " + str(entry.get("count").int));
    }
    send("seen", json.quote("three \"items\""));
});
```

| Member | Answers |
|---|---|
| `parse(text: String): Json` | the document; FLET3303 when the text is not JSON or passes a bound |
| `quote(text: String): String` | the text as a JSON string literal, as `JSON.stringify` writes it |
| `get(name): Json?` | an object's member (the last of that name), else null |
| `has(name): Bool` | whether an object has the member |
| `at(index): Json?` | an array's element, else null |
| `keys(): List<String>` | an object's names, each once, in the text's order (a repeated name at its first place) |
| `items(): List<Json>` | an array's elements (empty for anything else) |
| `length: Int` | an array's elements, an object's distinct names, a string's UTF-16 units; 0 otherwise |
| `text: String` | a string's text; a number's text as written; `true`, `false`, `null`; "" for an array or object |
| `int: Int` | a number: exact when its text is an integer that fits 64 bits (9007199254740993 stays itself), else truncated (0 past the range); 0 for anything else |
| `bool: Bool` | true only for `true` |
| `isNull`, `isString`, `isNumber`, `isArray`, `isObject` | the value's kind |

Bounds: 32 MiB of text, 256 levels, a million values; past one `parse` fails whole and never answers part of a
document. Natively, where every value read lives until the call returns, the parses of one call hold at most 256 MiB of
strings and numbers and four million values together: past that, `parse` fails (FLET3303). A lone `\u` surrogate in a
string is read as U+FFFD.

The three runtimes read alike: the virtual machine (System.Text.Json, `StandardJsonModule`), the C backend (its own
reader in `FletCDom.cs`, `FROGLET_JSON_RT`) and the web build (froglet-lib.js chunk `fj`, a reader of its own rather
than `JSON.parse`, so that an object keeps the text's order and numbers keep their text). `Json_ReadsAsTheNativeRuntimeDoes`
(Froglet.Js.Tests) compares them on order, repeated names, escapes, surrogates and numbers.

Natively a `Json` is a handle into the document the runtime parsed, valid until the call from the host that parsed it
returns: one kept in a global and read in a later listener fails with FLET3302. Keep what you need as Froglet values
(Strings, Ints, records). On the web and the virtual machine it lives as long as it is referenced.
