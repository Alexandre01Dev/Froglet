# canon.ws

WebSockets in Froglet: `WebSocket.connect("ws://…")` on a client, `WebSocket.accept(stream, request)` on a server, then
`send`, `sendBinary`, `receive`, `ping` and `close`. Fragments are put together and pings answered inside `receive`.

```froglet
import canon.ws.{WebSocket, Message, WsError};

fun chat(): Result<String, WsError> {
    using var socket = WebSocket.connect("ws://127.0.0.1:9000/chat", 5000)? {
        socket.send("hello")?;
        Message answer = socket.receive()?;
        socket.close(1000, "bye")?;
        return Ok(answer.text());
    }
}
```

- The rules are checked, not assumed: masking by the client only, reserved bits, opcodes, control frames whole and
  short, UTF-8 text, close codes, a message size limit. A peer that breaks one gets close 1002, 1007 or 1009.
- Subprotocols are negotiated; extensions are not (permessage-deflate is refused).
- `wss://` over TLS (`WebSocket.connect(url, timeoutMs, protocols, rootsPem)`).
