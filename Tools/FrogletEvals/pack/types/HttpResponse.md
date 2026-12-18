# HttpResponse

Module: `std.http`.
Sources: Bundled/std.http/interfaces/http.fleti (native type HttpResponse).

The response to a request; valid only inside its handler.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun header(name: String, value: String): HttpResponse`: Sets a response header and returns this response. Framing headers belong to the server. @param name Header name such as Cache-Control. @param value Header value; visible ASCII only.
- `fun html(body: String): Void`: Sends body as text/html in UTF-8. Escape visitor text with escapeHtml first. @param body HTML document or fragment.
- `fun json(value: Any): Void`: Sends value encoded as JSON: a Map becomes an object, a List an array, a record an object. @param value Map, List, record, String, number, Bool or null.
- `fun status(code: Int): HttpResponse`: Sets the status code (200 to 599) and returns this response. @param code Status code such as 201 or 404.
- `fun text(body: String): Void`: Sends body as text/plain in UTF-8. @param body Response text.

No verified example names this type.
