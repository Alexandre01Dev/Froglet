# std.fory

Encodes Froglet values in the Apache Fory XLang binary format and decodes them back. The same bytes travel between two
Froglet programs and between Froglet and programs that use the official Fory libraries (Java, Python, Go, Rust, C++,
JavaScript); a 64-bit schema hash tells two peers at a handshake whether their messages will decode.

## Use it

```froglet
include std.fory as fory;
```

Older programs write `include fory;`, which names the same module. Without `as`, the functions are reached
unqualified (`encode(value)`).

```froglet
include std.fory as fory;

record Vec2 { x: Float32, y: Float32 }
enum Message { Move(Int, Vec2), Chat(String, String), Leave(Int) }

// The peers agree on these names; a Java or Python peer registers the same ones.
fory.register<Vec2>("game", "Vec2");
fory.register<Message>("game", "Message");

List<UInt8> bytes = fory.encode(Message.Move(7, Vec2(x: 2.0, y: -2.5)));
match (fory.decode<Message>(bytes)) {
    Ok(message) => print(message, "in", bytes.length, "bytes"),
    Err(error) => print(error.code, error.message)
}

print("schema hash", fory.schemaHash<Message>());
```

## Functions

| Function | Does |
|---|---|
| `encode(value): List<UInt8>` | encodes a value following its **static** type: an `Int32` is a VARINT32, a `List<Float>` a FLOAT64_ARRAY |
| `decode<T>(bytes): Result<T, Error>` | decodes one whole message into a `T`; `T` may also come from the expected type, and `decode<Any>` reads whatever the message names |
| `schemaHash<T>(): Int` | a 64-bit hash of everything `T`'s wire form depends on: field order and types, nullability, nested types, wire names |
| `register<T>(namespace, name)` | names the record or enum `T` on the wire as the peer registers it (by default: its Froglet name, empty namespace) |
| `registerId<T>(id)` | identifies `T` by a numeric user type id instead, smaller on the wire; the peer registers the same id |
| `headerStyle(style)` | the header byte written: `"spec"` (0x01, the default) or `"guide"` (0x02); both are always read |

## Types on the wire

| Froglet | XLang |
|---|---|
| `Bool`, `Int8`, `Int16`, `Int32`, `Int` | BOOL, INT8, INT16, VARINT32, VARINT64 |
| `UInt8` to `UInt64`, `Float32`, `Float` | the unsigned forms, FLOAT32, FLOAT64 |
| `String`, `Duration` | STRING (written UTF-8), DURATION |
| `List<UInt8>`; a List of Bools or numbers | BINARY; the primitive arrays, copied in bulk |
| other `List<T>`, `Set<T>`, `Map<K, V>` | LIST, SET, MAP |
| `T?` | a nullable field, with a flag byte |
| a record | NAMED_STRUCT, or STRUCT with a registered id |
| an enum without payloads; with payloads | NAMED_ENUM or ENUM; NAMED_UNION or TYPED_UNION |
| `Any` | full type information per value |

Bytes are a `List<UInt8>`, which the runtime keeps as eight bytes per element, both into Froglet and out of it.

## Errors and limits

- A value with no XLang form is the runtime error FLET3301; a value that refers to itself is refused.
- Decoding fails closed: malformed, truncated or mismatched bytes are an `Err` with code FLET3302, never a crash.
  Every count is checked against the bytes left before anything is allocated, the total work is bounded by the input's
  length, nesting stops at 100 levels, and reserved bits, unknown type ids, dangling references and trailing bytes are
  refused.
- Not supported: Fory's compatible mode and meta share (such input is refused with a message naming the peer setting
  to change), custom serializers (EXT), TIMESTAMP, DATE, DECIMAL, float8 and out-of-band buffers. References a peer
  wrote are read; Froglet never writes them.

The std.codec package offers the same format under the codec name `"Binary"`, beside `"Json"` and `"Raw"`, and shares
the wire names `register` sets. Froglet.Fory/README.md in the Froglet repository records how each ambiguity of the
specification was settled.

## Capability

None.

## Where it runs

`tiers vm, il`: the bytecode VM and typed IL. Native C has no implementation yet: a function that calls it is refused
by the C backend and runs on the VM or typed IL.
