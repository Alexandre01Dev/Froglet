# canon.net

Networking in Froglet over frogsys (Rust's `std::net` behind a C ABI): addresses, name resolution, TCP and UDP. Every
failure is a `NetError` value: `Unreachable`, `TimedOut`, `Closed`, `Invalid`, `Denied`, `Io`.

```froglet
import canon.net.{TcpServer, TcpStream, UdpEndpoint, Datagram, SocketAddress, IpAddress, NetError, describeError};

// A TCP server and its client in one program, on loopback: port 0 lets the system choose a free port.
fun echo(): Result<String, NetError> {
    using var server = TcpServer.listen("127.0.0.1", 0)? {
        using var client = TcpStream.connect("127.0.0.1", server.port(), 5000)? {
            using var peer = server.accept(5000)? {
                client.writeText("ribbit\n")?;
                String heard = peer.readLine()? ?? "";
                peer.writeText(heard.toUpper() + "!\n")?;
            }
            return Ok(client.readLine()? ?? "");
        }
    }
}

// UDP: one datagram from one endpoint to another.
fun datagram(): Result<String, NetError> {
    using var receiver = UdpEndpoint.bind("127.0.0.1", 0)? {
        using var sender = UdpEndpoint.bind("127.0.0.1", 0)? {
            SocketAddress to = receiver.address()?;
            sender.sendTo(toUtf8("croak"), to.host, to.port)?;
            receiver.setTimeout(5000)?;
            Datagram received = receiver.receive()?;
            return Ok(fromUtf8(received.data));
        }
    }
}

print(echo(), datagram());
for (text in ["192.168.0.1", "::ffff:127.0.0.1", "2001:db8:0:0:0:0:0:1", "300.1.1.1"]) {
    match (IpAddress.parse(text)) {
        Ok(address) => print(address.toString(), address.version(), address.isPrivate(), address.isLoopback()),
        Err(error) => print(describeError(error))
    }
}
```

```output
Ok(RIBBIT!) Ok(croak)
192.168.0.1 4 true false
::ffff:127.0.0.1 6 false false
2001:db8::1 6 false false
the address '300.1.1.1': not valid
```

- `IpAddress.parse` reads IPv4 (no leading zeros) and IPv6 (`::`, a dotted IPv4 tail, a `%zone`); `toString` writes
  RFC 5952's form. `isLoopback`, `isPrivate`, `isLinkLocal`, `isUnspecified`.
- `parseSocketAddress` / `formatSocketAddress` (`[::1]:443`), `resolve(host)`.
- `TcpStream`: `connect` with a timeout, `read`, `readExact`, `readLine`, `readUntil`, `readAll`, `write`,
  `setTimeouts`, `setNoDelay`, `shutdownWrite`; buffered, so line and exact reads cost no extra system calls.
- `TcpServer.listen` and `accept(timeoutMs)`; `UdpEndpoint.bind`, `sendTo`, `receive`, `setBroadcast`.
- TLS 1.2 and 1.3 (rustls): `stream.startTls(serverName, rootsPem, alpn)` as a client, `stream.acceptTls(chainPem,
  keyPem, alpn)` as a server, `handshake(false)` to drive it step by step; failures are `NetError.Tls`.
