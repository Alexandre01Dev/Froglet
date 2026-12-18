# std.json

Source: Bundled/std.json/project.pad. JSON values: parse, and decode into a Froglet type. Modules: `std.json`. Tiers: vm, il, c, web.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Tools/Ccmel/host-surface.txt (function lines of std.json):

- `fun decode<T>(text: Any): T`
- `fun encode<T>(value: T): String`
- `fun parse(text: String): Json`
- `fun tryParse(text: String): Json?`
- `fun quote(text: String): String`
- `fun $Json.get(receiver: Json, key: String): Json?`
- `fun $Json.at(receiver: Json, index: Int): Json?`
- `fun $Json.has(receiver: Json, key: String): Bool`
- `fun $Json.keys(receiver: Json): List<String>`
- `fun $Json.items(receiver: Json): List<Json>`
- `fun $Json.length(receiver: Json): Int`
- `fun $Json.text(receiver: Json): String`
- `fun $Json.int(receiver: Json): Int`
- `fun $Json.float(receiver: Json): Float`
- `fun $Json.bool(receiver: Json): Bool`
- `fun $Json.isNull(receiver: Json): Bool`
- `fun $Json.isString(receiver: Json): Bool`
- `fun $Json.isNumber(receiver: Json): Bool`
- `fun $Json.isArray(receiver: Json): Bool`
- `fun $Json.isObject(receiver: Json): Bool`

Types: `Json` (types/Json.md).

No verified example includes this package.
