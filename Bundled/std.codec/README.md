# std.codec

Turns a value into bytes and back through a codec chosen by name: `"Json"`, `"Binary"` (Apache Fory XLang, the format
of std.fory) or `"Raw"`. These are the names user code gives a codec, so one call site can switch formats, and
`contentType` says what media type a transport announces for each.

## Use it

```froglet
include std.codec as codec;
```

Older programs write `include codec;`, which names the same module. Its function names differ from std.fory's, so a
file can include both.

```froglet
include std.codec as codec;

record Point { x: Float, y: Float, label: String }

Point point = Point(x: 1.5, y: -2.0, label: "frog");
for (name in ["Json", "Binary"]) {
    List<UInt8> bytes = codec.toBytes(name, point);
    Result<Point, Error> back = codec.fromBytes(name, bytes);
    print(name, codec.contentType(name), bytes.length, "bytes", back);
}

match (codec.fromBytes<String>("Raw", codec.toBytes("Raw", "ribbit"))) {
    Ok(text) => print(text),
    Err(error) => print(error.code, error.message)
}
```

## Functions

| Function | Does |
|---|---|
| `toBytes<T>(codec, value): List<UInt8>` | encodes a value with the named codec, following its static type `T` |
| `fromBytes<T>(codec, bytes): Result<T, Error>` | decodes one whole message into a `T`; `T` comes from `<...>` or from the expected type |
| `contentType(codec): String` | the media type a transport announces for the codec |

## The codecs

| Name | Content type | Bytes |
|---|---|---|
| `"Json"` | `application/json` | the JSON std.http's `response.json` writes (Sets as arrays, a variant with payloads as `{"Circle": 2.5}`); decoding builds the real type, or says which property is wrong; depth stops at 64 |
| `"Binary"` | `application/vnd.apache.fory.xlang` | Apache Fory XLang, with the wire names `fory.register` sets |
| `"Raw"` | `application/octet-stream` | a `List<UInt8>` as it is, a `String` as its UTF-8; no other type has a raw form |

## Errors

- Bytes that do not decode (malformed JSON, a property of the wrong type, invalid UTF-8 for `"Raw"`) are an `Err`
  with code FLET3302.
- A value the codec cannot encode, or a type it cannot decode into (`"Raw"` into anything but `List<UInt8>` or
  `String`), is the runtime error FLET3301.
- An unknown codec name is the runtime error FLET3303, whose message lists the codecs.

## Capability

None.

## Where it runs

`tiers vm, il`: the bytecode VM and typed IL.
