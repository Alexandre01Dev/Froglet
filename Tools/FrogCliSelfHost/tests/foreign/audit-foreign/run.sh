# `frog audit` lists every foreign file that goes into the program: through other modules, wherever they are, through the packages that are folders,
# and the files that come behind the one an import names.
export USERPROFILE="$dir/home"
mkdir -p app/build app/csrc app/shapes/src app/phys outside && cd app || exit
c() { printf 'int %s(int n);\n' "$2" > "$1.h"; printf '#include "%s.h"\nint %s(int n) { return n + 1; }\n' "$(basename "$1")" "$2" > "$1.c"; }
package() { printf 'project %s {\n    version = "0.1.0"\n    include std\n    capabilities ffi\n}\n' "$2" > "$1/project.pad"; }
printf 'project app {\n    version = "0.1.0"\n    include std\n    dependencies {\n        phys { path = "phys" }\n        far { path = "../outside" }\n    }\n}\n' > project.pad
package phys phys; c phys/inner inner; printf 'using interop.c;\n\nimport inner.{inner}\n\nexport fun a(): Int { return inner(1); }\n' > phys/phys.flet
package ../outside far; c ../outside/beyond beyond; printf 'using interop.c;\n\nimport beyond.{beyond}\n\nexport fun b(): Int { return beyond(1); }\n' > ../outside/far.flet
c build/made made; printf 'using interop.c;\n\nimport build.made.{made}\n\nexport fun d(): Int { return made(1); }\n' > build/tools.flet
c csrc/deep deep; printf '#include "deep.h"\nint top(int n);\n' > csrc/top.h; printf '#include "top.h"\nint top(int n) { return deep(n); }\n' > csrc/top.c
printf 'from second import two\n\ndef one() -> int:\n    return two()\n' > first.py; printf 'def two() -> int:\n    return 2\n' > second.py
printf 'int both(int n);\n' > both.h; echo 'pub fn both(n: i64) -> i64 { n }' > both.rs
printf '[package]\nname = "shapes"\nversion = "0.1.0"\nedition = "2021"\n' > shapes/Cargo.toml; echo 'pub fn area(n: i64) -> i64 { n }' > shapes/src/lib.rs
printf 'using interop.c;\nusing interop.python;\nusing interop.rust;\n\nimport phys.{a}\nimport far.{b}\nimport build.tools.{d}\ninclude "csrc/top.h" as t;\nimport first.{one}\nimport shapes.{area}\nimport both.{both} using interop.rust;\n\nprint(a() + b() + d() + t.top(1) + one() + area(1) + both(1));\n' > main.flet
"$frog" install --allow-capability ffi > /dev/null
"$frog" check --no-fix main.flet | sed 's/ (.*//'
"$frog" audit . --format agent
