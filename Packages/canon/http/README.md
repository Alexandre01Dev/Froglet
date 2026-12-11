# canon.http

HTTP/1.1 in Froglet over canon.net: URLs, headers, requests and responses, the wire format read strictly, a client
and a server. Failures are `HttpError` values.

```froglet
import canon.http.{Client, Url, Request, Response, Fields, describeError};
import canon.http.server.{Server};

// A client: Client().get(url) gives the Response, or why there is none.
match (Client().get("http://")) {
    Ok(response) => print(response.status, response.text()),
    Err(error) => print(describeError(error))
}
match (Url.parse("https://frog.example:8443/pond/lily%20pad?depth=3#north")) {
    Ok(url) => print(url.scheme, url.hostName(), url.effectivePort(), url.target(), url.queryParameters().get("depth") ?? "-"),
    Err(error) => print(describeError(error))
}

// A server: routes are functions; server.listen("127.0.0.1", 8080) serves them, server.handle answers one request.
var server = Server();
server.get("/hello/{name}", fun(request: Request, response: Response): Void {
    response.setText("Hello, ${request.params.get("name") ?? "frog"}!");
});
Response answer = server.handle(Request.of("GET", "/hello/Kassina"));
print(answer.status, answer.text());
```

```output
not a URL: 'http://' has no host
https frog.example 8443 /pond/lily%20pad?depth=3 3
200 Hello, Kassina!
```

- `Url.parse`, `resolve` (RFC 3986 with dot segments), `percentEncode`/`percentDecode`, `parseQuery`/`formatQuery`.
- `Fields`: case-insensitive headers, `hasToken`. `Request`, `Response` with text, HTML, JSON and byte bodies.
- The wire: chunked bodies, Content-Length checked (no request smuggling: TE plus CL, or two different CLs, are
  refused), limits on line length, header count and body size.
- `Client`: timeouts, redirects (credentials dropped across hosts), user agent. `https` over TLS, checked against the Mozilla roots or `rootsPem`;
  `Server.useTls(chainPem, keyPem)` serves HTTPS.
- `canon.http.server`: routes with `{name}` and `{*rest}`, 404, 405 with Allow, HEAD from GET, keep-alive, 400, 413,
  414, 431, 505 and 501 answers to bad requests.
