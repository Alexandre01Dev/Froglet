// zstd (RFC 8878) over the reference library. DEFLATE, gzip and zip are written in Froglet (canon.compress); zstd
// is not, for its size.

use crate::{buffer, bytes_arg, guard, io_error, set_error, Buffer, FSYS_E_INVALID_DATA, FSYS_E_INVALID_INPUT};
use std::io::Read;

/// `data` compressed at `level` (1 to 22; 0 for the library's default, 3).
#[no_mangle]
pub extern "C" fn fsys_zstd_compress(data: *const u8, length: usize, level: i32) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        if !(0..=22).contains(&level) {
            set_error(FSYS_E_INVALID_INPUT, "a zstd level from 1 to 22, or 0 for the default");
            return std::ptr::null_mut();
        }
        match zstd::bulk::compress(bytes_arg(data, length), level) {
            Ok(out) => buffer(out),
            Err(error) => {
                io_error(error);
                std::ptr::null_mut()
            }
        }
    })
}

/// The data of zstd frames, at most `limit` bytes of it: more is FSYS_E_INVALID_DATA, so that a small input
/// cannot fill the memory.
#[no_mangle]
pub extern "C" fn fsys_zstd_decompress(data: *const u8, length: usize, limit: i64) -> *mut Buffer {
    guard(std::ptr::null_mut(), || {
        let mut decoder = match zstd::stream::read::Decoder::new(bytes_arg(data, length)) {
            Ok(decoder) => decoder,
            Err(error) => {
                io_error(error);
                return std::ptr::null_mut();
            }
        };
        let cap = if limit > 0 { limit as u64 } else { u64::MAX - 1 };
        let mut out = Vec::new();
        match (&mut decoder).take(cap + 1).read_to_end(&mut out) {
            Ok(_) if out.len() as u64 > cap => {
                set_error(FSYS_E_INVALID_DATA, format!("the data is larger than {cap} bytes"));
                std::ptr::null_mut()
            }
            Ok(_) => buffer(out),
            Err(error) => {
                set_error(FSYS_E_INVALID_DATA, format!("not zstd data: {error}"));
                std::ptr::null_mut()
            }
        }
    })
}
