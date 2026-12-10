# canon.net

Networking in Froglet over frogsys (Rust's `std::net` behind a C ABI): addresses, name resolution, TCP and UDP. Every
failure is a `NetError` value: `Unreachable`, `TimedOut`, `Closed`, `Invalid`, `Denied`, `Io`.

```froglet
import canon.net.{TcpStream, NetError, describeError};

fun hello(): Result<String, NetError> {
    using var stream = TcpStream.connect("example.org", 80, 5000)? {
        stream.writeText("HEAD / HTTP/1.0\r\nHost: example.org\r\n\r\n")?;
        return Ok(stream.readLine()? ?? "");
    }
}
```

- `IpAddress.parse` reads IPv4 (no leading zeros) and IPv6 (`::`, a dotted IPv4 tail, a `%zone`); `toString` writes
  RFC 5952's form. `isLoopback`, `isPrivate`, `isLinkLocal`, `isUnspecified`.
- `parseSocketAddress` / `formatSocketAddress` (`[::1]:443`), `resolve(host)`.
- `TcpStream`: `connect` with a timeout, `read`, `readExact`, `readLine`, `readUntil`, `readAll`, `write`,
  `setTimeouts`, `setNoDelay`, `shutdownWrite`; buffered, so line and exact reads cost no extra system calls.
- `TcpServer.listen` and `accept(timeoutMs)`; `UdpEndpoint.bind`, `sendTo`, `receive`, `setBroadcast`.
- TLS 1.2 and 1.3 (rustls): `stream.startTls(serverName, rootsPem, alpn)` as a client, `stream.acceptTls(chainPem,
  keyPem, alpn)` as a server, `handshake(false)` to drive it step by step; failures are `NetError.Tls`.
