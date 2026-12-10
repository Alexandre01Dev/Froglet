# canon.crypto

Cryptography for Froglet programs, done by [ring](https://github.com/briansmith/ring) inside frogsys: no algorithm is
written in Froglet, and errors are `Result<_, CryptoError>` values (`Invalid`, `Forged`, `NoRandomness`).

- Hashes: `digest(HashAlgorithm.Sha256, bytes)`, `sha1`, `sha256`, `sha384`, `sha512`, `hex`; the `Hash` class
  hashes in parts (`update`, `finish`).
- `hmac`, `hmacVerify` (constant time), `equalConstantTime`.
- Key derivation: `hkdf` (RFC 5869), `pbkdf2` (RFC 8018: for passwords, with many iterations).
- Authenticated encryption: `seal` / `open` with `Cipher.Aes128Gcm`, `Aes256Gcm` or `ChaCha20Poly1305`; a tampered
  message gives `CryptoError.Forged`. `newKey(count)` draws a key from the system's randomness.
- Ed25519: `ed25519PublicKey(seed)`, `signEd25519`, `verifyEd25519`.
- X25519: `KeyExchange.create()`, `publicKey()`, `agree(theirs)` (an ephemeral key, used once).

```froglet
import canon.crypto.{sha256, hex, seal, open, newKey, Cipher, CryptoError};

fun roundTrip(): Result<String, CryptoError> {
    List<UInt8> key = newKey(32)?;
    List<UInt8> nonce = newKey(12)?;
    List<UInt8> boxed = seal(Cipher.ChaCha20Poly1305, key, nonce, toUtf8("ribbit"), toUtf8(""))?;
    List<UInt8> plain = open(Cipher.ChaCha20Poly1305, key, nonce, boxed, toUtf8(""))?;
    return Ok(hex(sha256(plain)));
}
```

SHA-1 is broken for collisions: it is here for the protocols that require it (the WebSocket handshake), never to sign
or to store passwords. A nonce must never be used twice with the same key.
