// SQLite, bundled (libsqlite3-sys compiles the amalgamation): a database handle and prepared statements, as thin as
// SQLite's own C API. canon.db builds rows, transactions and parameters on top.
//
// A failure records SQLite's message with FSYS_E_INVALID_INPUT for a misuse or a bad statement, FSYS_E_DENIED for a
// read-only or locked database, FSYS_E_NOT_FOUND for a file that cannot be opened, FSYS_E_INVALID_DATA for a
// constraint or a corrupt file, and the SQLite result code is kept for fsys_db_last_code.

use crate::{buffer, bytes_arg, guard, owned_string, set_error, text_arg, Buffer, FSYS_E_DENIED, FSYS_E_INVALID_DATA,
    FSYS_E_INVALID_INPUT, FSYS_E_NOT_FOUND, FSYS_E_OTHER, FSYS_E_PANIC, FSYS_E_TIMED_OUT, FSYS_OK};
use libsqlite3_sys as ffi;
use std::cell::Cell;
use std::ffi::{c_char, c_int, CStr, CString};

pub const FSYS_DB_READ_ONLY: i32 = 1;
pub const FSYS_DB_CREATE: i32 = 2;

pub const FSYS_STEP_ROW: i32 = 1;
pub const FSYS_STEP_DONE: i32 = 0;

extern "C" {
    // In the bundled library, but not in libsqlite3-sys's bindings: closes once the last statement is finalized.
    fn sqlite3_close_v2(db: *mut ffi::sqlite3) -> c_int;
}

thread_local! {
    static LAST_SQLITE_CODE: Cell<c_int> = const { Cell::new(0) };
}

pub struct DbHandle {
    db: *mut ffi::sqlite3,
}

pub struct StatementHandle {
    statement: *mut ffi::sqlite3_stmt,
}

fn record(code: c_int, message: String) -> i32 {
    LAST_SQLITE_CODE.with(|last| last.set(code));
    let kind = match code & 0xff {
        ffi::SQLITE_READONLY | ffi::SQLITE_PERM | ffi::SQLITE_AUTH => FSYS_E_DENIED,
        ffi::SQLITE_BUSY | ffi::SQLITE_LOCKED => FSYS_E_TIMED_OUT,
        ffi::SQLITE_CANTOPEN | ffi::SQLITE_NOTFOUND => FSYS_E_NOT_FOUND,
        ffi::SQLITE_CONSTRAINT | ffi::SQLITE_CORRUPT | ffi::SQLITE_NOTADB | ffi::SQLITE_MISMATCH | ffi::SQLITE_TOOBIG => FSYS_E_INVALID_DATA,
        ffi::SQLITE_ERROR | ffi::SQLITE_RANGE | ffi::SQLITE_MISUSE => FSYS_E_INVALID_INPUT,
        _ => FSYS_E_OTHER,
    };
    set_error(kind, message);
    kind
}

fn message_of(db: *mut ffi::sqlite3) -> String {
    if db.is_null() {
        return "SQLite could not allocate a connection".to_string();
    }
    // SAFETY: a live connection; sqlite3_errmsg's text stays valid until the next call on it.
    unsafe { CStr::from_ptr(ffi::sqlite3_errmsg(db)) }.to_string_lossy().into_owned()
}

fn failed(db: *mut ffi::sqlite3, code: c_int) -> i32 {
    record(code, message_of(db))
}

/// The SQLite result code (extended) of the last failure on this thread.
#[no_mangle]
pub extern "C" fn fsys_db_last_code() -> i32 {
    LAST_SQLITE_CODE.with(|last| last.get())
}

/// The SQLite version, as "3.46.0".
#[no_mangle]
pub extern "C" fn fsys_db_version() -> *mut c_char {
    // SAFETY: a static string of the library.
    owned_string(&unsafe { CStr::from_ptr(ffi::sqlite3_libversion()) }.to_string_lossy())
}

/// Opens (or with FSYS_DB_CREATE creates) the database at `path`; ":memory:" for one in memory.
#[no_mangle]
pub extern "C" fn fsys_db_open(path: *const c_char, flags: i32) -> *mut DbHandle {
    guard(std::ptr::null_mut(), || {
        let Ok(name) = CString::new(text_arg(path)) else {
            record(ffi::SQLITE_MISUSE, "a path with a NUL".to_string());
            return std::ptr::null_mut();
        };
        let mut open_flags = if flags & FSYS_DB_READ_ONLY != 0 {
            ffi::SQLITE_OPEN_READONLY
        } else {
            ffi::SQLITE_OPEN_READWRITE
        };
        if flags & FSYS_DB_CREATE != 0 && flags & FSYS_DB_READ_ONLY == 0 {
            open_flags |= ffi::SQLITE_OPEN_CREATE;
        }
        open_flags |= ffi::SQLITE_OPEN_URI | ffi::SQLITE_OPEN_NOMUTEX;
        let mut db: *mut ffi::sqlite3 = std::ptr::null_mut();
        // SAFETY: a valid C string; db receives a handle, also on failure (then closed below).
        let code = unsafe { ffi::sqlite3_open_v2(name.as_ptr(), &mut db, open_flags, std::ptr::null()) };
        if code != ffi::SQLITE_OK {
            failed(db, code);
            // SAFETY: a handle sqlite3_open_v2 gave, or null, which close accepts.
            unsafe { sqlite3_close_v2(db) };
            return std::ptr::null_mut();
        }
        // SAFETY: a live connection.
        unsafe {
            ffi::sqlite3_extended_result_codes(db, 1);
            ffi::sqlite3_busy_timeout(db, 5000);
        }
        Box::into_raw(Box::new(DbHandle { db }))
    })
}

fn database(handle: *mut DbHandle) -> *mut ffi::sqlite3 {
    // SAFETY: a DbHandle fsys_db_open returned and fsys_db_free has not taken back.
    unsafe { (*handle).db }
}

/// Runs one or more statements that return no rows.
#[no_mangle]
pub extern "C" fn fsys_db_exec(handle: *mut DbHandle, sql: *const c_char) -> i32 {
    guard(FSYS_E_PANIC, || {
        let db = database(handle);
        let mut error: *mut c_char = std::ptr::null_mut();
        // SAFETY: a live connection and a valid C string; the error text is freed with sqlite3_free.
        let code = unsafe { ffi::sqlite3_exec(db, sql, None, std::ptr::null_mut(), &mut error) };
        if code == ffi::SQLITE_OK {
            return FSYS_OK;
        }
        let message = if error.is_null() {
            message_of(db)
        } else {
            // SAFETY: as above.
            let text = unsafe { CStr::from_ptr(error) }.to_string_lossy().into_owned();
            unsafe { ffi::sqlite3_free(error.cast()) };
            text
        };
        record(code, message)
    })
}

/// How long a statement waits for a lock held by another connection, in milliseconds.
#[no_mangle]
pub extern "C" fn fsys_db_busy_timeout(handle: *mut DbHandle, milliseconds: i32) -> i32 {
    // SAFETY: a live connection.
    guard(FSYS_E_PANIC, || match unsafe { ffi::sqlite3_busy_timeout(database(handle), milliseconds) } {
        ffi::SQLITE_OK => FSYS_OK,
        code => failed(database(handle), code),
    })
}

/// The rows the last INSERT, UPDATE or DELETE changed.
#[no_mangle]
pub extern "C" fn fsys_db_changes(handle: *mut DbHandle) -> i64 {
    // SAFETY: a live connection.
    guard(-1, || unsafe { ffi::sqlite3_changes64(database(handle)) })
}

/// The rowid of the last row inserted.
#[no_mangle]
pub extern "C" fn fsys_db_last_insert_rowid(handle: *mut DbHandle) -> i64 {
    // SAFETY: a live connection.
    guard(-1, || unsafe { ffi::sqlite3_last_insert_rowid(database(handle)) })
}

/// Whether the connection is outside any transaction.
#[no_mangle]
pub extern "C" fn fsys_db_autocommit(handle: *mut DbHandle) -> bool {
    // SAFETY: a live connection.
    guard(false, || unsafe { ffi::sqlite3_get_autocommit(database(handle)) } != 0)
}

/// Closes the connection; statements not yet freed keep it open until they are (sqlite3_close_v2).
#[no_mangle]
pub extern "C" fn fsys_db_free(handle: *mut DbHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_db_open returned, each freed once.
        let owned = unsafe { Box::from_raw(handle) };
        unsafe { sqlite3_close_v2(owned.db) };
    }
}

/// Compiles the first statement of `sql`; `rest` (when not null) receives the length in bytes of what follows it.
#[no_mangle]
pub extern "C" fn fsys_db_prepare(handle: *mut DbHandle, sql: *const c_char, rest: *mut i64) -> *mut StatementHandle {
    guard(std::ptr::null_mut(), || {
        let db = database(handle);
        let mut statement: *mut ffi::sqlite3_stmt = std::ptr::null_mut();
        let mut tail: *const c_char = std::ptr::null();
        // SAFETY: a live connection, a valid C string (-1: up to its NUL), out pointers to locals.
        let code = unsafe { ffi::sqlite3_prepare_v2(db, sql, -1, &mut statement, &mut tail) };
        if code != ffi::SQLITE_OK {
            failed(db, code);
            return std::ptr::null_mut();
        }
        if !rest.is_null() {
            // SAFETY: tail points into the same C string, at or before its NUL.
            let remaining = if tail.is_null() { 0 } else { unsafe { CStr::from_ptr(tail) }.to_bytes().len() as i64 };
            unsafe { *rest = remaining };
        }
        if statement.is_null() {
            record(ffi::SQLITE_MISUSE, "no statement: the SQL is empty or a comment".to_string());
            return std::ptr::null_mut();
        }
        Box::into_raw(Box::new(StatementHandle { statement }))
    })
}

fn statement(handle: *mut StatementHandle) -> *mut ffi::sqlite3_stmt {
    // SAFETY: a StatementHandle fsys_db_prepare returned and fsys_stmt_free has not taken back.
    unsafe { (*handle).statement }
}

fn bound(handle: *mut StatementHandle, code: c_int) -> i32 {
    if code == ffi::SQLITE_OK {
        FSYS_OK
    } else {
        // SAFETY: a live statement's connection.
        failed(unsafe { ffi::sqlite3_db_handle(statement(handle)) }, code)
    }
}

/// How many parameters the statement takes; they are numbered from 1.
#[no_mangle]
pub extern "C" fn fsys_stmt_parameter_count(handle: *mut StatementHandle) -> i32 {
    // SAFETY: a live statement.
    guard(-1, || unsafe { ffi::sqlite3_bind_parameter_count(statement(handle)) })
}

/// The number of the parameter `name` (with its `:`, `@` or `$`), 0 when there is none.
#[no_mangle]
pub extern "C" fn fsys_stmt_parameter_index(handle: *mut StatementHandle, name: *const c_char) -> i32 {
    // SAFETY: a live statement and a valid C string.
    guard(0, || unsafe { ffi::sqlite3_bind_parameter_index(statement(handle), name) })
}

#[no_mangle]
pub extern "C" fn fsys_stmt_bind_null(handle: *mut StatementHandle, index: i32) -> i32 {
    // SAFETY: a live statement.
    guard(FSYS_E_PANIC, || bound(handle, unsafe { ffi::sqlite3_bind_null(statement(handle), index) }))
}

#[no_mangle]
pub extern "C" fn fsys_stmt_bind_int(handle: *mut StatementHandle, index: i32, value: i64) -> i32 {
    // SAFETY: a live statement.
    guard(FSYS_E_PANIC, || bound(handle, unsafe { ffi::sqlite3_bind_int64(statement(handle), index, value) }))
}

#[no_mangle]
pub extern "C" fn fsys_stmt_bind_float(handle: *mut StatementHandle, index: i32, value: f64) -> i32 {
    // SAFETY: a live statement.
    guard(FSYS_E_PANIC, || bound(handle, unsafe { ffi::sqlite3_bind_double(statement(handle), index, value) }))
}

/// Binds UTF-8 text, which SQLite copies.
#[no_mangle]
pub extern "C" fn fsys_stmt_bind_text(handle: *mut StatementHandle, index: i32, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        let bytes = bytes_arg(data, length);
        // SAFETY: a live statement; SQLITE_TRANSIENT makes SQLite copy the bytes before returning.
        bound(handle, unsafe {
            ffi::sqlite3_bind_text64(statement(handle), index, bytes.as_ptr().cast(), bytes.len() as u64,
                ffi::SQLITE_TRANSIENT(), ffi::SQLITE_UTF8 as u8)
        })
    })
}

/// Binds a blob, which SQLite copies.
#[no_mangle]
pub extern "C" fn fsys_stmt_bind_blob(handle: *mut StatementHandle, index: i32, data: *const u8, length: usize) -> i32 {
    guard(FSYS_E_PANIC, || {
        let bytes = bytes_arg(data, length);
        // SAFETY: as for text; a zero-length blob is bound as such, not as NULL.
        bound(handle, unsafe {
            ffi::sqlite3_bind_zeroblob64(statement(handle), index, 0);
            if bytes.is_empty() {
                ffi::SQLITE_OK
            } else {
                ffi::sqlite3_bind_blob64(statement(handle), index, bytes.as_ptr().cast(), bytes.len() as u64,
                    ffi::SQLITE_TRANSIENT())
            }
        })
    })
}

/// Runs the statement to its next row: FSYS_STEP_ROW, FSYS_STEP_DONE, or -1 on failure.
#[no_mangle]
pub extern "C" fn fsys_stmt_step(handle: *mut StatementHandle) -> i32 {
    guard(-1, || {
        // SAFETY: a live statement.
        match unsafe { ffi::sqlite3_step(statement(handle)) } {
            ffi::SQLITE_ROW => FSYS_STEP_ROW,
            ffi::SQLITE_DONE => FSYS_STEP_DONE,
            code => {
                // SAFETY: as above.
                failed(unsafe { ffi::sqlite3_db_handle(statement(handle)) }, code);
                -1
            }
        }
    })
}

/// Back to before the first step, its bindings kept (`clear` drops them too).
#[no_mangle]
pub extern "C" fn fsys_stmt_reset(handle: *mut StatementHandle, clear: bool) -> i32 {
    guard(FSYS_E_PANIC, || {
        // SAFETY: a live statement. sqlite3_reset repeats the last step's error, which was reported already.
        unsafe {
            ffi::sqlite3_reset(statement(handle));
            if clear {
                ffi::sqlite3_clear_bindings(statement(handle));
            }
        }
        FSYS_OK
    })
}

#[no_mangle]
pub extern "C" fn fsys_stmt_column_count(handle: *mut StatementHandle) -> i32 {
    // SAFETY: a live statement.
    guard(-1, || unsafe { ffi::sqlite3_column_count(statement(handle)) })
}

/// The name of column `index` (from 0), as the statement gives it (its `AS` name if any).
#[no_mangle]
pub extern "C" fn fsys_stmt_column_name(handle: *mut StatementHandle, index: i32) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        // SAFETY: a live statement; the name stays valid until the statement changes.
        let name = unsafe { ffi::sqlite3_column_name(statement(handle), index) };
        if name.is_null() {
            record(ffi::SQLITE_RANGE, format!("no column {index}"));
            return std::ptr::null_mut();
        }
        owned_string(&unsafe { CStr::from_ptr(name) }.to_string_lossy())
    })
}

/// The type of column `index` in the current row: 1 integer, 2 float, 3 text, 4 blob, 5 null.
#[no_mangle]
pub extern "C" fn fsys_stmt_column_type(handle: *mut StatementHandle, index: i32) -> i32 {
    // SAFETY: a live statement on a row.
    guard(-1, || unsafe { ffi::sqlite3_column_type(statement(handle), index) })
}

#[no_mangle]
pub extern "C" fn fsys_stmt_column_int(handle: *mut StatementHandle, index: i32) -> i64 {
    // SAFETY: as above.
    guard(0, || unsafe { ffi::sqlite3_column_int64(statement(handle), index) })
}

#[no_mangle]
pub extern "C" fn fsys_stmt_column_float(handle: *mut StatementHandle, index: i32) -> f64 {
    // SAFETY: as above.
    guard(0.0, || unsafe { ffi::sqlite3_column_double(statement(handle), index) })
}

/// The bytes of column `index`: its text in UTF-8, or its blob.
#[no_mangle]
pub extern "C" fn fsys_stmt_column_bytes(handle: *mut StatementHandle, index: i32) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let statement = statement(handle);
        // SAFETY: a live statement on a row; the pointer is valid until the next step, and read before it.
        unsafe {
            let is_blob = ffi::sqlite3_column_type(statement, index) == ffi::SQLITE_BLOB;
            let data: *const u8 = if is_blob {
                ffi::sqlite3_column_blob(statement, index).cast()
            } else {
                ffi::sqlite3_column_text(statement, index)
            };
            let length = ffi::sqlite3_column_bytes(statement, index).max(0) as usize;
            buffer(if data.is_null() { Vec::new() } else { std::slice::from_raw_parts(data, length).to_vec() })
        }
    })
}

/// The statement's SQL with its parameters' current values, for a log.
#[no_mangle]
pub extern "C" fn fsys_stmt_expanded_sql(handle: *mut StatementHandle) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        // SAFETY: a live statement; the text is freed with sqlite3_free.
        unsafe {
            let text = ffi::sqlite3_expanded_sql(statement(handle));
            if text.is_null() {
                return owned_string("");
            }
            let copy = owned_string(&CStr::from_ptr(text).to_string_lossy());
            ffi::sqlite3_free(text.cast());
            copy
        }
    })
}

#[no_mangle]
pub extern "C" fn fsys_stmt_free(handle: *mut StatementHandle) {
    if !handle.is_null() {
        // SAFETY: only pointers fsys_db_prepare returned, each freed once.
        let owned = unsafe { Box::from_raw(handle) };
        unsafe { ffi::sqlite3_finalize(owned.statement) };
    }
}
