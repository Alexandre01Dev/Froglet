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
import canon.crypto.{sha256, hex, hmac, hmacVerify, pbkdf2, seal, open, newKey, HashAlgorithm, Cipher, CryptoError, describeError};

fun roundTrip(): Result<String, CryptoError> {
    List<UInt8> key = newKey(32)?;
    List<UInt8> nonce = newKey(12)?;
    List<UInt8> boxed = seal(Cipher.ChaCha20Poly1305, key, nonce, toUtf8("ribbit"), toUtf8(""))?;
    List<UInt8> plain = open(Cipher.ChaCha20Poly1305, key, nonce, boxed, toUtf8(""))?;
    // One byte changed in transit: open refuses it.
    List<UInt8> tampered = boxed[0:boxed.length];
    UInt8 changed = if (tampered[0] == 0) 1 else 0;
    tampered[0] = changed;
    match (open(Cipher.ChaCha20Poly1305, key, nonce, tampered, toUtf8(""))) {
        Ok(_) => print("accepted?"),
        Err(error) => print(describeError(error))
    }
    return Ok(hex(sha256(plain)));
}

print(roundTrip());
List<UInt8> tag = hmac(HashAlgorithm.Sha256, toUtf8("key"), toUtf8("The quick brown fox jumps over the lazy dog"));
print(hex(tag));
print(hmacVerify(HashAlgorithm.Sha256, toUtf8("key"), toUtf8("The quick brown fox"), tag));
match (pbkdf2(HashAlgorithm.Sha256, toUtf8("password"), toUtf8("salt"), 1000, 16)) {
    Ok(key) => print(hex(key)),
    Err(error) => print(describeError(error))
}
```

```output
does not authenticate: the message does not authenticate
Ok(c2fde7373fefbb1d9a8415c89aeca1fc6c01c9aa83904ae5a3336448a8bc3157)
f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8
false
632c2812e46d4604102ba7618e9d6d7d
```

SHA-1 is broken for collisions: it is here for the protocols that require it (the WebSocket handshake), never to sign
or to store passwords. A nonce must never be used twice with the same key.
