# A folder whose name holds a `"`: a Rust file and a Cargo package are built there, and C, which has no way to write such a path, says so.
export USERPROFILE="$dir/home"
mkdir 'a "b" c' && cd 'a "b" c' || exit
printf 'int half(int n);\n' > physics.h; printf '#include "physics.h"\nint half(int n) { return n / 2; }\n' > physics.c
printf 'pub fn loud(text: &str) -> String { text.to_uppercase() }\n' > words.rs
printf 'using interop.c;\n\nimport physics.{half}\n\nprint(half(4));\n' > c.flet; printf 'using interop.rust;\n\nimport words.{loud}\n\nprint(loud("a"));\n' > rust.flet
"$frog" run c.flet 2>&1
"$frog" run rust.flet 2>&1
mkdir -p shapes/src && printf '[package]\nname = "shapes"\nversion = "0.1.0"\nedition = "2021"\n' > shapes/Cargo.toml && echo 'pub fn area(n: i64) -> i64 { n * n }' > shapes/src/lib.rs
printf 'using interop.rust;\n\nimport shapes.{area}\n\nprint(area(3));\n' > package.flet
"$frog" run package.flet 2>&1
