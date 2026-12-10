# canon.crypto

Hash functions written in Froglet. For now SHA-1, which the WebSocket handshake needs: `sha1(bytes)` gives 20 bytes,
`sha1Hex` their hexadecimal. SHA-1 is broken for collisions: use it where a protocol requires it, never to sign or to
store passwords. SHA-2, HMAC and the rest come with lot 4.

```froglet
import canon.crypto.{sha1Hex};

print(sha1Hex(toUtf8("abc")));   // a9993e364706816aba3e25717850c26c9cd0d89d
```
