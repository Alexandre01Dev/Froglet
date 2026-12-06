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
| `tryParse(text: String): Json?` | the document, or null where `parse` fails with FLET3303 (a message that may not be JSON: an empty answer, an error page) |
| `quote(text: String): String` | the text as a JSON string literal, as `JSON.stringify` writes it |
| `get(name): Json?` | an object's member (the last of that name), else null |
| `has(name): Bool` | whether an object has the member |
| `at(index): Json?` | an array's element, else null |
| `keys(): List<String>` | an object's names, each once, in the text's order (a repeated name at its first place) |
| `items(): List<Json>` | an array's elements (empty for anything else) |
| `length: Int` | an array's elements, an object's distinct names, a string's UTF-16 units; 0 otherwise |
| `text: String` | a string's text; a number's text as written; `true`, `false`, `null`; "" for an array or object |
| `int: Int` | a number: exact when its text is an integer that fits 64 bits (9007199254740993 stays itself), else truncated (0 past the range); 0 for anything else |
| `float: Float` | a number's value as the nearest Float (`1e400` is infinity); 0.0 for anything else |
| `bool: Bool` | true only for `true` |
| `isNull`, `isString`, `isNumber`, `isArray`, `isObject` | the value's kind |

Bounds: 32 MiB of text, 256 levels, a million values; past one `parse` fails whole (and `tryParse` answers null) and never answers part of a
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

## Typed decoding: `json.decode<T>(text)`

`json.decode<Order>(text)` reads JSON text straight into Froglet values of the type written between the brackets,
and fails with a message naming where the text and the type part ways:

```froglet
include std.json as json;

record Item { name: String, price: Float, tags: List<String>, note: String? }
record Order { id: Int, items: List<Item>, paid: Bool, extra: Map<String, Int>, raw: Json?, parent: Order? }

onMessage(fun(channel: String, payload: String) {
    const order = json.decode<Order>(payload);
    for (item in order.items) {
        console.log(item.name + " " + item.price.toFixed(2));
    }
});
```

It reads:

| Type | From |
|---|---|
| `Int` | a number whose text is an integer within 64 bits (`1.5`, `1e3` and `9223372036854775808` are refused) |
| `Float` | any number (`7` is 7.0) |
| `Bool`, `String` | `true`/`false`; a string |
| `Json` | any value, kept as it is |
| `T?` | `null` or what `T` reads; a member of an optional type may also be missing |
| `List<T>` | an array, each element read as `T` (`List<Int?>` takes `null` elements) |
| `Map<String, T>` | an object, each member read as `T`, in the text's order (a repeated name keeps its last value) |
| a record | an object: each field read from the member of its name; members the record does not have are ignored |

Records are the non-generic ones declared in the same file, nesting and referring to themselves as they like
(`parent: Order?`). Anything else (Any, a generic record, Set, a Map with keys other than String, a function type,
a record of another file) is FLET3306 when compiled, as is `json.decode` without its type. The argument is the text,
or a `Json` already parsed (`json.decode<List<Item>>(model.get("items"))`); text that is not JSON is `parse`'s
FLET3303, with the same bounds.

A value of the wrong shape is a run-time error, FLET2010, whose message gives the path from the document's root:

```
json.decode: at $.items[0].price: expected a Float, found a String.
json.decode: at $.id: expected an Int, found the number 1.5.
json.decode: $.paid is missing (expected a Bool).
json.decode: at $.extra["a b"]: expected an Int, found a String.
json.decode: at $: expected an object (Order), found an array.
```

How it works: for each type a module decodes, the compiler writes Froglet decoder functions into the module
(`FletJsonDecodeSynthesis`: one function per type met, records and collections calling each other) and turns the call
into a call to the entry for that type, `__jdt_<type>` for text and `__jdj_<type>` for a `Json`. The decoders use
`parse`, the `Json` members and `panic`, so the virtual machine, the C backend and the web build read the same values
and fail with the same messages: `JsonDecode_ReadsTypedValuesAsTheVirtualMachine` and
`JsonDecode_FailsAsTheVirtualMachineNamingWhere` (Froglet.Js.Tests) compare the web build with the virtual machine,
`JsonDecodeReadsTypedRecordsAndNamesWhereItFails` (Froglet.Tests, `CLibraryTests`) the C library with the same
messages. The names starting with `__jd` are the compiler's: a module should not declare its own.
