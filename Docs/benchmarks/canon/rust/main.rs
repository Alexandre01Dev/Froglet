// The Rust reference of the Canon benchmarks: the same cases, data and checks as ../flet, one case per process
// (`canonbench <case> [workdir]`), printing `RESULT name check t1 … t5` (ms) after one warmup run.
//
// csv100k, files1000 and decimal-free cases use the standard library only. JSON, gzip, SHA-256, BLAKE3, AES-GCM and
// regex come from crates (serde_json, flate2, sha2, blake3, ring, regex): ../run.py writes the Cargo.toml of a
// throwaway project outside the repository and builds it offline. Rust has no decimal type in std: not run.
use std::fmt::Display;
use std::io::{Read, Write};
use std::time::Instant;

fn bench<T: Display>(name: &str, mut kernel: impl FnMut() -> T) {
    let mut check = kernel();
    let mut line = String::new();
    for _ in 0..5 {
        let start = Instant::now();
        check = kernel();
        line.push_str(&format!(" {}", start.elapsed().as_secs_f64() * 1000.0));
    }
    println!("RESULT {} {}{}", name, check, line);
}

/// The same pseudo-random words in every language: an LCG, "w" + a number below 100000.
fn words(count: usize, separator: &str) -> String {
    let mut out: Vec<String> = Vec::with_capacity(count);
    let mut seed: i64 = 12345;
    for _ in 0..count {
        seed = (seed * 1103515245 + 12345) % 2147483648;
        out.push(format!("w{}", seed % 100000));
    }
    out.join(separator)
}

fn hundred_megabytes() -> Vec<u8> {
    b"0123456789abcdef".iter().copied().cycle().take(104857600).collect()
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let name = args.get(1).expect("usage: canonbench <case> [workdir]").as_str();
    let work = args.get(2).map(String::as_str).unwrap_or("work");
    match name {
        "json100k" => {
            use serde_json::{json, Value};
            let doc = Value::Array((0..100000i64)
                .map(|i| json!({"id": i, "name": format!("frog {}", i), "score": i * 7 % 1000, "ok": i % 3 == 0}))
                .collect());
            bench(name, || {
                let text = serde_json::to_string(&doc).unwrap();
                let back: Value = serde_json::from_str(&text).unwrap();
                if back.as_array().map(|a| a.len()) == Some(100000) { text.len() as i64 } else { -2 }
            });
        }
        "csv100k" => {
            let mut text = String::new();
            for i in 0..100000i64 {
                text.push_str(&format!("{},frog {},{},{}\n", i, i, i * 7 % 1000, if i % 10 == 0 { "ten" } else { "plain" }));
            }
            bench(name, || {
                let rows: Vec<Vec<&str>> = text.split('\n').filter(|l| !l.is_empty()).map(|l| l.split(',').collect()).collect();
                let total: usize = rows.iter().flat_map(|r| r.iter()).map(|f| f.len()).sum();
                if rows.len() == 100000 { total as i64 } else { -2 }
            });
        }
        "gzip10mb" => {
            let data = words(1450000, " ").into_bytes();
            bench(name, || {
                let mut gz = flate2::write::GzEncoder::new(Vec::new(), flate2::Compression::new(6));
                gz.write_all(&data).unwrap();
                let packed = gz.finish().unwrap();
                let mut back = Vec::new();
                flate2::read::GzDecoder::new(&packed[..]).read_to_end(&mut back).unwrap();
                back.len()
            });
        }
        "sha256_100mb" => {
            use sha2::Digest;
            let data = hundred_megabytes();
            bench(name, || {
                let d = sha2::Sha256::digest(&data);
                u32::from_be_bytes([d[0], d[1], d[2], d[3]])
            });
        }
        "sha256_100mb_ring" => {
            let data = hundred_megabytes();
            bench(name, || {
                let d = ring::digest::digest(&ring::digest::SHA256, &data);
                let d = d.as_ref();
                u32::from_be_bytes([d[0], d[1], d[2], d[3]])
            });
        }
        "blake3_100mb" => {
            let data = hundred_megabytes();
            bench(name, || {
                let d = blake3::hash(&data);
                let d = d.as_bytes();
                u32::from_be_bytes([d[0], d[1], d[2], d[3]])
            });
        }
        "aesgcm_100mb" => {
            use ring::aead::{Aad, LessSafeKey, Nonce, UnboundKey, AES_256_GCM};
            let data = hundred_megabytes();
            let key = LessSafeKey::new(UnboundKey::new(&AES_256_GCM, &[b'k'; 32]).unwrap());
            bench(name, || {
                let mut buffer = data.clone();
                key.seal_in_place_append_tag(Nonce::assume_unique_for_key([b'n'; 12]), Aad::empty(), &mut buffer).unwrap();
                let back = key.open_in_place(Nonce::assume_unique_for_key([b'n'; 12]), Aad::empty(), &mut buffer).unwrap();
                back.len()
            });
        }
        "files1000" => {
            let folder = std::path::Path::new(work).join("files");
            std::fs::create_dir_all(&folder).unwrap();
            let body = "ribbit ".repeat(146);
            bench(name, || {
                for i in 0..1000 {
                    std::fs::write(folder.join(format!("f{}.txt", i)), &body).unwrap();
                }
                let mut total = 0usize;
                for i in 0..1000 {
                    total += std::fs::read_to_string(folder.join(format!("f{}.txt", i))).unwrap().len();
                }
                for i in 0..1000 {
                    std::fs::remove_file(folder.join(format!("f{}.txt", i))).unwrap();
                }
                total
            });
        }
        "regex10mb" => {
            let text = words(1450000, " ");
            let simple = regex::Regex::new("w9[0-9][0-9][0-9][0-9] ").unwrap();
            bench(name, || simple.find_iter(&text).count());
        }
        _ => {
            eprintln!("unknown case {}", name);
            std::process::exit(3);
        }
    }
}
