# std.fory

Source: Bundled/std.fory/project.pad. Apache Fory XLang encoding of Froglet values. Modules: `std.fory`. Tiers: vm, il.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.fory/interfaces/fory.fleti:

- `fun decode<T>(bytes: List<UInt8>): Result<T, Error>`: Library version: 0.1.0 Froglet API: V1 Decodes an Apache Fory XLang message into a T; malformed or mismatched bytes give Err. @param bytes A whole XLang message.
- `fun encode<T>(value: T): List<UInt8>`: Encodes value in the Apache Fory XLang binary format, following its static type T. @param value The value to encode.
- `fun headerStyle(style: String): Void`: Chooses the header byte written: "spec" (0x01, the default) or "guide" (0x02). Both are read. @param style "spec" or "guide".
- `fun register<T>(namespace: String, name: String): Void`: Names the record or enum T on the wire, as the peer registers it (namespace may be empty). @param namespace The peer's namespace. @param name The peer's type name.
- `fun registerId<T>(id: Int): Void`: Identifies the record or enum T on the wire by a numeric user type id instead of a name. @param id The peer's user type id, 0 to 4294967294.
- `fun schemaHash<T>(): Int`: The 64-bit hash of T's wire schema, to compare at a connection handshake.

No verified example includes this package.
