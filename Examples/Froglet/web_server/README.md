# A web server written in Froglet

`server.flet` is an HTTP/1.1 server whose every route is a Froglet function. It serves:

| Route | What it shows |
|---|---|
| `GET /` | an HTML page with links and a form |
| `GET /api/frogs` | a JSON endpoint; `?color=verte` filters it through the query string |
| `GET /grenouilles/{name}` | a route with a path parameter; an unknown name gets a 404 written by the handler |
| `POST /echo` | the form target: echoes every field it received, HTML-escaped |
| anything else | the custom 404 page registered with `server.notFound` |

The pages are in French; the code is not.

## Run it

From the repository root:

```bash
dotnet run --project Tools/FrogletCli/FrogletCli.csproj -- Examples/Froglet/web_server/server.flet
```

It listens on `http://127.0.0.1:8080` until Ctrl+C. Two options of the CLI matter here:

- `--port <n>` imposes another port, whatever the script asks for (`--port 0` picks a free one);
- `--il` runs the same file on the typed IL tier instead of the bytecode VM.

```bash
dotnet run --project Tools/FrogletCli/FrogletCli.csproj -- --il --port 8081 Examples/Froglet/web_server/server.flet
```

## Try every route

```bash
curl -i http://127.0.0.1:8080/
```

```bash
curl http://127.0.0.1:8080/api/frogs
```

```bash
curl "http://127.0.0.1:8080/api/frogs?color=verte"
```

```bash
curl -i http://127.0.0.1:8080/grenouilles/rainette
```

```bash
curl -i http://127.0.0.1:8080/grenouilles/inconnue
```

```bash
curl -i --data-urlencode "name=Ada" --data-urlencode "message=<b>Coâ</b> & bonjour" http://127.0.0.1:8080/echo
```

```bash
curl -i http://127.0.0.1:8080/nulle-part
```

Each answered request is logged on the server's console, as `GET /api/frogs -> 200 (0.6 ms)`.

## How it fits together

- `include http;` brings in the `http` native module (`Froglet/StandardLibrary/Http`, contract in
  `Froglet/Interfaces/http.fleti`): `HttpServer`, `HttpRequest`, `HttpResponse` and `escapeHtml`.
- A handler is any function taking `(request: HttpRequest, response: HttpResponse)`. A request exposes `method`,
  `path`, `query`, `headers`, `header(name)`, `params`, `body` and `form`; a response has `status(code)`,
  `header(name, value)`, `text(body)`, `html(body)` and `json(value)`, which encodes a `Map`, a `List` or a record.
- Sockets are served on thread-pool threads, but Froglet code runs on one thread only: each request is posted to the
  host's scheduler and its handler runs where the host drains it — here, the CLI's main thread.
- The server binds `127.0.0.1` unless `listen` is given another address, refuses malformed or oversized requests
  itself (400, 413, 431, 501, 505), and refuses response headers that would split the response.
