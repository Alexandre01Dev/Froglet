// Cryptography over ring: digests (whole or in steps), HMAC, HKDF, PBKDF2, AEAD, Ed25519 and X25519.
//
// Algorithms cross the ABI as small integers (FSYS_HASH_*, FSYS_AEAD_*); keys, nonces and data as byte lists. A
// failure is recorded as FSYS_E_INVALID_INPUT (a wrong key or nonce length, an unknown algorithm) or
// FSYS_E_INVALID_DATA (a message that does not authenticate), with a null or -1 answer.

use crate::{buffer, bytes_arg, guard, set_error, Buffer, FSYS_E_INVALID_DATA, FSYS_E_INVALID_INPUT, FSYS_OK};
use ring::{aead, agreement, digest, hkdf, hmac, pbkdf2, rand, signature};
use ring::signature::KeyPair;
use std::num::NonZeroU32;

pub const FSYS_HASH_SHA1: i32 = 1;
pub const FSYS_HASH_SHA256: i32 = 2;
pub const FSYS_HASH_SHA384: i32 = 3;
pub const FSYS_HASH_SHA512: i32 = 4;

pub const FSYS_AEAD_AES128_GCM: i32 = 1;
pub const FSYS_AEAD_AES256_GCM: i32 = 2;
pub const FSYS_AEAD_CHACHA20_POLY1305: i32 = 3;

fn invalid<T>(message: &str, answer: T) -> T {
    set_error(FSYS_E_INVALID_INPUT, message);
    answer
}

fn digest_algorithm(algorithm: i32) -> Option<&'static digest::Algorithm> {
    match algorithm {
        FSYS_HASH_SHA1 => Some(&digest::SHA1_FOR_LEGACY_USE_ONLY),
        FSYS_HASH_SHA256 => Some(&digest::SHA256),
        FSYS_HASH_SHA384 => Some(&digest::SHA384),
        FSYS_HASH_SHA512 => Some(&digest::SHA512),
        _ => None,
    }
}

fn hmac_algorithm(algorithm: i32) -> Option<hmac::Algorithm> {
    match algorithm {
        FSYS_HASH_SHA1 => Some(hmac::HMAC_SHA1_FOR_LEGACY_USE_ONLY),
        FSYS_HASH_SHA256 => Some(hmac::HMAC_SHA256),
        FSYS_HASH_SHA384 => Some(hmac::HMAC_SHA384),
        FSYS_HASH_SHA512 => Some(hmac::HMAC_SHA512),
        _ => None,
    }
}

/// The digest of `data`.
#[no_mangle]
pub extern "C" fn fsys_digest(algorithm: i32, data: *const u8, length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match digest_algorithm(algorithm) {
        Some(found) => buffer(digest::digest(found, bytes_arg(data, length)).as_ref().to_vec()),
        None => invalid("an unknown hash algorithm", std::ptr::null_mut()),
    })
}

/// A digest computed in steps.
pub struct HasherHandle {
    context: Option<digest::Context>,
}

#[no_mangle]
pub extern "C" fn fsys_hasher_new(algorithm: i32) -> *mut HasherHandle {
    guard(std::ptr::null_mut(), || match digest_algorithm(algorithm) {
        Some(found) => Box::into_raw(Box::new(HasherHandle { context: Some(digest::Context::new(found)) })),
        None => invalid("an unknown hash algorithm", std::ptr::null_mut()),
    })
}

fn hasher<'a>(handle: *mut HasherHandle) -> &'a mut HasherHandle {
    // SAFETY: a HasherHandle fsys_hasher_new returned and fsys_hasher_free has not taken back.
    unsafe { &mut *handle }
}

/// Adds bytes; refused (FSYS_E_INVALID_INPUT) once the digest was taken.
#[no_mangle]
pub extern "C" fn fsys_hasher_update(handle: *mut HasherHandle, data: *const u8, length: usize) -> i32 {
    guard(crate::FSYS_E_PANIC, || match hasher(handle).context.as_mut() {
        Some(context) => {
            context.update(bytes_arg(data, length));
            FSYS_OK
        }
        None => invalid("the digest was already taken", FSYS_E_INVALID_INPUT),
    })
}

/// The digest of everything added; the hasher is spent after it.
#[no_mangle]
pub extern "C" fn fsys_hasher_finish(handle: *mut HasherHandle) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match hasher(handle).context.take() {
        Some(context) => buffer(context.finish().as_ref().to_vec()),
        None => invalid("the digest was already taken", std::ptr::null_mut()),
    })
}

#[no_mangle]
pub extern "C" fn fsys_hasher_free(handle: *mut HasherHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_hasher_new returned, each freed once.
        drop(unsafe { Box::from_raw(handle) });
    }
}

/// The HMAC of `data` under `key`.
#[no_mangle]
pub extern "C" fn fsys_hmac(algorithm: i32, key: *const u8, key_length: usize, data: *const u8, length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match hmac_algorithm(algorithm) {
        Some(found) => {
            let key = hmac::Key::new(found, bytes_arg(key, key_length));
            buffer(hmac::sign(&key, bytes_arg(data, length)).as_ref().to_vec())
        }
        None => invalid("an unknown hash algorithm", std::ptr::null_mut()),
    })
}

/// Whether `tag` is the HMAC of `data` under `key`, compared in constant time.
#[no_mangle]
pub extern "C" fn fsys_hmac_verify(algorithm: i32, key: *const u8, key_length: usize, data: *const u8, length: usize, tag: *const u8, tag_length: usize) -> bool {
    guard(false, || match hmac_algorithm(algorithm) {
        Some(found) => {
            let key = hmac::Key::new(found, bytes_arg(key, key_length));
            hmac::verify(&key, bytes_arg(data, length), bytes_arg(tag, tag_length)).is_ok()
        }
        None => invalid("an unknown hash algorithm", false),
    })
}

/// Whether two byte strings are equal, in a time that depends on their length only.
#[no_mangle]
pub extern "C" fn fsys_equal_constant_time(a: *const u8, a_length: usize, b: *const u8, b_length: usize) -> bool {
    guard(false, || {
        let (left, right) = (bytes_arg(a, a_length), bytes_arg(b, b_length));
        if left.len() != right.len() {
            return false;
        }
        let mut difference = 0u8;
        for (x, y) in left.iter().zip(right) {
            difference |= x ^ y;
        }
        std::hint::black_box(difference) == 0
    })
}

struct Length(usize);

impl hkdf::KeyType for Length {
    fn len(&self) -> usize {
        self.0
    }
}

/// HKDF (RFC 5869): `length` bytes from `secret`, `salt` and `info`.
#[no_mangle]
pub extern "C" fn fsys_hkdf(algorithm: i32, secret: *const u8, secret_length: usize, salt: *const u8, salt_length: usize, info: *const u8, info_length: usize, length: i64) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let found = match algorithm {
            FSYS_HASH_SHA256 => hkdf::HKDF_SHA256,
            FSYS_HASH_SHA384 => hkdf::HKDF_SHA384,
            FSYS_HASH_SHA512 => hkdf::HKDF_SHA512,
            _ => return invalid("HKDF takes SHA-256, SHA-384 or SHA-512", std::ptr::null_mut()),
        };
        if length <= 0 || length as usize > 255 * found.hmac_algorithm().digest_algorithm().output_len() {
            return invalid("an HKDF output of 1 to 255 hash lengths", std::ptr::null_mut());
        }
        let prk = hkdf::Salt::new(found, bytes_arg(salt, salt_length)).extract(bytes_arg(secret, secret_length));
        let info = [bytes_arg(info, info_length)];
        let mut out = vec![0u8; length as usize];
        match prk.expand(&info, Length(length as usize)).and_then(|okm| okm.fill(&mut out)) {
            Ok(()) => buffer(out),
            Err(_) => invalid("HKDF refused the lengths", std::ptr::null_mut()),
        }
    })
}

fn pbkdf2_algorithm(algorithm: i32) -> Option<pbkdf2::Algorithm> {
    match algorithm {
        FSYS_HASH_SHA1 => Some(pbkdf2::PBKDF2_HMAC_SHA1),
        FSYS_HASH_SHA256 => Some(pbkdf2::PBKDF2_HMAC_SHA256),
        FSYS_HASH_SHA384 => Some(pbkdf2::PBKDF2_HMAC_SHA384),
        FSYS_HASH_SHA512 => Some(pbkdf2::PBKDF2_HMAC_SHA512),
        _ => None,
    }
}

/// PBKDF2 (RFC 8018): `length` bytes from `password` and `salt` after `iterations` rounds.
#[no_mangle]
pub extern "C" fn fsys_pbkdf2(algorithm: i32, iterations: i64, salt: *const u8, salt_length: usize, password: *const u8, password_length: usize, length: i64) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let Some(found) = pbkdf2_algorithm(algorithm) else {
            return invalid("an unknown hash algorithm", std::ptr::null_mut());
        };
        let Some(rounds) = u32::try_from(iterations).ok().and_then(NonZeroU32::new) else {
            return invalid("PBKDF2 takes 1 to 2^32 - 1 iterations", std::ptr::null_mut());
        };
        if length <= 0 || length > 1 << 20 {
            return invalid("a PBKDF2 output of 1 byte to 1 MiB", std::ptr::null_mut());
        }
        let mut out = vec![0u8; length as usize];
        pbkdf2::derive(found, rounds, bytes_arg(salt, salt_length), bytes_arg(password, password_length), &mut out);
        buffer(out)
    })
}

fn aead_algorithm(algorithm: i32) -> Option<&'static aead::Algorithm> {
    match algorithm {
        FSYS_AEAD_AES128_GCM => Some(&aead::AES_128_GCM),
        FSYS_AEAD_AES256_GCM => Some(&aead::AES_256_GCM),
        FSYS_AEAD_CHACHA20_POLY1305 => Some(&aead::CHACHA20_POLY1305),
        _ => None,
    }
}

fn aead_key(algorithm: i32, key: &[u8], nonce: &[u8]) -> Result<(aead::LessSafeKey, aead::Nonce), &'static str> {
    let found = aead_algorithm(algorithm).ok_or("an unknown AEAD algorithm")?;
    let unbound = aead::UnboundKey::new(found, key).map_err(|_| "a key of the wrong length for the algorithm")?;
    let nonce = aead::Nonce::try_assume_unique_for_key(nonce).map_err(|_| "a nonce of 12 bytes")?;
    Ok((aead::LessSafeKey::new(unbound), nonce))
}

/// Encrypts and authenticates `plaintext` (and authenticates `aad`): the ciphertext followed by the 16-byte tag.
#[no_mangle]
pub extern "C" fn fsys_aead_seal(algorithm: i32, key: *const u8, key_length: usize, nonce: *const u8, nonce_length: usize, aad: *const u8, aad_length: usize, plaintext: *const u8, length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        match aead_key(algorithm, bytes_arg(key, key_length), bytes_arg(nonce, nonce_length)) {
            Ok((sealing, nonce)) => {
                let mut data = bytes_arg(plaintext, length).to_vec();
                match sealing.seal_in_place_append_tag(nonce, aead::Aad::from(bytes_arg(aad, aad_length)), &mut data) {
                    Ok(()) => buffer(data),
                    Err(_) => invalid("the message is too long", std::ptr::null_mut()),
                }
            }
            Err(message) => invalid(message, std::ptr::null_mut()),
        }
    })
}

/// The plaintext of a sealed message; FSYS_E_INVALID_DATA when it does not authenticate (wrong key, nonce, aad,
/// or altered bytes).
#[no_mangle]
pub extern "C" fn fsys_aead_open(algorithm: i32, key: *const u8, key_length: usize, nonce: *const u8, nonce_length: usize, aad: *const u8, aad_length: usize, sealed: *const u8, length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        match aead_key(algorithm, bytes_arg(key, key_length), bytes_arg(nonce, nonce_length)) {
            Ok((opening, nonce)) => {
                let mut data = bytes_arg(sealed, length).to_vec();
                match opening.open_in_place(nonce, aead::Aad::from(bytes_arg(aad, aad_length)), &mut data) {
                    Ok(plain) => {
                        let count = plain.len();
                        data.truncate(count);
                        buffer(data)
                    }
                    Err(_) => {
                        set_error(FSYS_E_INVALID_DATA, "the message does not authenticate");
                        std::ptr::null_mut()
                    }
                }
            }
            Err(message) => invalid(message, std::ptr::null_mut()),
        }
    })
}

/// The Ed25519 public key (32 bytes) of a 32-byte seed.
#[no_mangle]
pub extern "C" fn fsys_ed25519_public(seed: *const u8, seed_length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match signature::Ed25519KeyPair::from_seed_unchecked(bytes_arg(seed, seed_length)) {
        Ok(pair) => buffer(pair.public_key().as_ref().to_vec()),
        Err(_) => invalid("an Ed25519 seed is 32 bytes", std::ptr::null_mut()),
    })
}

/// The Ed25519 signature (64 bytes) of `message` by the key of `seed`.
#[no_mangle]
pub extern "C" fn fsys_ed25519_sign(seed: *const u8, seed_length: usize, message: *const u8, length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match signature::Ed25519KeyPair::from_seed_unchecked(bytes_arg(seed, seed_length)) {
        Ok(pair) => buffer(pair.sign(bytes_arg(message, length)).as_ref().to_vec()),
        Err(_) => invalid("an Ed25519 seed is 32 bytes", std::ptr::null_mut()),
    })
}

/// Whether `sig` is a valid Ed25519 signature of `message` by `public`.
#[no_mangle]
pub extern "C" fn fsys_ed25519_verify(public: *const u8, public_length: usize, message: *const u8, length: usize, sig: *const u8, sig_length: usize) -> bool {
    guard(false, || {
        let key = signature::UnparsedPublicKey::new(&signature::ED25519, bytes_arg(public, public_length));
        key.verify(bytes_arg(message, length), bytes_arg(sig, sig_length)).is_ok()
    })
}

/// An X25519 key for one agreement: ring never lets its private half out.
pub struct AgreementHandle {
    private: Option<agreement::EphemeralPrivateKey>,
    public: Vec<u8>,
}

#[no_mangle]
pub extern "C" fn fsys_x25519_new() -> *mut AgreementHandle {
    guard(std::ptr::null_mut(), || {
        let random = rand::SystemRandom::new();
        match agreement::EphemeralPrivateKey::generate(&agreement::X25519, &random) {
            Ok(private) => match private.compute_public_key() {
                Ok(public) => {
                    let public = public.as_ref().to_vec();
                    Box::into_raw(Box::new(AgreementHandle { private: Some(private), public }))
                }
                Err(_) => invalid("no public key", std::ptr::null_mut()),
            },
            Err(_) => invalid("the system gave no randomness", std::ptr::null_mut()),
        }
    })
}

fn agreement_of<'a>(handle: *mut AgreementHandle) -> &'a mut AgreementHandle {
    // SAFETY: an AgreementHandle fsys_x25519_new returned and fsys_x25519_free has not taken back.
    unsafe { &mut *handle }
}

/// This key's public half (32 bytes).
#[no_mangle]
pub extern "C" fn fsys_x25519_public(handle: *mut AgreementHandle) -> *mut Buffer {
    guard(std::ptr::null_mut(), || buffer(agreement_of(handle).public.clone()))
}

/// The shared secret (32 bytes) with the peer's public key; the key is spent after it.
#[no_mangle]
pub extern "C" fn fsys_x25519_agree(handle: *mut AgreementHandle, peer: *const u8, peer_length: usize) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let Some(private) = agreement_of(handle).private.take() else {
            return invalid("this key was already used for an agreement", std::ptr::null_mut());
        };
        let public = agreement::UnparsedPublicKey::new(&agreement::X25519, bytes_arg(peer, peer_length));
        match agreement::agree_ephemeral(private, &public, |secret| secret.to_vec()) {
            Ok(secret) => buffer(secret),
            Err(_) => {
                set_error(FSYS_E_INVALID_DATA, "the peer's public key is not a valid X25519 key");
                std::ptr::null_mut()
            }
        }
    })
}

#[no_mangle]
pub extern "C" fn fsys_x25519_free(handle: *mut AgreementHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_x25519_new returned, each freed once.
        drop(unsafe { Box::from_raw(handle) });
    }
}
