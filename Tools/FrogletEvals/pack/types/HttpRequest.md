# HttpRequest

Module: `std.http`.
Sources: Bundled/std.http/interfaces/http.fleti (native type HttpRequest).

A request being answered; valid only inside its handler.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `property body: String`: The request body decoded as UTF-8. Read-only.
- `property form: Map`: Fields of an application/x-www-form-urlencoded body by name; empty for any other body. Read-only.
- `fun header(name: String): String?`: Returns the value of a header, matched without regard to case, or null. @param name Header name such as Content-Type.
- `property headers: Map`: Header values by lowercased name; repeated fields are joined by ', '. Read-only.
- `property method: String`: The request method, such as GET or POST. Read-only.
- `property params: Map`: Path parameters captured by the route, such as name for /frogs/{name}. Read-only.
- `property path: String`: The percent-decoded path, without the query string. Read-only.
- `property query: Map`: Decoded query parameters by name; the first value wins. Read-only.

No verified example names this type.
