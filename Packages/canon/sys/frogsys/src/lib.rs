//! frogsys — the system layer of Froglet Canon, as a C ABI (`../../sys.flet` binds it with `extern "frogsys"`).
//!
//! Rules every function follows, so the Froglet facade stays small:
//!
//! - **Errors.** A function that can fail returns `0` (or a non-null pointer, or a count `>= 0`) on success. On
//!   failure it returns a non-zero code (or null, or `-1`) and records the error for this thread:
//!   `fsys_error_code()` gives its kind (the `FSYS_E_*` codes below, which `canon.sys` names) and
//!   `fsys_error_message()` the operating system's message. A success does not clear the record.
//! - **Panics never cross.** Every body runs under `catch_unwind`; a panic is the error `FSYS_E_PANIC`.
//! - **Bytes out.** A result of unknown size (a file's bytes, a folder's names, a line of input) is a `Buffer`, an
//!   opaque `Vec<u8>` the caller sizes a `List<UInt8>` from (`fsys_buf_len`), copies (`fsys_buf_copy`) and
//!   releases (`fsys_buf_free`, which a Froglet `handle` calls once). Lists of names are NUL-separated.
//! - **Bytes in.** Froglet passes a `List<UInt8>` as a pointer and a length, valid for the call only.
//! - **Strings in** are NUL-terminated UTF-8, valid for the call only. **Strings out** are `CString`s the caller
//!   releases with `fsys_string_free`.
//! - Nothing here branches on the operating system that Rust's standard library does not already cover.

mod crypto;
mod db;
mod tls;
mod zstd_codec;

use std::cell::RefCell;
use std::ffi::{c_char, CStr, CString};
use std::fs;
use std::io::{self, BufRead, IsTerminal, Read, Seek, SeekFrom, Write};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::{Path, PathBuf};
use std::process::{Child, Command, Stdio};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Instant, SystemTime, UNIX_EPOCH};

// ------------------------------------------------------------------------------------------------- error codes

pub const FSYS_OK: i32 = 0;
pub const FSYS_E_NOT_FOUND: i32 = 1;
pub const FSYS_E_DENIED: i32 = 2;
pub const FSYS_E_EXISTS: i32 = 3;
pub const FSYS_E_NOT_A_DIRECTORY: i32 = 4;
pub const FSYS_E_IS_A_DIRECTORY: i32 = 5;
pub const FSYS_E_NOT_EMPTY: i32 = 6;
pub const FSYS_E_INVALID_INPUT: i32 = 7;
pub const FSYS_E_INVALID_DATA: i32 = 8;
pub const FSYS_E_INTERRUPTED: i32 = 9;
pub const FSYS_E_UNEXPECTED_EOF: i32 = 10;
pub const FSYS_E_BROKEN_PIPE: i32 = 11;
pub const FSYS_E_TIMED_OUT: i32 = 12;
pub const FSYS_E_UNSUPPORTED: i32 = 13;
pub const FSYS_E_OTHER: i32 = 14;
pub const FSYS_E_PANIC: i32 = 15;
pub const FSYS_E_CLOSED: i32 = 16;

/// The version of this ABI. `canon.sys` checks it once, so a stale library is a clear error, not a crash.
pub const FSYS_ABI_VERSION: i64 = 4;

thread_local! {
    static LAST_ERROR: RefCell<(i32, String)> = const { RefCell::new((0, String::new())) };
}

fn set_error(code: i32, message: impl Into<String>) {
    LAST_ERROR.with(|last| *last.borrow_mut() = (code, message.into()));
}

fn code_of(error: &io::Error) -> i32 {
    use io::ErrorKind as K;
    match error.kind() {
        K::NotFound => FSYS_E_NOT_FOUND,
        K::PermissionDenied => FSYS_E_DENIED,
        K::AlreadyExists => FSYS_E_EXISTS,
        K::NotADirectory => FSYS_E_NOT_A_DIRECTORY,
        K::IsADirectory => FSYS_E_IS_A_DIRECTORY,
        K::DirectoryNotEmpty => FSYS_E_NOT_EMPTY,
        K::InvalidInput | K::InvalidFilename => FSYS_E_INVALID_INPUT,
        K::InvalidData => FSYS_E_INVALID_DATA,
        K::Interrupted => FSYS_E_INTERRUPTED,
        K::UnexpectedEof => FSYS_E_UNEXPECTED_EOF,
        K::BrokenPipe => FSYS_E_BROKEN_PIPE,
        K::TimedOut => FSYS_E_TIMED_OUT,
        K::Unsupported => FSYS_E_UNSUPPORTED,
        _ => FSYS_E_OTHER,
    }
}

fn io_error(error: io::Error) -> i32 {
    let code = code_of(&error);
    set_error(code, error.to_string());
    code
}

/// Silences the default panic message once: a caught panic is an error code, not something to print.
fn quiet_panics() {
    static QUIET: std::sync::Once = std::sync::Once::new();
    QUIET.call_once(|| std::panic::set_hook(Box::new(|_| {})));
}

/// Runs `body`, turning a panic into `on_panic` and the error record `FSYS_E_PANIC`.
fn guard<T>(on_panic: T, body: impl FnOnce() -> T) -> T {
    quiet_panics();
    match catch_unwind(AssertUnwindSafe(body)) {
        Ok(value) => value,
        Err(payload) => {
            let message = payload
                .downcast_ref::<&str>()
                .map(|text| text.to_string())
                .or_else(|| payload.downcast_ref::<String>().cloned())
                .unwrap_or_else(|| "a panic inside frogsys".to_string());
            set_error(FSYS_E_PANIC, message);
            on_panic
        }
    }
}

/// A status from an io::Result<()>: 0, or the recorded error's code.
fn status(result: io::Result<()>) -> i32 {
    match result {
        Ok(()) => FSYS_OK,
        Err(error) => io_error(error),
    }
}

/// The error kind of the last failure on this thread (`FSYS_E_*`), 0 when nothing failed yet.
#[no_mangle]
pub extern "C" fn fsys_error_code() -> i32 {
    LAST_ERROR.with(|last| last.borrow().0)
}

/// The message of the last failure on this thread, owned by the caller (`fsys_string_free`).
#[no_mangle]
pub extern "C" fn fsys_error_message() -> *mut c_char {
    LAST_ERROR.with(|last| owned_string(&last.borrow().1))
}

#[no_mangle]
pub extern "C" fn fsys_abi_version() -> i64 {
    FSYS_ABI_VERSION
}

// --------------------------------------------------------------------------------------------- strings, buffers

/// A NUL-terminated string the caller releases with `fsys_string_free`; a NUL inside becomes U+FFFD.
fn owned_string(text: &str) -> *mut c_char {
    let cleaned = if text.contains('\0') { text.replace('\0', "\u{FFFD}") } else { text.to_string() };
    CString::new(cleaned).map(CString::into_raw).unwrap_or(std::ptr::null_mut())
}

fn owned_path(path: &Path) -> *mut c_char {
    owned_string(&path.to_string_lossy())
}

#[no_mangle]
pub extern "C" fn fsys_string_free(text: *mut c_char) {
    if !text.is_null() {
        // SAFETY: only pointers owned_string returned come back here, each once.
        drop(unsafe { CString::from_raw(text) });
    }
}

/// A string argument: Froglet passes valid NUL-terminated UTF-8 (it refuses U+0000 before the call).
fn text_arg<'a>(text: *const c_char) -> &'a str {
    if text.is_null() {
        return "";
    }
    // SAFETY: Froglet keeps the copy alive for the call.
    unsafe { CStr::from_ptr(text) }.to_str().unwrap_or("")
}

fn optional_text_arg<'a>(text: *const c_char) -> Option<&'a str> {
    if text.is_null() {
        None
    } else {
        Some(text_arg(text))
    }
}

fn bytes_arg<'a>(data: *const u8, length: usize) -> &'a [u8] {
    if data.is_null() || length == 0 {
        return &[];
    }
    // SAFETY: a List<UInt8>'s elements and their count, valid for the call.
    unsafe { std::slice::from_raw_parts(data, length) }
}

pub struct Buffer {
    bytes: Vec<u8>,
}

fn buffer(bytes: Vec<u8>) -> *mut Buffer {
    Box::into_raw(Box::new(Buffer { bytes }))
}

/// NUL-separated parts, without a trailing separator; empty when there are none.
fn joined(parts: impl IntoIterator<Item = Vec<u8>>) -> Vec<u8> {
    let mut out = Vec::new();
    for (index, part) in parts.into_iter().enumerate() {
        if index > 0 {
            out.push(0);
        }
        out.extend_from_slice(&part);
    }
    out
}

/// Splits NUL-separated parts given by Froglet; an empty input is no part.
fn split_parts(bytes: &[u8]) -> Vec<String> {
    if bytes.is_empty() {
        return Vec::new();
    }
    bytes.split(|byte| *byte == 0).map(|part| String::from_utf8_lossy(part).into_owned()).collect()
}

#[no_mangle]
pub extern "C" fn fsys_buf_len(buffer: *const Buffer) -> i64 {
    // SAFETY: a Buffer this library returned and fsys_buf_free has not taken back.
    unsafe { (*buffer).bytes.len() as i64 }
}

/// Copies the buffer into `destination`, which holds at least `fsys_buf_len` bytes.
#[no_mangle]
pub extern "C" fn fsys_buf_copy(buffer: *const Buffer, destination: *mut u8) {
    // SAFETY: as for fsys_buf_len; the destination is a List<UInt8> resized to the length.
    unsafe {
        let bytes = &(*buffer).bytes;
        if !bytes.is_empty() {
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), destination, bytes.len());
        }
    }
}

#[no_mangle]
pub extern "C" fn fsys_buf_free(buffer: *mut Buffer) {
    if !buffer.is_null() {
        // SAFETY: only pointers buffer() returned, each freed once.
        drop(unsafe { Box::from_raw(buffer) });
    }
}

// ------------------------------------------------------------------------------------------------- whole files

#[no_mangle]
pub extern "C" fn fsys_file_read(path: *const c_char) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match fs::read(text_arg(path)) {
        Ok(bytes) => buffer(bytes),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

/// Writes `data` to the file, created if needed: replacing it, or after its end when `append`.
#[no_mangle]
pub extern "C" fn fsys_file_write(path: *const c_char, data: *const u8, length: usize, append: bool) -> i32 {
    guard(FSYS_E_PANIC, || {
        let bytes = bytes_arg(data, length);
        let path = text_arg(path);
        status(if append {
            fs::OpenOptions::new().create(true).append(true).open(path).and_then(|mut file| file.write_all(bytes))
        } else {
            fs::write(path, bytes)
        })
    })
}

// ----------------------------------------------------------------------------------------------- open files

pub struct FileHandle {
    file: Option<fs::File>,
}

pub const FSYS_OPEN_READ: i32 = 0;
pub const FSYS_OPEN_WRITE: i32 = 1;
pub const FSYS_OPEN_APPEND: i32 = 2;
pub const FSYS_OPEN_CREATE_NEW: i32 = 3;
pub const FSYS_OPEN_READ_WRITE: i32 = 4;

#[no_mangle]
pub extern "C" fn fsys_file_open(path: *const c_char, mode: i32) -> *mut FileHandle {
    guard(std::ptr::null_mut(), || {
        let mut options = fs::OpenOptions::new();
        match mode {
            FSYS_OPEN_READ => options.read(true),
            FSYS_OPEN_WRITE => options.write(true).create(true).truncate(true),
            FSYS_OPEN_APPEND => options.append(true).create(true),
            FSYS_OPEN_CREATE_NEW => options.write(true).create_new(true),
            FSYS_OPEN_READ_WRITE => options.read(true).write(true).create(true),
            _ => {
                set_error(FSYS_E_INVALID_INPUT, format!("unknown open mode {mode}"));
                return std::ptr::null_mut();
            }
        };
        match options.open(text_arg(path)) {
            Ok(file) => Box::into_raw(Box::new(FileHandle { file: Some(file) })),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

fn with_file<T>(handle: *mut FileHandle, failed: T, body: impl FnOnce(&mut fs::File) -> T) -> T {
    // SAFETY: a FileHandle this library returned and fsys_file_close has not taken back.
    match unsafe { (*handle).file.as_mut() } {
        Some(file) => body(file),
        None => {
            set_error(FSYS_E_CLOSED, "the file is closed");
            failed
        }
    }
}

/// Reads at most `capacity` bytes into `destination`: how many were read, 0 at the end, -1 on failure.
#[no_mangle]
pub extern "C" fn fsys_file_read_some(handle: *mut FileHandle, destination: *mut u8, capacity: i64) -> i64 {
    guard(-1, || {
        with_file(handle, -1, |file| {
            if capacity <= 0 {
                return 0;
            }
            // SAFETY: the destination is a List<UInt8> at least `capacity` long, valid for the call.
            let target = unsafe { std::slice::from_raw_parts_mut(destination, capacity as usize) };
            loop {
                match file.read(target) {
                    Ok(count) => return count as i64,
                    Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                    Err(error) => {
                        io_error(error);
                        return -1;
                    }
                }
            }
        })
    })
}

#[no_mangle]
pub extern "C" fn fsys_file_write_all(handle: *mut FileHandle, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || with_file(handle, FSYS_E_CLOSED, |file| status(file.write_all(bytes_arg(data, length)))))
}

#[no_mangle]
pub extern "C" fn fsys_file_flush(handle: *mut FileHandle) -> i32 {
    guard(FSYS_E_PANIC, || with_file(handle, FSYS_E_CLOSED, |file| status(file.flush().and_then(|_| file.sync_data()))))
}

/// Moves the position: from the start (`whence` 0), the current position (1) or the end (2). The new position, or -1.
#[no_mangle]
pub extern "C" fn fsys_file_seek(handle: *mut FileHandle, offset: i64, whence: i32) -> i64 {
    guard(-1, || {
        with_file(handle, -1, |file| {
            let target = match whence {
                0 if offset >= 0 => SeekFrom::Start(offset as u64),
                1 => SeekFrom::Current(offset),
                2 => SeekFrom::End(offset),
                _ => {
                    set_error(FSYS_E_INVALID_INPUT, format!("cannot seek to {offset} from {whence}"));
                    return -1;
                }
            };
            match file.seek(target) {
                Ok(position) => position as i64,
                Err(error) => {
                    io_error(error);
                    -1
                }
            }
        })
    })
}

#[no_mangle]
pub extern "C" fn fsys_file_close(handle: *mut FileHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_file_open returned, each closed once (the Froglet handle sees to it).
        drop(unsafe { Box::from_raw(handle) });
    }
}

// ----------------------------------------------------------------------------------------- paths and folders

pub const FSYS_KIND_FILE: i32 = 1;
pub const FSYS_KIND_DIRECTORY: i32 = 2;
pub const FSYS_KIND_SYMLINK: i32 = 3;
pub const FSYS_KIND_OTHER: i32 = 4;

/// What is at `path`: its kind (`FSYS_KIND_*`), size in bytes, last modification in milliseconds since the Unix
/// epoch and whether it is read-only. `follow` reads through a symbolic link, else describes the link itself.
#[no_mangle]
pub extern "C" fn fsys_stat(
    path: *const c_char,
    follow: bool,
    kind: *mut i32,
    size: *mut i64,
    modified_ms: *mut i64,
    read_only: *mut bool,
) -> i32 {
    guard(FSYS_E_PANIC, || {
        let path = text_arg(path);
        let metadata = if follow { fs::metadata(path) } else { fs::symlink_metadata(path) };
        match metadata {
            Ok(metadata) => {
                let file_type = metadata.file_type();
                let found = if file_type.is_symlink() {
                    FSYS_KIND_SYMLINK
                } else if file_type.is_dir() {
                    FSYS_KIND_DIRECTORY
                } else if file_type.is_file() {
                    FSYS_KIND_FILE
                } else {
                    FSYS_KIND_OTHER
                };
                let modified = metadata
                    .modified()
                    .ok()
                    .and_then(|time| time.duration_since(UNIX_EPOCH).ok())
                    .map(|duration| duration.as_millis() as i64)
                    .unwrap_or(0);
                // SAFETY: four `ref` cells, valid for the call.
                unsafe {
                    *kind = found;
                    *size = metadata.len() as i64;
                    *modified_ms = modified;
                    *read_only = metadata.permissions().readonly();
                }
                FSYS_OK
            }
            Err(error) => io_error(error),
        }
    })
}

/// The names in a folder, sorted by their bytes, NUL-separated.
#[no_mangle]
pub extern "C" fn fsys_dir_list(path: *const c_char) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let entries = match fs::read_dir(text_arg(path)) {
            Ok(entries) => entries,
            Err(error) => {
                io_error(error);
                return std::ptr::null_mut();
            }
        };
        let mut names = Vec::new();
        for entry in entries {
            match entry {
                Ok(entry) => names.push(entry.file_name().to_string_lossy().into_owned().into_bytes()),
                Err(error) => {
                    io_error(error);
                    return std::ptr::null_mut();
                }
            }
        }
        names.sort();
        buffer(joined(names))
    })
}

#[no_mangle]
pub extern "C" fn fsys_dir_create(path: *const c_char, recursive: bool) -> i32 {
    guard(FSYS_E_PANIC, || {
        let path = text_arg(path);
        status(if recursive { fs::create_dir_all(path) } else { fs::create_dir(path) })
    })
}

#[no_mangle]
pub extern "C" fn fsys_file_remove(path: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || status(fs::remove_file(text_arg(path))))
}

#[no_mangle]
pub extern "C" fn fsys_dir_remove(path: *const c_char, recursive: bool) -> i32 {
    guard(FSYS_E_PANIC, || {
        let path = text_arg(path);
        status(if recursive { fs::remove_dir_all(path) } else { fs::remove_dir(path) })
    })
}

#[no_mangle]
pub extern "C" fn fsys_rename(from: *const c_char, to: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || status(fs::rename(text_arg(from), text_arg(to))))
}

#[no_mangle]
pub extern "C" fn fsys_file_copy(from: *const c_char, to: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || status(fs::copy(text_arg(from), text_arg(to)).map(|_| ())))
}

/// The absolute form of an existing path, links resolved; null when it does not exist.
#[no_mangle]
pub extern "C" fn fsys_canonical(path: *const c_char) -> *mut c_char {
    guard(std::ptr::null_mut(), || match fs::canonicalize(text_arg(path)) {
        Ok(found) => owned_path(&strip_verbatim(found)),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

/// Windows' canonical paths start with `\\?\`; a program wants `C:\…` back, as it would type it.
fn strip_verbatim(path: PathBuf) -> PathBuf {
    let text = path.to_string_lossy();
    if let Some(rest) = text.strip_prefix(r"\\?\UNC\") {
        return PathBuf::from(format!(r"\\{rest}"));
    }
    if let Some(rest) = text.strip_prefix(r"\\?\") {
        return PathBuf::from(rest);
    }
    path
}

/// The system's folder for temporary files.
#[no_mangle]
pub extern "C" fn fsys_temp_dir() -> *mut c_char {
    guard(std::ptr::null_mut(), || owned_path(&std::env::temp_dir()))
}

static TEMP_COUNTER: AtomicU64 = AtomicU64::new(0);

/// Creates a new, empty file (or folder, with `directory`) with a name no other has, in `parent` or the system's
/// temporary folder when null: `<prefix><unique><suffix>`. Its path, or null.
#[no_mangle]
pub extern "C" fn fsys_temp_create(
    parent: *const c_char,
    prefix: *const c_char,
    suffix: *const c_char,
    directory: bool,
) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        let parent = optional_text_arg(parent).map(PathBuf::from).unwrap_or_else(std::env::temp_dir);
        let (prefix, suffix) = (text_arg(prefix), text_arg(suffix));
        let nanos = SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_nanos()).unwrap_or(0);
        for _ in 0..100 {
            let count = TEMP_COUNTER.fetch_add(1, Ordering::Relaxed);
            let unique = format!("{:x}{:x}{:x}", std::process::id(), nanos % 0xffff_ffff, count);
            let candidate = parent.join(format!("{prefix}{unique}{suffix}"));
            let created = if directory {
                fs::create_dir(&candidate)
            } else {
                fs::OpenOptions::new().write(true).create_new(true).open(&candidate).map(|_| ())
            };
            match created {
                Ok(()) => return owned_path(&candidate),
                Err(error) if error.kind() == io::ErrorKind::AlreadyExists => continue,
                Err(error) => {
                    io_error(error);
                    return std::ptr::null_mut();
                }
            }
        }
        set_error(FSYS_E_EXISTS, "no free temporary name after 100 tries");
        std::ptr::null_mut()
    })
}

// ---------------------------------------------------------------------------------------- standard streams

pub const FSYS_STDIN: i32 = 0;
pub const FSYS_STDOUT: i32 = 1;
pub const FSYS_STDERR: i32 = 2;

extern "C" {
    /// The C library's: `fflush(NULL)` flushes every stream it buffers.
    fn fflush(stream: *mut std::ffi::c_void) -> i32;
}

/// Writes to the standard output (1) or error (2), flushing the standard output after, so text written here
/// and text the host's `print` writes keep their order. The C library's buffers are flushed first: a native
/// Froglet program prints through them, and its earlier lines must come out before these bytes.
#[no_mangle]
pub extern "C" fn fsys_stream_write(stream: i32, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        // SAFETY: fflush(NULL) is defined by the C standard and touches only the C library's own streams.
        unsafe { fflush(std::ptr::null_mut()) };
        let bytes = bytes_arg(data, length);
        match stream {
            FSYS_STDOUT => {
                let mut out = io::stdout().lock();
                status(out.write_all(bytes).and_then(|_| out.flush()))
            }
            FSYS_STDERR => status(io::stderr().lock().write_all(bytes)),
            _ => {
                set_error(FSYS_E_INVALID_INPUT, format!("stream {stream} cannot be written"));
                FSYS_E_INVALID_INPUT
            }
        }
    })
}

/// The next line of the standard input without its `\n` or `\r\n`; null at the end of the input (error code 0)
/// or on failure (error recorded).
#[no_mangle]
pub extern "C" fn fsys_stdin_read_line() -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let mut line = Vec::new();
        match io::stdin().lock().read_until(b'\n', &mut line) {
            Ok(0) => {
                set_error(FSYS_OK, "");
                std::ptr::null_mut()
            }
            Ok(_) => {
                if line.last() == Some(&b'\n') {
                    line.pop();
                    if line.last() == Some(&b'\r') {
                        line.pop();
                    }
                }
                buffer(line)
            }
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

/// The rest of the standard input.
#[no_mangle]
pub extern "C" fn fsys_stdin_read_all() -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let mut all = Vec::new();
        match io::stdin().lock().read_to_end(&mut all) {
            Ok(_) => buffer(all),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

/// Whether the stream (0, 1 or 2) is a terminal rather than a file or a pipe.
#[no_mangle]
pub extern "C" fn fsys_is_terminal(stream: i32) -> bool {
    guard(false, || match stream {
        FSYS_STDIN => io::stdin().is_terminal(),
        FSYS_STDOUT => io::stdout().is_terminal(),
        FSYS_STDERR => io::stderr().is_terminal(),
        _ => false,
    })
}

// --------------------------------------------------------------------------------------------------- process

/// The arguments the program was started with, without its own name, NUL-separated.
///
/// A host that runs Froglet inside its own process (`frog run` on the VM or the IL tier) is not the program: it
/// names the program's arguments in `FROGLET_PROGRAM_ARGS` (separated by U+001F) together with its process id in
/// `FROGLET_PROGRAM_ARGS_PID`. The pair is read only by that very process, so a child that inherits the variables
/// still sees its own arguments.
#[no_mangle]
pub extern "C" fn fsys_args() -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let pid_matches = std::env::var("FROGLET_PROGRAM_ARGS_PID")
            .ok()
            .and_then(|text| text.parse::<u32>().ok())
            .is_some_and(|pid| pid == std::process::id());
        if pid_matches {
            if let Ok(text) = std::env::var("FROGLET_PROGRAM_ARGS") {
                let parts: Vec<Vec<u8>> = if text.is_empty() {
                    Vec::new()
                } else {
                    text.split('\u{1F}').map(|part| part.as_bytes().to_vec()).collect()
                };
                return buffer(joined(parts));
            }
        }
        let parts = std::env::args_os().skip(1).map(|arg| arg.to_string_lossy().into_owned().into_bytes());
        buffer(joined(parts))
    })
}

/// Ends the process with `code`, after flushing the standard output. Never returns.
#[no_mangle]
pub extern "C" fn fsys_exit(code: i32) {
    // SAFETY: as in fsys_stream_write.
    unsafe { fflush(std::ptr::null_mut()) };
    let _ = io::stdout().flush();
    let _ = io::stderr().flush();
    std::process::exit(code);
}

/// The variable's value, or null when it is not set (or not Unicode).
#[no_mangle]
pub extern "C" fn fsys_env_get(name: *const c_char) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        let name = text_arg(name);
        if name.is_empty() || name.contains('=') {
            return std::ptr::null_mut();
        }
        match std::env::var(name) {
            Ok(value) => owned_string(&value),
            Err(_) => std::ptr::null_mut(),
        }
    })
}

/// Sets the variable, or removes it when `value` is null.
#[no_mangle]
pub extern "C" fn fsys_env_set(name: *const c_char, value: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || {
        let name = text_arg(name);
        if name.is_empty() || name.contains('=') {
            set_error(FSYS_E_INVALID_INPUT, format!("'{name}' is not a variable name"));
            return FSYS_E_INVALID_INPUT;
        }
        // SAFETY: Rust 2024 marks these unsafe because another thread may read the environment at the same time;
        // Froglet programs set variables from their one main thread.
        #[allow(unused_unsafe)]
        unsafe {
            match optional_text_arg(value) {
                Some(value) => std::env::set_var(name, value),
                None => std::env::remove_var(name),
            }
        }
        FSYS_OK
    })
}

/// Every variable as `NAME=value`, NUL-separated, sorted by name.
#[no_mangle]
pub extern "C" fn fsys_env_list() -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let mut pairs: Vec<(String, String)> = std::env::vars_os()
            .map(|(name, value)| (name.to_string_lossy().into_owned(), value.to_string_lossy().into_owned()))
            .collect();
        pairs.sort();
        buffer(joined(pairs.into_iter().map(|(name, value)| format!("{name}={value}").into_bytes())))
    })
}

#[no_mangle]
pub extern "C" fn fsys_cwd() -> *mut c_char {
    guard(std::ptr::null_mut(), || match std::env::current_dir() {
        Ok(path) => owned_path(&path),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

#[no_mangle]
pub extern "C" fn fsys_set_cwd(path: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || status(std::env::set_current_dir(text_arg(path))))
}

#[no_mangle]
pub extern "C" fn fsys_pid() -> i64 {
    std::process::id() as i64
}

/// The path of the running executable, or null.
#[no_mangle]
pub extern "C" fn fsys_exe_path() -> *mut c_char {
    guard(std::ptr::null_mut(), || match std::env::current_exe() {
        Ok(path) => owned_path(&path),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

// ---------------------------------------------------------------------------------------- child processes

pub const FSYS_STDIO_INHERIT: i32 = 0;
pub const FSYS_STDIO_PIPE: i32 = 1;
pub const FSYS_STDIO_NULL: i32 = 2;

pub struct ChildHandle {
    child: Child,
    exit_code: Option<i32>,
    collected_out: Vec<u8>,
    collected_err: Vec<u8>,
}

fn stdio(mode: i32) -> Stdio {
    match mode {
        FSYS_STDIO_PIPE => Stdio::piped(),
        FSYS_STDIO_NULL => Stdio::null(),
        _ => Stdio::inherit(),
    }
}

/// Starts `program` (a name looked up on PATH, or a path) with `arguments` (NUL-separated), no shell involved.
/// `directory` null keeps the current folder. `environment` holds `NAME=value` pairs (NUL-separated) set on top
/// of the inherited variables, or instead of them with `clear_environment`. Each stream is `FSYS_STDIO_*`.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub extern "C" fn fsys_spawn(
    program: *const c_char,
    arguments: *const u8,
    arguments_length: usize,
    directory: *const c_char,
    environment: *const u8,
    environment_length: usize,
    clear_environment: bool,
    stdin_mode: i32,
    stdout_mode: i32,
    stderr_mode: i32,
) -> *mut ChildHandle {
    guard(std::ptr::null_mut(), || {
        let mut command = Command::new(text_arg(program));
        command.args(split_parts(bytes_arg(arguments, arguments_length)));
        if let Some(directory) = optional_text_arg(directory) {
            command.current_dir(directory);
        }
        if clear_environment {
            command.env_clear();
        }
        for pair in split_parts(bytes_arg(environment, environment_length)) {
            match pair.split_once('=') {
                Some((name, value)) => command.env(name, value),
                None => command.env(&pair, ""),
            };
        }
        command.stdin(stdio(stdin_mode)).stdout(stdio(stdout_mode)).stderr(stdio(stderr_mode));
        match command.spawn() {
            Ok(child) => Box::into_raw(Box::new(ChildHandle {
                child,
                exit_code: None,
                collected_out: Vec::new(),
                collected_err: Vec::new(),
            })),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

fn child<'a>(handle: *mut ChildHandle) -> &'a mut ChildHandle {
    // SAFETY: a ChildHandle fsys_spawn returned and fsys_child_free has not taken back.
    unsafe { &mut *handle }
}

#[no_mangle]
pub extern "C" fn fsys_child_pid(handle: *mut ChildHandle) -> i64 {
    child(handle).child.id() as i64
}

/// Writes to the child's standard input (started with `FSYS_STDIO_PIPE`).
#[no_mangle]
pub extern "C" fn fsys_child_write(handle: *mut ChildHandle, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || match child(handle).child.stdin.as_mut() {
        Some(stdin) => status(stdin.write_all(bytes_arg(data, length)).and_then(|_| stdin.flush())),
        None => {
            set_error(FSYS_E_CLOSED, "the child's standard input is not a pipe, or is closed");
            FSYS_E_CLOSED
        }
    })
}

/// Closes the child's standard input, so that a program reading it to the end sees the end.
#[no_mangle]
pub extern "C" fn fsys_child_close_stdin(handle: *mut ChildHandle) {
    let _ = guard((), || drop(child(handle).child.stdin.take()));
}

/// Reads at most `capacity` bytes of the child's standard output (1) or error (2): the count, 0 at the end, -1.
#[no_mangle]
pub extern "C" fn fsys_child_read_some(handle: *mut ChildHandle, stream: i32, destination: *mut u8, capacity: i64) -> i64 {
    guard(-1, || {
        let process = &mut child(handle).child;
        if capacity <= 0 {
            return 0;
        }
        // SAFETY: a List<UInt8> at least `capacity` long, valid for the call.
        let target = unsafe { std::slice::from_raw_parts_mut(destination, capacity as usize) };
        let result = match stream {
            FSYS_STDOUT => process.stdout.as_mut().map(|out| out.read(target)),
            FSYS_STDERR => process.stderr.as_mut().map(|err| err.read(target)),
            _ => None,
        };
        match result {
            Some(Ok(count)) => count as i64,
            Some(Err(error)) => {
                io_error(error);
                -1
            }
            None => {
                set_error(FSYS_E_CLOSED, format!("stream {stream} of the child is not a pipe"));
                -1
            }
        }
    })
}

fn exit_code(status: std::process::ExitStatus) -> i32 {
    if let Some(code) = status.code() {
        return code;
    }
    #[cfg(unix)]
    {
        use std::os::unix::process::ExitStatusExt;
        if let Some(signal) = status.signal() {
            return 128 + signal;
        }
    }
    -1
}

/// Waits for the child to end: 0 and its exit code in `code` (128 + the signal when a signal ended it).
#[no_mangle]
pub extern "C" fn fsys_child_wait(handle: *mut ChildHandle, code: *mut i32) -> i32 {
    guard(FSYS_E_PANIC, || {
        let state = child(handle);
        drop(state.child.stdin.take());
        if let Some(known) = state.exit_code {
            // SAFETY: a `ref` cell, valid for the call.
            unsafe { *code = known };
            return FSYS_OK;
        }
        match state.child.wait() {
            Ok(status) => {
                let found = exit_code(status);
                state.exit_code = Some(found);
                // SAFETY: as above.
                unsafe { *code = found };
                FSYS_OK
            }
            Err(error) => io_error(error),
        }
    })
}

/// Whether the child has ended (1, its code in `code`), is still running (0), or -1 on failure.
#[no_mangle]
pub extern "C" fn fsys_child_try_wait(handle: *mut ChildHandle, code: *mut i32) -> i32 {
    guard(-1, || {
        let state = child(handle);
        if let Some(known) = state.exit_code {
            // SAFETY: a `ref` cell, valid for the call.
            unsafe { *code = known };
            return 1;
        }
        match state.child.try_wait() {
            Ok(Some(status)) => {
                let found = exit_code(status);
                state.exit_code = Some(found);
                // SAFETY: as above.
                unsafe { *code = found };
                1
            }
            Ok(None) => 0,
            Err(error) => {
                io_error(error);
                -1
            }
        }
    })
}

/// Reads both piped outputs to their end (each on its own thread, so a child filling one pipe never blocks on the
/// other), then waits for the child; `fsys_child_take` then gives each output. `input` is written to its piped
/// standard input first (on a third thread), which is then closed.
#[no_mangle]
pub extern "C" fn fsys_child_collect(handle: *mut ChildHandle, input: *const u8, input_length: usize, code: *mut i32) -> i32 {
    guard(FSYS_E_PANIC, || {
        let state = child(handle);
        let payload = bytes_arg(input, input_length).to_vec();
        let writer = state.child.stdin.take().map(|mut stdin| {
            std::thread::spawn(move || {
                let _ = stdin.write_all(&payload);
            })
        });
        let out_reader = state.child.stdout.take().map(|mut out| {
            std::thread::spawn(move || {
                let mut bytes = Vec::new();
                out.read_to_end(&mut bytes).map(|_| bytes)
            })
        });
        let err_reader = state.child.stderr.take().map(|mut err| {
            std::thread::spawn(move || {
                let mut bytes = Vec::new();
                err.read_to_end(&mut bytes).map(|_| bytes)
            })
        });
        if let Some(writer) = writer {
            let _ = writer.join();
        }
        let mut failure: Option<io::Error> = None;
        if let Some(reader) = out_reader {
            match reader.join() {
                Ok(Ok(bytes)) => state.collected_out = bytes,
                Ok(Err(error)) => failure = Some(error),
                Err(_) => failure = Some(io::Error::other("the output reader panicked")),
            }
        }
        if let Some(reader) = err_reader {
            match reader.join() {
                Ok(Ok(bytes)) => state.collected_err = bytes,
                Ok(Err(error)) => failure = failure.or(Some(error)),
                Err(_) => failure = failure.or(Some(io::Error::other("the error reader panicked"))),
            }
        }
        let waited = fsys_child_wait(handle, code);
        match failure {
            Some(error) => io_error(error),
            None => waited,
        }
    })
}

/// What `fsys_child_collect` read from the standard output (1) or error (2), handed over once.
#[no_mangle]
pub extern "C" fn fsys_child_take(handle: *mut ChildHandle, stream: i32) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let state = child(handle);
        let bytes = match stream {
            FSYS_STDOUT => std::mem::take(&mut state.collected_out),
            FSYS_STDERR => std::mem::take(&mut state.collected_err),
            _ => Vec::new(),
        };
        buffer(bytes)
    })
}

#[no_mangle]
pub extern "C" fn fsys_child_kill(handle: *mut ChildHandle) -> i32 {
    guard(FSYS_E_PANIC, || {
        let state = child(handle);
        if state.exit_code.is_some() {
            return FSYS_OK;
        }
        status(state.child.kill())
    })
}

/// Releases the child. A child still running keeps running, detached; its pipes are closed.
#[no_mangle]
pub extern "C" fn fsys_child_free(handle: *mut ChildHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_spawn returned, each freed once (the Froglet handle sees to it).
        drop(unsafe { Box::from_raw(handle) });
    }
}

// ------------------------------------------------------------------------------------------------------ time

fn origin() -> Instant {
    static ORIGIN: std::sync::OnceLock<Instant> = std::sync::OnceLock::new();
    *ORIGIN.get_or_init(Instant::now)
}

/// Nanoseconds on a clock that never goes back, from an origin fixed at the first call.
#[no_mangle]
pub extern "C" fn fsys_monotonic_ns() -> i64 {
    origin().elapsed().as_nanos() as i64
}

/// Milliseconds since the Unix epoch, on the wall clock (which may jump).
#[no_mangle]
pub extern "C" fn fsys_wall_ms() -> i64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_millis() as i64).unwrap_or(0)
}

#[no_mangle]
pub extern "C" fn fsys_sleep_ms(milliseconds: i64) {
    if milliseconds > 0 {
        std::thread::sleep(std::time::Duration::from_millis(milliseconds as u64));
    }
}

// --------------------------------------------------------------------------------------------------- numbers

/// Parses a decimal floating-point number (Rust's grammar: `1.5`, `-2e10`, `inf`, `NaN`), correctly rounded.
/// False, and nothing written, when the text is not one.
#[no_mangle]
pub extern "C" fn fsys_parse_float(text: *const u8, length: usize, value: *mut f64) -> bool {
    guard(false, || {
        let Ok(text) = std::str::from_utf8(bytes_arg(text, length)) else {
            return false;
        };
        match text.parse::<f64>() {
            Ok(parsed) => {
                // SAFETY: a `ref Float` cell, valid for the call.
                unsafe { *value = parsed };
                true
            }
            Err(_) => false,
        }
    })
}

/// The shortest decimal text that reads back as `value` (`1.5`, `0.1`, `1e300`, `NaN`, `inf`).
#[no_mangle]
pub extern "C" fn fsys_format_float(value: f64) -> *mut c_char {
    guard(std::ptr::null_mut(), || owned_string(&format!("{value}")))
}

/// `value` with exactly `digits` digits after the point (0 to 100), rounded half to even as Rust's formatter does.
#[no_mangle]
pub extern "C" fn fsys_format_float_fixed(value: f64, digits: i32) -> *mut c_char {
    guard(std::ptr::null_mut(), || owned_string(&format!("{value:.*}", digits.clamp(0, 100) as usize)))
}

// ---------------------------------------------------------------------------------------------- randomness

#[cfg(windows)]
#[link(name = "bcrypt")]
extern "system" {
    fn BCryptGenRandom(algorithm: *mut std::ffi::c_void, buffer: *mut u8, length: u32, flags: u32) -> i32;
}

/// Fills `destination` with `capacity` bytes from the operating system's random source (BCryptGenRandom,
/// /dev/urandom). 0, or -1 with the failure recorded.
#[no_mangle]
pub extern "C" fn fsys_random_bytes(destination: *mut u8, capacity: i64) -> i32 {
    guard(-1, || {
        if capacity <= 0 {
            return 0;
        }
        // SAFETY: the destination is a List<UInt8> at least `capacity` long, valid for the call.
        let target = unsafe { std::slice::from_raw_parts_mut(destination, capacity as usize) };
        #[cfg(windows)]
        {
            const BCRYPT_USE_SYSTEM_PREFERRED_RNG: u32 = 2;
            for chunk in target.chunks_mut(u32::MAX as usize) {
                // SAFETY: a valid buffer of `chunk.len()` bytes; no algorithm handle with the preferred-RNG flag.
                let status = unsafe {
                    BCryptGenRandom(std::ptr::null_mut(), chunk.as_mut_ptr(), chunk.len() as u32,
                        BCRYPT_USE_SYSTEM_PREFERRED_RNG)
                };
                if status != 0 {
                    set_error(FSYS_E_OTHER, format!("BCryptGenRandom failed with status {status:#x}"));
                    return -1;
                }
            }
            0
        }
        #[cfg(not(windows))]
        {
            match fs::File::open("/dev/urandom").and_then(|mut file| file.read_exact(target)) {
                Ok(()) => 0,
                Err(error) => {
                    io_error(error);
                    -1
                }
            }
        }
    })
}

// ------------------------------------------------------------------------------------------------ local time

/// `struct tm`'s nine `int` fields, and room for what a C library adds after them (`tm_gmtoff`, `tm_zone`).
#[repr(C)]
struct Tm {
    fields: [i32; 9],
    rest: [u64; 4],
}

#[cfg(windows)]
extern "C" {
    fn _localtime64_s(tm: *mut Tm, time: *const i64) -> i32;
    fn _mkgmtime64(tm: *mut Tm) -> i64;
}

#[cfg(not(windows))]
extern "C" {
    fn localtime_r(time: *const i64, tm: *mut Tm) -> *mut Tm;
    fn timegm(tm: *mut Tm) -> i64;
}

/// The local time zone's offset from UTC, in seconds east, at `epoch_seconds` (daylight saving included), as the
/// C library knows it (TZ, /etc/localtime, the Windows time zone). 0 when it cannot tell.
#[no_mangle]
pub extern "C" fn fsys_local_offset(epoch_seconds: i64) -> i64 {
    guard(0, || {
        let mut tm = Tm { fields: [0; 9], rest: [0; 4] };
        #[cfg(windows)]
        // SAFETY: valid pointers to a `struct tm` sized buffer and a time value, for the call.
        let local = unsafe {
            if _localtime64_s(&mut tm, &epoch_seconds) != 0 {
                return 0;
            }
            _mkgmtime64(&mut tm)
        };
        #[cfg(not(windows))]
        // SAFETY: as above; `struct tm` fits in `Tm`.
        let local = unsafe {
            if localtime_r(&epoch_seconds, &mut tm).is_null() {
                return 0;
            }
            timegm(&mut tm)
        };
        if local == -1 { 0 } else { local - epoch_seconds }
    })
}

// ------------------------------------------------------------------------------------------------------ network

use std::net::{Shutdown, SocketAddr, TcpListener, TcpStream, ToSocketAddrs, UdpSocket};
use std::time::Duration;

/// A connected TCP stream, and the TLS session over it once `fsys_tls_client` or `fsys_tls_server` started one:
/// reads and writes then go through it.
pub struct TcpHandle {
    stream: TcpStream,
    tls: Option<rustls::Connection>,
}

/// A TCP socket listening for connections.
pub struct ListenerHandle {
    listener: TcpListener,
}

/// A UDP socket, and the sender of the last datagram it received.
pub struct UdpHandle {
    socket: UdpSocket,
    last_peer: Option<SocketAddr>,
}

fn millis(milliseconds: i64) -> Option<Duration> {
    if milliseconds > 0 {
        Some(Duration::from_millis(milliseconds as u64))
    } else {
        None
    }
}

fn addresses(host: &str, port: i32) -> io::Result<Vec<SocketAddr>> {
    if !(0..=65535).contains(&port) {
        return Err(io::Error::new(io::ErrorKind::InvalidInput, format!("port {port} is not in 0..65535")));
    }
    // A bare IPv6 address may come in brackets, as a URL writes it.
    let bare = host.strip_prefix('[').and_then(|h| h.strip_suffix(']')).unwrap_or(host);
    let found: Vec<SocketAddr> = (bare, port as u16).to_socket_addrs()?.collect();
    if found.is_empty() {
        return Err(io::Error::new(io::ErrorKind::NotFound, format!("no address for '{host}'")));
    }
    Ok(found)
}

/// The addresses a host name resolves to (or the address it is), NUL-separated, without ports.
#[no_mangle]
pub extern "C" fn fsys_resolve(host: *const c_char) -> *mut Buffer {
    guard(std::ptr::null_mut(), || match addresses(text_arg(host), 0) {
        Ok(found) => {
            let mut seen: Vec<String> = Vec::new();
            for address in found {
                let text = address.ip().to_string();
                if !seen.contains(&text) {
                    seen.push(text);
                }
            }
            buffer(joined(seen.into_iter().map(String::into_bytes)))
        }
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

/// Connects to `host`:`port`, trying each address the name resolves to; `timeout_ms` above 0 bounds each try.
#[no_mangle]
pub extern "C" fn fsys_tcp_connect(host: *const c_char, port: i32, timeout_ms: i64) -> *mut TcpHandle {
    guard(std::ptr::null_mut(), || {
        let candidates = match addresses(text_arg(host), port) {
            Ok(found) => found,
            Err(error) => {
                io_error(error);
                return std::ptr::null_mut();
            }
        };
        let mut last = io::Error::new(io::ErrorKind::NotFound, "no address to connect to");
        for address in candidates {
            let attempt = match millis(timeout_ms) {
                Some(limit) => TcpStream::connect_timeout(&address, limit),
                None => TcpStream::connect(address),
            };
            match attempt {
                Ok(stream) => return Box::into_raw(Box::new(TcpHandle { stream, tls: None })),
                Err(error) => last = error,
            }
        }
        io_error(last);
        std::ptr::null_mut()
    })
}

fn tcp<'a>(handle: *mut TcpHandle) -> &'a mut TcpHandle {
    // SAFETY: a TcpHandle this library returned and fsys_tcp_free has not taken back.
    unsafe { &mut *handle }
}

/// Reads at most `capacity` bytes: the count, 0 when the peer closed its side, -1 on failure (a read timeout is
/// FSYS_E_TIMED_OUT).
#[no_mangle]
pub extern "C" fn fsys_tcp_read(handle: *mut TcpHandle, destination: *mut u8, capacity: i64) -> i64 {
    guard(-1, || {
        if capacity <= 0 {
            return 0;
        }
        // SAFETY: a List<UInt8> at least `capacity` long, valid for the call.
        let target = unsafe { std::slice::from_raw_parts_mut(destination, capacity as usize) };
        loop {
            let connection = tcp(handle);
            let read = match connection.tls.as_mut() {
                Some(session) => match tls::tls_read(session, &mut connection.stream, target) {
                    // A peer that closes without close_notify: an end, as a plain socket gives (HTTP and the
                    // WebSocket framing say themselves where a message ends).
                    Err(error) if error.kind() == io::ErrorKind::UnexpectedEof => Ok(0),
                    other => other,
                },
                None => connection.stream.read(target),
            };
            match read {
                Ok(count) => return count as i64,
                Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                    set_error(FSYS_E_TIMED_OUT, "the read timed out");
                    return -1;
                }
                Err(error) => {
                    io_error(error);
                    return -1;
                }
            }
        }
    })
}

/// Writes every byte.
#[no_mangle]
pub extern "C" fn fsys_tcp_write(handle: *mut TcpHandle, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        let connection = tcp(handle);
        let written = match connection.tls.as_mut() {
            Some(session) => tls::tls_write(session, &mut connection.stream, bytes_arg(data, length)),
            None => connection.stream.write_all(bytes_arg(data, length)).and_then(|_| connection.stream.flush()),
        };
        match written {
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                set_error(FSYS_E_TIMED_OUT, "the write timed out");
                FSYS_E_TIMED_OUT
            }
            other => status(other),
        }
    })
}

/// Read and write timeouts in milliseconds; 0 or less waits for ever.
#[no_mangle]
pub extern "C" fn fsys_tcp_set_timeouts(handle: *mut TcpHandle, read_ms: i64, write_ms: i64) -> i32 {
    guard(FSYS_E_PANIC, || {
        let stream = &tcp(handle).stream;
        status(stream.set_read_timeout(millis(read_ms)).and_then(|_| stream.set_write_timeout(millis(write_ms))))
    })
}

#[no_mangle]
pub extern "C" fn fsys_tcp_set_nodelay(handle: *mut TcpHandle, on: bool) -> i32 {
    guard(FSYS_E_PANIC, || status(tcp(handle).stream.set_nodelay(on)))
}

/// Shuts down reading (0), writing (1) or both (2).
#[no_mangle]
pub extern "C" fn fsys_tcp_shutdown(handle: *mut TcpHandle, how: i32) -> i32 {
    guard(FSYS_E_PANIC, || {
        let side = match how {
            0 => Shutdown::Read,
            1 => Shutdown::Write,
            _ => Shutdown::Both,
        };
        let connection = tcp(handle);
        if side != Shutdown::Read {
            // TLS ends its half with a close_notify alert before the socket's.
            if let Some(session) = connection.tls.as_mut() {
                session.send_close_notify();
                let _ = session.complete_io(&mut connection.stream);
            }
        }
        match connection.stream.shutdown(side) {
            // Already closed by the peer: nothing left to shut.
            Err(error) if error.kind() == io::ErrorKind::NotConnected => FSYS_OK,
            other => status(other),
        }
    })
}

/// The address of this end (`local` true) or of the peer, as `ip:port` (`[ip]:port` for IPv6).
#[no_mangle]
pub extern "C" fn fsys_tcp_address(handle: *mut TcpHandle, local: bool) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        let stream = &tcp(handle).stream;
        match if local { stream.local_addr() } else { stream.peer_addr() } {
            Ok(address) => owned_string(&address.to_string()),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

#[no_mangle]
pub extern "C" fn fsys_tcp_free(handle: *mut TcpHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_tcp_connect or fsys_listener_accept returned, each freed once.
        drop(unsafe { Box::from_raw(handle) });
    }
}

/// Listens on `host`:`port` (port 0 lets the system choose; `fsys_listener_address` says which).
#[no_mangle]
pub extern "C" fn fsys_listen(host: *const c_char, port: i32) -> *mut ListenerHandle {
    guard(std::ptr::null_mut(), || {
        let bound = addresses(text_arg(host), port).and_then(|found| TcpListener::bind(&found[..]));
        match bound {
            Ok(listener) => Box::into_raw(Box::new(ListenerHandle { listener })),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

fn listener<'a>(handle: *mut ListenerHandle) -> &'a mut ListenerHandle {
    // SAFETY: a ListenerHandle fsys_listen returned and fsys_listener_free has not taken back.
    unsafe { &mut *handle }
}

/// The next connection; `timeout_ms` above 0 gives up after that long with FSYS_E_TIMED_OUT.
#[no_mangle]
pub extern "C" fn fsys_listener_accept(handle: *mut ListenerHandle, timeout_ms: i64) -> *mut TcpHandle {
    guard(std::ptr::null_mut(), || {
        let socket = &listener(handle).listener;
        let accepted = match millis(timeout_ms) {
            None => socket.accept(),
            Some(limit) => {
                // std has no accept timeout: poll a non-blocking socket until the deadline.
                if let Err(error) = socket.set_nonblocking(true) {
                    io_error(error);
                    return std::ptr::null_mut();
                }
                let deadline = Instant::now() + limit;
                let result = loop {
                    match socket.accept() {
                        Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                            if Instant::now() >= deadline {
                                break Err(io::Error::new(io::ErrorKind::TimedOut, "no connection came in time"));
                            }
                            std::thread::sleep(Duration::from_millis(1));
                        }
                        other => break other,
                    }
                };
                let _ = socket.set_nonblocking(false);
                result
            }
        };
        match accepted {
            Ok((stream, _)) => {
                let _ = stream.set_nonblocking(false);
                Box::into_raw(Box::new(TcpHandle { stream, tls: None }))
            }
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

/// The address the listener is bound to, as `ip:port`.
#[no_mangle]
pub extern "C" fn fsys_listener_address(handle: *mut ListenerHandle) -> *mut c_char {
    guard(std::ptr::null_mut(), || match listener(handle).listener.local_addr() {
        Ok(address) => owned_string(&address.to_string()),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

#[no_mangle]
pub extern "C" fn fsys_listener_free(handle: *mut ListenerHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_listen returned, each freed once.
        drop(unsafe { Box::from_raw(handle) });
    }
}

/// A UDP socket bound to `host`:`port` (port 0: the system chooses).
#[no_mangle]
pub extern "C" fn fsys_udp_bind(host: *const c_char, port: i32) -> *mut UdpHandle {
    guard(std::ptr::null_mut(), || {
        match addresses(text_arg(host), port).and_then(|found| UdpSocket::bind(&found[..])) {
            Ok(socket) => Box::into_raw(Box::new(UdpHandle { socket, last_peer: None })),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

fn udp<'a>(handle: *mut UdpHandle) -> &'a mut UdpHandle {
    // SAFETY: a UdpHandle fsys_udp_bind returned and fsys_udp_free has not taken back.
    unsafe { &mut *handle }
}

/// Sends one datagram to `host`:`port`: the count sent, or -1.
#[no_mangle]
pub extern "C" fn fsys_udp_send_to(handle: *mut UdpHandle, data: *const u8, length: usize, host: *const c_char, port: i32) -> i64 {
    guard(-1, || {
        let target = match addresses(text_arg(host), port) {
            Ok(found) => found[0],
            Err(error) => {
                io_error(error);
                return -1;
            }
        };
        match udp(handle).socket.send_to(bytes_arg(data, length), target) {
            Ok(count) => count as i64,
            Err(error) => {
                io_error(error);
                -1
            }
        }
    })
}

/// Receives one datagram, cut to `capacity` on every system: the length kept, or -1 (a timeout is FSYS_E_TIMED_OUT). Its sender is
/// kept for `fsys_udp_last_peer`.
#[no_mangle]
pub extern "C" fn fsys_udp_receive(handle: *mut UdpHandle, destination: *mut u8, capacity: i64) -> i64 {
    guard(-1, || {
        if capacity <= 0 {
            return 0;
        }
        // SAFETY: a List<UInt8> at least `capacity` long, valid for the call.
        let target = unsafe { std::slice::from_raw_parts_mut(destination, capacity as usize) };
        let socket = udp(handle);
        // Into a buffer as large as a datagram can be, then cut: Windows fails a receive into a smaller buffer
        // (WSAEMSGSIZE) where Unix truncates; this truncates everywhere.
        let mut whole = vec![0u8; 65536];
        match socket.socket.recv_from(&mut whole) {
            Ok((count, peer)) => {
                socket.last_peer = Some(peer);
                let kept = count.min(target.len());
                target[..kept].copy_from_slice(&whole[..kept]);
                kept as i64
            }
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                set_error(FSYS_E_TIMED_OUT, "the receive timed out");
                -1
            }
            Err(error) => {
                io_error(error);
                -1
            }
        }
    })
}

/// The sender of the last datagram received, as `ip:port`; null before the first.
#[no_mangle]
pub extern "C" fn fsys_udp_last_peer(handle: *mut UdpHandle) -> *mut c_char {
    guard(std::ptr::null_mut(), || match udp(handle).last_peer {
        Some(peer) => owned_string(&peer.to_string()),
        None => std::ptr::null_mut(),
    })
}

/// The address the socket is bound to, as `ip:port`.
#[no_mangle]
pub extern "C" fn fsys_udp_address(handle: *mut UdpHandle) -> *mut c_char {
    guard(std::ptr::null_mut(), || match udp(handle).socket.local_addr() {
        Ok(address) => owned_string(&address.to_string()),
        Err(error) => {
            io_error(error);
            std::ptr::null_mut()
        }
    })
}

/// A receive timeout in milliseconds; 0 or less waits for ever.
#[no_mangle]
pub extern "C" fn fsys_udp_set_timeout(handle: *mut UdpHandle, read_ms: i64) -> i32 {
    guard(FSYS_E_PANIC, || status(udp(handle).socket.set_read_timeout(millis(read_ms))))
}

#[no_mangle]
pub extern "C" fn fsys_udp_set_broadcast(handle: *mut UdpHandle, on: bool) -> i32 {
    guard(FSYS_E_PANIC, || status(udp(handle).socket.set_broadcast(on)))
}

#[no_mangle]
pub extern "C" fn fsys_udp_free(handle: *mut UdpHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_udp_bind returned, each freed once.
        drop(unsafe { Box::from_raw(handle) });
    }
}
