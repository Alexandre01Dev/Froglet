# std.codec

Source: Bundled/std.codec/project.pad. Values to bytes and back through the codecs a host knows, by name: Json, Binary, Raw. Modules: `std.codec`. Tiers: vm, il.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.codec/interfaces/codec.fleti:

- `fun contentType(codec: String): String`: Library version: 0.1.0 Froglet API: V1 The media type a transport announces for the named codec, such as application/json. @param codec "Json", "Binary" or "Raw".
- `fun fromBytes<T>(codec: String, bytes: List<UInt8>): Result<T, Error>`: Decodes bytes into a T with the named codec; malformed or mismatched bytes give Err. @param codec "Json", "Binary" or "Raw". @param bytes One whole message.
- `fun toBytes<T>(codec: String, value: T): List<UInt8>`: Encodes value with the named codec ("Json", "Binary" or "Raw"), following its static type T. @param codec "Json", "Binary" or "Raw". @param value The value to encode.

No verified example includes this package.
