//! Links libscoring.a, from SCORING_LIB_DIR or the example's build/ folder.

use std::path::PathBuf;

fn main() {
    let directory = std::env::var("SCORING_LIB_DIR")
        .map(PathBuf::from)
        .unwrap_or_else(|_| PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../build"));
    let archive = directory.join(if cfg!(windows) { "scoring_static.lib" } else { "libscoring.a" });
    println!("cargo:rerun-if-env-changed=SCORING_LIB_DIR");
    println!("cargo:rerun-if-changed={}", archive.display());
    // The archive by its path: a linker that found libscoring.dylib beside it would otherwise prefer that one.
    println!("cargo:rustc-link-arg-bins={}", archive.display());
    // CCMEL needs libm and nothing else; on macOS it is part of libSystem.
    if cfg!(all(unix, not(target_os = "macos"))) {
        println!("cargo:rustc-link-arg-bins=-lm");
    }
}
