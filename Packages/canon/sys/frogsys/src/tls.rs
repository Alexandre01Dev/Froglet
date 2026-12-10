// TLS 1.2 and 1.3 over a connected TCP handle (rustls with ring). fsys_tls_client or fsys_tls_server starts a
// session, fsys_tls_handshake drives the handshake (at once, or step by step for one thread holding both ends), then the handle's
// reads and writes go through the session: canon.net's TcpStream stays the same object, so canon.http and canon.ws
// speak https and wss without a second stream type.
//
// A client checks the server's certificate against the Mozilla roots (webpki-roots), or against the PEM roots it is
// given (a private CA, a test); a server presents a PEM chain and its key.

use crate::{guard, io_error, owned_string, set_error, text_arg, bytes_arg, TcpHandle, FSYS_E_INVALID_INPUT, FSYS_E_PANIC, FSYS_OK};
use rustls::pki_types::pem::PemObject;
use rustls::pki_types::{CertificateDer, PrivateKeyDer, ServerName};
use std::ffi::c_char;
use std::sync::Arc;

#[allow(deprecated)] // rustls 0.23.48 points to its post-quantum provider, which needs aws-lc-rs
fn provider() -> Arc<rustls::crypto::CryptoProvider> {
    Arc::new(rustls::crypto::ring::default_provider())
}

fn handle_of<'a>(handle: *mut TcpHandle) -> &'a mut TcpHandle {
    // SAFETY: a TcpHandle this library returned and fsys_tcp_free has not taken back.
    unsafe { &mut *handle }
}

fn invalid(message: impl Into<String>) -> i32 {
    set_error(FSYS_E_INVALID_INPUT, message);
    FSYS_E_INVALID_INPUT
}

fn alpn_list(protocols: &[u8]) -> Vec<Vec<u8>> {
    protocols.split(|byte| *byte == 0).filter(|part| !part.is_empty()).map(|part| part.to_vec()).collect()
}

/// Keeps the session on the handle; [`fsys_tls_handshake`] runs the handshake.
fn install(connection: &mut TcpHandle, session: rustls::Connection) -> i32 {
    connection.tls = Some(session);
    FSYS_OK
}

/// Drives the handshake: 1 when it is done, 0 when `wait` is false and the other side has not answered yet (call
/// again later), a negative FSYS_E_* code when it failed (a certificate refused, an alert, the connection gone).
/// With `wait`, it blocks until the end (the socket's read timeout applies). Pending records are flushed either way.
#[no_mangle]
pub extern "C" fn fsys_tls_handshake(handle: *mut TcpHandle, wait: bool) -> i32 {
    guard(-FSYS_E_PANIC, || {
        let connection = handle_of(handle);
        let Some(session) = connection.tls.as_mut() else {
            return -invalid("TLS is not started on this connection");
        };
        if !wait {
            if let Err(error) = connection.stream.set_nonblocking(true) {
                return -io_error(error);
            }
        }
        let mut outcome = 1;
        while session.is_handshaking() || session.wants_write() {
            match session.complete_io(&mut connection.stream) {
                Ok(_) => {
                    if !session.is_handshaking() && !session.wants_write() {
                        break;
                    }
                }
                Err(error) if error.kind() == std::io::ErrorKind::WouldBlock => {
                    outcome = 0;
                    break;
                }
                Err(error) => {
                    outcome = -io_error(error);
                    break;
                }
            }
        }
        if !wait {
            if let Err(error) = connection.stream.set_nonblocking(false) {
                return -io_error(error);
            }
        }
        if outcome == 0 && !session.is_handshaking() {
            outcome = 1;
        }
        outcome
    })
}

/// Starts TLS as a client of `server_name` (checked against the certificate). `roots` are PEM certificates to trust
/// instead of the Mozilla roots, empty for those; `alpn` the protocols to offer, NUL-separated, empty for none.
#[no_mangle]
pub extern "C" fn fsys_tls_client(handle: *mut TcpHandle, server_name: *const c_char, roots: *const u8, roots_length: usize, alpn: *const u8, alpn_length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        let connection = handle_of(handle);
        if connection.tls.is_some() {
            return invalid("TLS is already running on this connection");
        }
        let Ok(name) = ServerName::try_from(text_arg(server_name).to_string()) else {
            return invalid(format!("'{}' is not a server name", text_arg(server_name)));
        };
        let mut store = rustls::RootCertStore::empty();
        let pem = bytes_arg(roots, roots_length);
        if pem.is_empty() {
            store.extend(webpki_roots::TLS_SERVER_ROOTS.iter().cloned());
        } else {
            for certificate in CertificateDer::pem_slice_iter(pem) {
                match certificate {
                    Ok(der) => {
                        if let Err(error) = store.add(der) {
                            return invalid(format!("a root certificate is not valid: {error}"));
                        }
                    }
                    Err(error) => return invalid(format!("the roots are not PEM certificates: {error}")),
                }
            }
            if store.is_empty() {
                return invalid("no certificate in the roots given");
            }
        }
        let builder = match rustls::ClientConfig::builder_with_provider(provider()).with_safe_default_protocol_versions() {
            Ok(builder) => builder,
            Err(error) => return invalid(error.to_string()),
        };
        let mut config = builder.with_root_certificates(store).with_no_client_auth();
        config.alpn_protocols = alpn_list(bytes_arg(alpn, alpn_length));
        match rustls::ClientConnection::new(Arc::new(config), name) {
            Ok(session) => install(connection, session.into()),
            Err(error) => invalid(error.to_string()),
        }
    })
}

/// Starts TLS as a server presenting `chain` (PEM certificates, the server's first) and `key` (a PEM private key:
/// PKCS #8, PKCS #1 or SEC1). `alpn` the protocols it accepts, NUL-separated, in its order of preference.
#[no_mangle]
pub extern "C" fn fsys_tls_server(handle: *mut TcpHandle, chain: *const u8, chain_length: usize, key: *const u8, key_length: usize, alpn: *const u8, alpn_length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        let connection = handle_of(handle);
        if connection.tls.is_some() {
            return invalid("TLS is already running on this connection");
        }
        let certificates: Result<Vec<CertificateDer<'static>>, _> =
            CertificateDer::pem_slice_iter(bytes_arg(chain, chain_length)).collect();
        let certificates = match certificates {
            Ok(found) if !found.is_empty() => found,
            Ok(_) => return invalid("no certificate in the chain"),
            Err(error) => return invalid(format!("the chain is not PEM certificates: {error}")),
        };
        let private = match PrivateKeyDer::from_pem_slice(bytes_arg(key, key_length)) {
            Ok(found) => found,
            Err(error) => return invalid(format!("the key is not a PEM private key: {error}")),
        };
        let builder = match rustls::ServerConfig::builder_with_provider(provider()).with_safe_default_protocol_versions() {
            Ok(builder) => builder,
            Err(error) => return invalid(error.to_string()),
        };
        let mut config = match builder.with_no_client_auth().with_single_cert(certificates, private) {
            Ok(config) => config,
            Err(error) => return invalid(format!("the certificate and the key do not go together: {error}")),
        };
        config.alpn_protocols = alpn_list(bytes_arg(alpn, alpn_length));
        match rustls::ServerConnection::new(Arc::new(config)) {
            Ok(session) => install(connection, session.into()),
            Err(error) => invalid(error.to_string()),
        }
    })
}

/// What the handshake agreed, as "TLSv1_3 h2" (the version, then the ALPN protocol if any); "" without TLS.
#[no_mangle]
pub extern "C" fn fsys_tls_session(handle: *mut TcpHandle) -> *mut c_char {
    guard(std::ptr::null_mut(), || match handle_of(handle).tls.as_ref() {
        Some(session) => {
            let version = session.protocol_version().map(|v| format!("{v:?}")).unwrap_or_default();
            let alpn = session.alpn_protocol().map(|p| String::from_utf8_lossy(p).into_owned()).unwrap_or_default();
            owned_string(if alpn.is_empty() { version } else { format!("{version} {alpn}") }.trim())
        }
        None => owned_string(""),
    })
}

/// Reads through the session: rustls's Stream takes a ClientConnection or a ServerConnection, not their enum.
pub(crate) fn tls_read(session: &mut rustls::Connection, socket: &mut std::net::TcpStream, target: &mut [u8]) -> std::io::Result<usize> {
    use std::io::Read;
    match session {
        rustls::Connection::Client(client) => rustls::Stream::new(client, socket).read(target),
        rustls::Connection::Server(server) => rustls::Stream::new(server, socket).read(target),
    }
}

/// Writes every byte through the session and flushes it to the socket.
pub(crate) fn tls_write(session: &mut rustls::Connection, socket: &mut std::net::TcpStream, data: &[u8]) -> std::io::Result<()> {
    use std::io::Write;
    match session {
        rustls::Connection::Client(client) => {
            let mut stream = rustls::Stream::new(client, socket);
            stream.write_all(data).and_then(|_| stream.flush())
        }
        rustls::Connection::Server(server) => {
            let mut stream = rustls::Stream::new(server, socket);
            stream.write_all(data).and_then(|_| stream.flush())
        }
    }
}
