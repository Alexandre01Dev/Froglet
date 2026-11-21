# Froglet.Fory — Apache Fory XLang for Froglet

One binary format for Froglet, decided in Part G of `LILLYFRAME_PLAN.md`: the **Apache Fory XLang** wire format,
an open specification under the Apache License 2.0. The same bytes travel between two Froglet programs and between
Froglet and programs that use the official Fory libraries (Java, Python, Go, Rust, C++, JavaScript). User code names
only a codec — `Json`, `Binary` (this format) or `Raw` — and a 64-bit schema hash guards protocol compatibility at a
handshake.

This was implemented from the specification (version 1.7, `fory.apache.org/docs/specification/xlang_serialization_spec`
and its type mapping and implementation guide pages). No source was copied from the Fory repositories, and no Fory
library was installed.

```flet
record Point { x: Float, y: Float, label: String }

List<UInt8> bytes = fory.encode(Point(x: 1.5, y: -2.0, label: "frog"));
match (fory.decode<Point>(bytes)) {
    Ok(point) => print(point),
    Err(error) => print(error.code, error.message)   // FLET3302: what is wrong, and at which byte
}
```

## Where it lives, and why it is not a `frog add` package

`Froglet.Fory` is a separate assembly holding two **host modules**, `fory` and `codec`. A host opts in with
`builder.AddForyModules()`. `froglet` (Tools/FrogletCli) and `frog run` (Tools/FrogCli) do so. A host that does not
call it has neither module. The language core (`Froglet.dll`, `std`) does not carry the format. It gained only the
general compiler feature the codec needs, reified type parameters on native functions (below).

It is not a `frog add fory` package. A frog package ships Froglet source, plus C libraries reached through `extern`.
The codec cannot be either:

- In Froglet source, it would need bit-level float access, UTF-8 encoding and bulk copies, which Froglet does not
  have. It would also run an interpreter-speed loop per byte.
- As a C library behind `extern`, it would see only scalars, lists of scalars and scalar records. It could not build
  the program's records, enums and maps.
- Its decoder needs the static type `T` of `fory.decode<T>`. Only the compiler has `T`, through the reified type
  parameter.

A host module is therefore the only form that can express it. It is kept out of the core all the same: it is its own
assembly, and a host opts in.

## API

| Function | Meaning |
|---|---|
| `fory.encode(value): List<UInt8>` | Encodes `value` following its **static** type (an `Int32` is a VARINT32, a `List<Float>` a FLOAT64_ARRAY). A value with no XLang form is runtime error FLET3301. |
| `fory.decode<T>(bytes): Result<T, Error>` | Decodes one whole message into a `T`. Malformed, truncated or mismatched bytes are `Err` with code FLET3302, never a crash. `T` may also come from the expected type: `Result<Point, Error> r = fory.decode(bytes);`. `fory.decode<Any>` reads whatever the message names. |
| `fory.schemaHash<T>(): Int` | A 64-bit hash of everything `T`'s wire form depends on: field order, field types, nullability, nested types and wire names. Two peers that send it at connection time know whether their messages will decode. |
| `fory.register<T>(namespace, name)` | Names the record or enum `T` on the wire as the peer registered it. By default a type is named by its Froglet name in the empty namespace. |
| `fory.registerId<T>(id)` | Identifies `T` by a numeric user type id instead (STRUCT, ENUM, TYPED_UNION). It is smaller on the wire, and the peer must register the same id. |
| `fory.headerStyle("spec" \| "guide")` | The header byte written; both are always read (see "Ambiguities"). |
| `codec.toBytes(codec, value)`, `codec.fromBytes<T>(codec, bytes)`, `codec.contentType(codec)` | The same operations behind the codec name: `"Json"`, `"Binary"` or `"Raw"`. |

Both modules are reachable qualified (`fory.encode`) with no `include`. Under a project manifest, `include fory;` and
`include codec;` bring them in, and the qualified form keeps working. The two modules use different function names,
so one source can include both.

Bytes are a `List<UInt8>`. Froglet has no dedicated byte type yet, and the runtime keeps such a list as a `long[]`.
Crossing the boundary therefore costs eight bytes per message byte, both into Froglet and out of it. A future value
type for bytes would remove that cost. The C# API (`IFletCodec`, `ForySchema`) works on `byte[]` and spans.

## Codecs

`IFletCodec` (Codecs/IFletCodec.cs) is the one interface the networking DSL will use. It has `Name`, `ContentType`,
`Encode(context, runtimeType, value)` and `Decode(context, runtimeType, bytes)`. Both directions are typed by a
runtime type name, which is what the compiler passes to a reified native and what a server takes from a handler's
parameter contract. `FletCodecs` resolves `codec: Json | Binary | Raw` by name.

- **Json** reuses the HTTP module's writer (`HttpJson`, what `response.json` sends). That writer now also writes
  Sets as arrays, and variants with payloads externally tagged (`{"Circle": 2.5}`, `{"Rect": [1, 2]}`). Decoding
  follows the same plans as Binary, so `codec.fromBytes<Point>("Json", bytes)` builds a real `Point`, or says which
  property is wrong (`JSON at $.y: 3000000000 does not fit in Int32.`). Depth is capped at 64.
- **Binary** is this format, with the wire names that `fory.register` sets (the two modules share them).
- **Raw** handles `List<UInt8>` as is and `String` as UTF-8. Invalid UTF-8 is an `Err`.

## Type mapping

| Froglet | XLang (type id) | Java | Python (pyfory) | Rust |
|---|---|---|---|---|
| `Bool` | BOOL (1) | `boolean` | `bool` | `bool` |
| `Int8`, `Int16` | INT8 (2), INT16 (3) | `byte`, `short` | `pyfory.int8/int16` | `i8`, `i16` |
| `Int32` | VARINT32 (5) | `int` | `pyfory.int32` | `i32` |
| `Int` / `Int64` | VARINT64 (7) | `long` | `int` | `i64` |
| `UInt8`, `UInt16` | UINT8 (9), UINT16 (10) | — | `pyfory.uint8/uint16` | `u8`, `u16` |
| `UInt32`, `UInt64` | VAR_UINT32 (12), VAR_UINT64 (14) | — | `pyfory.uint32/uint64` | `u32`, `u64` |
| `Float32`, `Float` | FLOAT32 (19), FLOAT64 (20) | `float`, `double` | `pyfory.float32`, `float` | `f32`, `f64` |
| `String` | STRING (21), written UTF-8 | `String` | `str` | `String` |
| `Duration` | DURATION (37): varint64 s + int32 ns | `Duration` | `timedelta` | `Duration` |
| `List<UInt8>` | BINARY (41) | `byte[]` | `bytes` | `Vec<u8>` |
| `List<Bool/Int8/Int16/Int32/Int/UInt16/UInt32/UInt64/Float32/Float>` | BOOL_ARRAY … FLOAT64_ARRAY (43–56), in bulk | `int[]`, `double[]`, … | `pyfory.Int32Array` …, numpy | `Vec<i32>`, `Vec<f64>`, … |
| `List<T>` (other T), `Set<T>` | LIST (22), SET (23) | `List`, `Set` | `list`, `set` | `Vec`, `HashSet` |
| `Map<K, V>` | MAP (24), chunked | `Map` | `dict` | `HashMap` |
| `T?`, `Optional<T>` | the field is nullable: a flag byte | `@Nullable` field | `Optional[T]` | `Option<T>` |
| record | NAMED_STRUCT (29), or STRUCT (27) + id | record / POJO | `@dataclass` | `#[derive(ForyObject)] struct` |
| enum without payloads | NAMED_ENUM (26), or ENUM (25) + id; value = ordinal | `enum` | `enum.Enum` | `enum` |
| enum with payloads | NAMED_UNION (35), or TYPED_UNION (34) + id | sealed union | `typing.Union` | data-carrying `enum` |
| `Any` | full type information per value | `Object` | any | — |

### Enums with payloads

The specification has no enum with payloads, but it has unions. A union holds a case id and exactly one value per
case, written in full: reference flag, type information, data. A Froglet enum with payloads is written as that union:

- The **case id** is the variant's ordinal. Froglet variants have no explicit tags, so reordering variants changes
  the wire. The schema hash catches this.
- A variant **without payload** has a null case value (NULL_FLAG). An explicit NONE value is read as well.
- A variant with **one payload** has that payload as its case value, written with its own static type.
- A variant with **several payloads** has a LIST of them as its case value. Each element carries its type, because a
  union case holds one value and the specification asks multi-field cases to be an explicit aggregate.

Example: `Shape.Circle(1.5)`, with `Shape` registered as id 3, is
`01 FF 22 03 01 FF 14 000000000000F83F`. The bytes are: header, NOT_NULL, TYPED_UNION #3, case 1, NOT_NULL,
FLOAT64, 1.5.

## Specification coverage

**Implemented, on the VM and typed IL**

- The header bitmap (XLang bit). Both header forms in circulation are read (see "Ambiguities").
- All four reference flags. NULL_FLAG and NOT_NULL_VALUE_FLAG are written. REF_VALUE_FLAG and REF_FLAG are read, so a
  peer's back reference resolves to the same value. A self-referencing (cyclic) value is refused.
- The type ids 1–56 that Froglet can represent, and user ids written after their kind as a varuint32.
- bool, int8/16, fixed int32/int64, VARINT32/VARINT64 (ZigZag), the 9-byte PVL varuint64, TAGGED_INT64 and
  TAGGED_UINT64, all unsigned forms, float32 and float64. float16 and bfloat16 are read and widened.
- Strings: UTF-8 is written; LATIN1, UTF-16 and UTF-8 are read. The header is varuint36_small.
- Meta strings in all five encodings (UTF8, LOWER_SPECIAL, LOWER_UPPER_DIGIT_SPECIAL, FIRST_TO_LOWER_SPECIAL,
  ALL_TO_LOWER_SPECIAL). The encoding is chosen by the specification's selection rule, with the context-dependent
  special characters (`.` `_` for namespaces, `$` `_` for type names). Session deduplication applies, including the
  64-bit hash form for strings over 16 bytes.
- LIST and SET with every elements-header shape: declared, same type, per-element types, null markers and reference
  tracking. The writer uses declared elements in struct fields and a shared element type at the root.
- MAP in chunks of up to 255 pairs, with declared or per-chunk key and value types. A pair with a null side is a
  chunk of its own.
- Primitive arrays and BINARY as a varuint32 byte count followed by little-endian elements, copied in bulk.
- STRUCT and NAMED_STRUCT in schema-consistent mode, with the specification's field order (described below).
- ENUM and NAMED_ENUM. UNION, TYPED_UNION and NAMED_UNION for enums with payloads.
- DURATION, with the specification's normalization: −0.5 s is (−1 s, 500 000 000 ns).
- MurmurHash3 x64_128, used for meta strings and for the schema hash.

The field order is the specification's. Non-nullable primitives come first, fixed width before varint, then by size
descending, type id, then snake_case name. Nullable primitives come next, in the same order. Everything else comes
last, by name. Only nullable fields carry a flag byte. Non-polymorphic fields carry no type information, and `Any`
fields carry it in full.

**Left out, with reasons**

- **Compatible mode and meta share** (COMPATIBLE_STRUCT, NAMED_COMPATIBLE_STRUCT, shared TypeDefs). The page leaves
  key details unstated, including the 2-bit field-name encoding codes. A guessed TypeDef would fail silently against
  real peers. Froglet peers agree on schemas through the schema hash instead. Such input is refused with a message
  that names the peer setting to change (Java `CompatibleMode.SCHEMA_CONSISTENT`, pyfory `compatible=False`).
- **The per-struct 4-byte class-version hash.** The specification writes it only when class-version checking is on,
  and gives no seed for it. `fory.schemaHash` covers the same need once per connection instead of once per value.
- **Writing references.** Froglet records and enums are values, and lists are written by content. Reading references
  is supported.
- **EXT and NAMED_EXT** (custom serializers), **TIMESTAMP, DATE, DECIMAL, float8**, and **out-of-band buffers.**
  Froglet has no type to hold them. They are refused when read.
- **Native C backend.** See below.

## Ambiguities in the specification, and what was chosen

The specification leaves some points open. Each choice below is recorded, and `Tools/ForyInterop/interop.sh` checks it
against a real peer.

- **Header.** The specification page says bit 0 (0x01) is the XLang flag. The implementation guide says bit 0 means
  "null root" and bit 1 (0x02) is XLang. The writer follows the specification by default. The reader accepts 0x01,
  0x02 and 0x03 (a null root in the guide's form). `fory.headerStyle("guide")` writes 0x02.
- **Meta string header.** The page gives two forms. The chosen one is the deduplication section's: varuint32
  `length << 1`, then an encoding byte (or, past 16 bytes, an 8-byte hash whose low byte is the encoding), then the
  bytes. A reference is `((id + 1) << 1) | 1`.
- **LOWER_SPECIAL packing.** Codes are written most significant bit first, starting at bit 1. Bit 7 of byte 0 tells
  the reader to drop a trailing character when the padding could hold one. Byte count is `ceil((5n + 1) / 8)`. These
  are the only reading of the pseudocode that round-trips every length, which a test checks.
- **Primitive array length.** It is the byte count, as the implementation guide's pseudocode reads it.
- **BINARY.** A varuint32 byte count, then the bytes: the guide's one-byte case of a primitive array.
- **TAGGED_INT64.** The 9-byte form is the byte `0x01` followed by eight bytes. The page's read pseudocode
  over-reads; this reading is the write side's.
- **snake_case.** The page names it without defining it. An underscore goes before an uppercase letter that follows
  a lowercase letter or a digit, or that ends an acronym (`HTTPCode` → `http_code`). The result is lowercased.

## Fail-closed decoding

The decoder is a network entry point, so every way bad input could go wrong ends in a decode error:

- Every count is compared with the bytes that remain before anything is allocated for it.
- An element budget of 1024 + 16 elements per input byte bounds the total work. This covers elements that cost no
  bytes, such as NONE values or empty structs.
- Nesting is capped at 100 levels.
- Reserved bits, unknown type ids, unknown flags, dangling references and trailing bytes are refused.
- A null where `T` is not nullable is refused.
- An integer that does not fit the target width is refused.

`Tests/Froglet.Tests/ForyDecoderSafetyTests.cs` covers each of these. It also runs a seeded 20 000-input random test
(mutations of valid messages, plus raw noise) that holds the decoder to `ForyFormatException` and nothing else. In
the modules, a decode error is always an `Err` value, never a thrown runtime error.

## Measurements

`dotnet run -c Release --project Tools/FrogletBenchmarks -- serialization` measures the codecs themselves, on values
a Froglet program built. Full report: `Tools/FrogletBenchmarks/Reports/serialization-2026-11-21.md`. Bytes are exact.
Times are medians of nine batches of about 100 ms each; this desktop varies by tens of percent from run to run.

| Value | Codec | Size | Encode | Encode allocates | Decode | Decode allocates |
|---|---|---:|---:|---:|---:|---:|
| one record | Binary, named types | 56 B | 185 ns | 288 B | 265 ns | 544 B |
| one record | Binary, registered ids | 49 B | 92 ns | 48 B | 197 ns | 488 B |
| one record | Json | 108 B | 538 ns | 928 B | 1.06 µs | 992 B |
| 1000 records | Binary, named types | 38.8 kB | 76.7 µs | 288 B | 134 µs | 368.3 kB |
| 1000 records | Binary, registered ids | 38.8 kB | 80.1 µs | 48 B | 127 µs | 368.2 kB |
| 1000 records | Json | 101.1 kB | 463 µs | 445.7 kB | 909 µs | 908.3 kB |
| 100000 floats | Binary | 800 kB | 122 µs | 48 B | 253 µs | 2401 kB |
| 100000 floats | Json | 1361.5 kB | 9.87 ms | 7008.9 kB | 13.2 ms | 7760.9 kB |

The record is `Player { id: Int, name: String, position: Vec2, health: Int16, alive: Bool, score: Float }`.
Compared with Json:

- Binary is 1.9× smaller for one record, 2.6× for a list of records and 1.7× for floats.
- Encoding is 3–80× faster and decoding 4–50× faster. Floats show the largest gain, because they are one bulk copy.
- Encoding allocates almost nothing: the writer is reused, and a list is read in place.
- Decode allocation is the Froglet values themselves. A `List<Float>` of 100 000 is 2.4 MB of 24-byte values.

Named types cost their namespace and name once per message. Deduplication repeats them as a single byte, and
decoded names are cached. For tiny messages such as an enum case, that cost can exceed the JSON text. The example
`Examples/Froglet/fory/messages.flet` shows sizes per message; `fory.registerId` removes the cost.

## Native C

Typed IL calls natives as the VM does, now with the runtime in hand. The native C backend reaches a host function
only through a C implementation registered in `CNativeFunctions`, and fory has none yet. A function that calls fory is
therefore refused as a whole with a FLETC15xx reason and runs on the VM or IL. `ForyNativeBackendTests` pins this
behaviour.

The C runtime already has the metadata a native codec needs: record definitions with typed slots and list element
definitions. The planned design has the C emitter turn each `fory.encode/decode` call into a call to a plan table it
generates from the same record metadata (field order, wire ids, meta string bytes). A small C interpreter of that
table, in a `froglet-rt-fory.h` beside the runtime, would then do the encoding. Doing that in this change meant deep
edits to the C emitter, which another session is changing right now.

## Interoperability with the official libraries

`Tools/ForyInterop/interop.sh` runs once the official Python library is installed:

```bash
python3 -m pip install pyfory
Tools/ForyInterop/interop.sh
```

pyfory writes eleven messages: scalars, a list, a map, bytes, a named dataclass, an enum, and a dataclass registered
by id. Froglet decodes each of them on the VM and on IL, then writes its own messages, plus the header in the guide's
form. pyfory decodes those. Every case prints PASS or FAIL with its bytes. The Froglet half was run against Froglet's
own messages (22/22). The Python half has not been run here, because installing pyfory is the user's call. A Java
peer needs `org.apache.fory:fory-core`, built with `.withLanguage(Language.XLANG)`, ref tracking off and schema-consistent
mode, with the same registrations (`fory.register(Point.class, "demo", "Point")`).
