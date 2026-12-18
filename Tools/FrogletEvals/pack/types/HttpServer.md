# HttpServer

Module: `std.http`.
Sources: Bundled/std.http/interfaces/http.fleti (native type HttpServer).

An HTTP/1.1 server whose routes are Froglet functions.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `init()`: Creates a server with no routes; call listen to start it.
- `fun get(path: String, handler: fun(HttpRequest, HttpResponse): Void): Void`: Answers GET (and HEAD) requests whose path matches with handler. @param path Route path such as /frogs/{name}. @param handler Function called with the request and its response.
- `fun listen(port: Int, address?: String): Void`: Starts accepting connections; requests are answered while the host drains its scheduler. @param port TCP port, or 0 for any free port. @param address Address to bind: 127.0.0.1 by default; 0.0.0.0 exposes the server to the network.
- `property listening: Bool`: Whether the server is accepting connections. Read-only.
- `fun notFound(handler: fun(HttpRequest, HttpResponse): Void): Void`: Answers requests no route matches; the response starts with status 404. @param handler Function called with the request and its response.
- `property port: Int`: The bound TCP port, or 0 when not listening. Read-only.
- `fun post(path: String, handler: fun(HttpRequest, HttpResponse): Void): Void`: Answers POST requests whose path matches with handler. @param path Route path such as /echo. @param handler Function called with the request and its response.
- `fun route(method: String, path: String, handler: fun(HttpRequest, HttpResponse): Void): Void`: Answers requests with any method whose path matches with handler. @param method HTTP method such as PUT or DELETE; case-insensitive. @param path Route path such as /frogs/{name}. @param handler Function called with the request and its response.
- `fun stop(): Void`: Stops accepting connections. A response being written still goes out.
- `property url: String`: The base URL, such as http://127.0.0.1:8080, or an empty String. Read-only.

No verified example names this type.
