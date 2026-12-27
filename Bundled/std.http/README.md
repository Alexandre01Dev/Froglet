# std.http

A small HTTP/1.1 server whose routes are Froglet functions: each handler receives the request and the response it
writes, as text, HTML or JSON. It binds to the local machine unless told otherwise, and refuses malformed requests
itself.

## Use it

```froglet
include std.http;
```

Older programs write `include http;`, which names the same module.

```froglet
include std.http;

record Frog { name: String, color: String }

List<Frog> frogs = [
    Frog(name: "treefrog", color: "green"),
    Frog(name: "bullfrog", color: "brown"),
];

fun listFrogs(request: HttpRequest, response: HttpResponse): Void {
    response.json({ count: frogs.length, frogs: frogs });
}

fun frogPage(request: HttpRequest, response: HttpResponse): Void {
    String name = str(request.params.get("name", ""));
    for (frog in frogs) {
        if (frog.name == name) {
            response.html("<h1>${frog.name}</h1><p>${frog.color}</p>");
            return;
        }
    }
    response.status(404).html("<p>No frog is called ${escapeHtml(name)}.</p>");
}

HttpServer server = HttpServer();
server.get("/api/frogs", listFrogs);
server.get("/frogs/{name}", frogPage);
server.listen(8080);
print("ready at ${server.url}");
```

`frog run server.flet` serves until Ctrl+C; `frog run --port <n>` imposes another port, and `--il` runs the same file
on typed IL. The example Examples/Froglet/web_server in the Froglet repository adds a form, a query string and a
custom 404 page.

## HttpServer

| Member | Does |
|---|---|
| `HttpServer()` | a server with no routes |
| `get(path, handler)` | answers GET, and HEAD, on a path such as `/frogs/{name}` |
| `post(path, handler)` | answers POST |
| `route(method, path, handler)` | answers any method, such as PUT or DELETE (case-insensitive) |
| `notFound(handler)` | answers what no route matches; the response starts with status 404 |
| `listen(port, address)` | starts accepting connections; port 0 takes any free port; the address is 127.0.0.1 unless given (0.0.0.0 exposes the server to the network) |
| `stop()` | stops accepting connections; a response being written still goes out |
| `listening`, `port`, `url` | whether it accepts connections, the bound port, the base URL such as `http://127.0.0.1:8080` |

A handler is any `fun(HttpRequest, HttpResponse): Void`.

## HttpRequest and HttpResponse

| Member | Gives or does |
|---|---|
| `request.method`, `request.path` | the method, and the percent-decoded path without the query string |
| `request.query` | the decoded query parameters by name; the first value wins |
| `request.params` | the path parameters the route captured, such as `name` |
| `request.headers`, `request.header(name)` | the headers by lowercased name; one header, matched without regard to case, or null |
| `request.body`, `request.form` | the body as UTF-8 text; the fields of a form-encoded body by name |
| `response.status(code)` | sets the status (200 to 599) and returns the response |
| `response.header(name, value)` | sets a header (visible ASCII only) and returns the response; framing headers belong to the server |
| `response.text(body)`, `response.html(body)` | sends text/plain or text/html in UTF-8 |
| `response.json(value)` | sends a Map as an object, a List as an array, a record as an object |
| `response.bytes(body, type)` | sends a `List<UInt8>` as it is, under the type given, such as a picture or a file compressed already (native programs) |
| `response.events()` | keeps the answer open and gives an `HttpEvents` (native programs) |
| `escapeHtml(text)` | escapes `&`, `<`, `>`, `"` and `'`: pass visitor text through it before it goes into HTML |

Both are valid only inside their handler.

A file that is compressed already goes out so:

```froglet
if ((request.header("Accept-Encoding") ?? "").contains("gzip")) {
    response.header("Content-Encoding", "gzip").header("Vary", "Accept-Encoding").bytes(packed, "text/html; charset=utf-8");
}
```

## Speaking first: HttpEvents

An answer that stays open lets the server tell a page what happens when it happens (`text/event-stream`, which a browser reads
with `EventSource`). `response.events()` sends the head at once and gives an `HttpEvents`, which outlives its handler: keep
it, and send from any other handler.

```froglet
include std.http;

List<HttpEvents> followers = [];
HttpServer server = HttpServer();
server.get("/changes", fun(request: HttpRequest, response: HttpResponse) {
    followers.add(response.events());
});
server.post("/say", fun(request: HttpRequest, response: HttpResponse) {
    for (follower in followers) { follower.send(request.body); }
    followers = followers.filter(fun(follower: HttpEvents): Bool => follower.open);
    response.status(204);
});
server.listen(8080);
```

| Member | Does |
|---|---|
| `follower.send(data, event)` | sends one event: `data` may have several lines, `event` is its name, "message" unless given; false when the visitor is gone or too far behind |
| `follower.open` | whether the visitor is still there, as far as the server knows |
| `follower.close()` | ends the answer once what was sent has gone out; letting go of the last reference to it does the same |

- **Nobody waits for a slow visitor.** `send` adds to what waits for them and returns. Past 256 KiB that they do not take, or
  30 seconds without taking anything, they are let go; `EventSource` connects again by itself, so begin with what they have to
  know, and not only with what changes. An event has 1 MiB at most.
- **1024 open answers for a server**, which are not among its 256 other connections: the next one is answered 503. When the
  system gives the program fewer files, it is half of them.
- **A comment every 15 seconds** of silence keeps the ways between them open, and tells the server who is gone.
- **`stop()`, Ctrl+C and SIGTERM end them all**, once what waits has gone out, 2 seconds at most.
- After `events()` the rest of the response is refused: its status and its headers have gone. A handler that fails after it
  ends the answer.
- A browser opens six connections to one address over HTTP/1.1, open answers included: a seventh tab of the same page waits.

## How it serves

Froglet code runs on one thread, one handler at a time: the next one starts once all the first left running is over,
its futures and timers included. Under the frog written in C#, sockets are served on thread-pool threads meanwhile. In a
native program the same thread does both, so while a handler computes, nothing is read or refused: each turn of its loop answers
the requests that are whole, for 5 ms or the one handler that takes longer, then looks at every socket again. The server refuses
malformed or oversized requests itself (400, 413, 431, 501, 505), and refuses response headers that would split the
response.

## Capability

`net`. A package whose code includes std.http declares `capabilities net` in its `project.pad` (otherwise FLET1736),
and `frog add` records the grant in `frog.lock`. An application says which endpoints it may use, and `frog run` grants
only those:

```froglet
project site {
    include std
    capability net "localhost:8080"
}
```

Listening on an endpoint not granted is refused at run time with FLET3006.

## Where it runs

`tiers vm, il`, the bytecode VM and typed IL, with the frog written in C#; native programs, with the one written in
Froglet (`Tools/FletLlvm/runtime/fletllvm-http.h`). Not the C backend, not a C library (`listen` fails there with
FLET3201), not the web build.

A native program answers as the C# frog does, byte for byte (`Tools/FrogCliSelfHost/tests/HttpServer.sh`), but for this:

- `response.bytes()` and `response.events()` are its own (`Tools/FrogCliSelfHost/tests/HttpEvents.sh`);
- a form of more than 10000 fields reads as one that cannot be decoded, without any field;
- the line printed when a handler fails shows the control characters of a path as `%0A`, and has its file and line in a
  program that `frog run` starts, not in one that `frog build` makes;
- a script outside of a project may listen: the C# frog grants it nothing.
