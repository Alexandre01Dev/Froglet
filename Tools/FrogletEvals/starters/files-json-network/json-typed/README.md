# files-json-network/json-typed

JSON read into records and written from them with `std.json`: `json.encode<T>(value)` and `json.decode<T>(text)`.
A nullable member (`String?`) may be `null` or missing; text that does not fit the type throws an `Error`.

Run: frog run main.flet

Change first: the records `Item` and `Cart`, to the shape of your JSON.
