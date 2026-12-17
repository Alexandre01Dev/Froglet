# std.http

Source: Bundled/std.http/project.pad. A small HTTP/1.1 server whose routes are Froglet functions. Modules: `std.http`. Tiers: vm, il. Capabilities: net.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.http/interfaces/http.fleti:

- `fun escapeHtml(text: String): String`: Library version: 0.1.0 Froglet API: V1 Escapes &, <, >, " and ' so text can be placed inside HTML without changing its meaning. @param text Text to escape, typically something a visitor sent.
- `type HttpRequest`: 8 members, see types/HttpRequest.md.
- `type HttpResponse`: 5 members, see types/HttpResponse.md.
- `type HttpServer`: 10 members, see types/HttpServer.md.

No verified example includes this package.
