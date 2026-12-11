# canon.ws

WebSockets in Froglet: `WebSocket.connect("ws://…")` on a client, `WebSocket.accept(stream, request)` on a server, then
`send`, `sendBinary`, `receive`, `ping` and `close`. Fragments are put together and pings answered inside `receive`.

```froglet
import canon.ws.{WebSocket, Message, WsError, describeError};
import canon.http.{Url, Request, Fields, readRequest};
import canon.net.{TcpServer, TcpStream};

// A client: connect, send, receive the answer, close.
fun chat(url: String): Result<String, WsError> {
    using var socket = WebSocket.connect(url, 5000)? {
        Bool sent = socket.send("hello")?;
        Message answer = socket.receive()?;
        sent = socket.close(1000, "bye")?;
        return Ok(answer.text());
    }
}

// Both ends in one program, on loopback. One thread cannot wait for its own answer, so the server's half of the
// handshake runs first, on the request the client is about to send (its key fixed here; connect makes a random one).
fun loopback(listener: TcpServer): Result<String, WsError> {
    TcpStream clientEnd = match (TcpStream.connect("127.0.0.1", listener.port(), 5000)) {
        Ok(stream) => stream,
        Err(error) => TcpStream()
    };
    TcpStream serverEnd = match (listener.accept(5000)) {
        Ok(stream) => stream,
        Err(error) => TcpStream()
    };
    String key = "dGhlIHNhbXBsZSBub25jZQ==";
    Request upgrade = Request.of("GET", "/chat");
    upgrade.headers.set("Host", "127.0.0.1");
    upgrade.headers.set("Upgrade", "websocket");
    upgrade.headers.set("Connection", "Upgrade");
    upgrade.headers.set("Sec-WebSocket-Key", key);
    upgrade.headers.set("Sec-WebSocket-Version", "13");
    WebSocket server = WebSocket.accept(serverEnd, upgrade)?;
    Url url = match (Url.parse("http://127.0.0.1:${listener.port()}/chat")) {
        Ok(parsed) => parsed,
        Err(error) => Url()
    };
    WebSocket client = WebSocket.clientHandshake(clientEnd, url, key)?;
    // The request the server end has answered already: read, so that the frames come next.
    match (readRequest(serverEnd, null)) {
        Ok(request) => {}
        Err(error) => {}
    }
    Bool sent = client.send("hello")?;
    Message heard = server.receive()?;
    sent = server.send(heard.text().toUpper() + ", frog")?;
    Message answer = client.receive()?;
    sent = client.close(1000, "bye")?;
    Message closing = server.receive()?;
    return Ok(answer.text() + " | closed " + str(closing.code));
}

match (TcpServer.listen("127.0.0.1", 0)) {
    Ok(listener) => print(loopback(listener)),
    Err(error) => print("no loopback")
}
match (chat("ftp://127.0.0.1/chat")) {
    Ok(text) => print(text),
    Err(error) => print(describeError(error))
}
```

```output
Ok(HELLO, frog | closed 1000)
WebSocket handshake: the scheme 'ftp' (ws and wss only)
```

- The rules are checked, not assumed: masking by the client only, reserved bits, opcodes, control frames whole and
  short, UTF-8 text, close codes, a message size limit. A peer that breaks one gets close 1002, 1007 or 1009.
- Subprotocols are negotiated; extensions are not (permessage-deflate is refused).
- `wss://` over TLS (`WebSocket.connect(url, timeoutMs, protocols, rootsPem)`).
