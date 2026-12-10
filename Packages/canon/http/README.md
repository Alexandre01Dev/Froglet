# canon.http

HTTP/1.1 in Froglet over canon.net: URLs, headers, requests and responses, the wire format read strictly, a client
and a server. Failures are `HttpError` values.

```froglet
import canon.http.{Client, describeError};
import canon.http.server.{Server};

match (Client().get("http://127.0.0.1:8080/frogs")) {
    Ok(response) => print(response.status, response.text()),
    Err(error) => print(describeError(error))
}

var server = Server();
server.get("/hello/{name}", fun(request: Request, response: Response) {
    response.setText("Hello, ${request.params["name"]}!");
});
server.listen("127.0.0.1", 8080);
```

- `Url.parse`, `resolve` (RFC 3986 with dot segments), `percentEncode`/`percentDecode`, `parseQuery`/`formatQuery`.
- `Fields`: case-insensitive headers, `hasToken`. `Request`, `Response` with text, HTML, JSON and byte bodies.
- The wire: chunked bodies, Content-Length checked (no request smuggling: TE plus CL, or two different CLs, are
  refused), limits on line length, header count and body size.
- `Client`: timeouts, redirects (credentials dropped across hosts), user agent. `https` over TLS, checked against the Mozilla roots or `rootsPem`;
  `Server.useTls(chainPem, keyPem)` serves HTTPS.
- `canon.http.server`: routes with `{name}` and `{*rest}`, 404, 405 with Allow, HEAD from GET, keep-alive, 400, 413,
  414, 431, 505 and 501 answers to bad requests.
