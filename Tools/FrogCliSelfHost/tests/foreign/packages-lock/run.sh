# frog.lock written by hand, or out of date: a check says what is wrong with it, starts nothing and downloads nothing.
hash=sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef
try() { # <what is wrong> <"foreign" of the lock>
    echo "== $1"
    printf '{\n  "formatVersion": 1,\n  "requires": {},\n  "packages": {},\n  "foreign": %s\n}\n' "$2" > frog.lock
    "$frog" check main.flet 2>&1 | grep -E '^(error FLET|  frog.lock|OK)'
}
asks='"requires": { "rust:regex": "1.13" }'
try "nothing pinned" "{ $asks, \"packages\": {} }"
try "a version that is not the one asked for" "{ $asks, \"packages\": { \"rust:regex 1.12.0\": { \"hash\": \"$hash\" } } }"
try "written for another line of project.pad" "{ \"requires\": { \"rust:regex\": \"1.12\" }, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" } } }"
try "no hash" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": {} } }"
try "a hash that is none" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"sha256:12; touch pwned\" } } }"
try "a name that is none" "{ $asks, \"packages\": { \"rust:regex; touch pwned 1.13.2\": { \"hash\": \"$hash\" } } }"
try "a path for a version" "{ $asks, \"packages\": { \"rust:regex ../../../etc\": { \"hash\": \"$hash\" } } }"
try "a file with a folder" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" }, \"python:numpy 2.5.5\": { \"files\": { \"../../numpy.whl\": \"$hash\" } } } }"
try "a language that frog does not install" "{ $asks, \"packages\": { \"cobol:regex 1.13.2\": { \"hash\": \"$hash\" } } }"
try "a package that needs one that is not pinned" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\", \"needs\": [\"memchr 2.8.4\"] } } }"
try "a list where names are expected" "{ $asks, \"packages\": [] }"
try "a field that no frog writes" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\", \"source\": \"https://example.org\" } } }"
try "one beside them" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" } }, \"more\": [] }"
try "two hashes" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\", \"hash\": \"$hash\" } } }"
try "one crate under two spellings" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" }, \"rust:Regex 1.13.2\": { \"hash\": \"$hash\" } } }"
try "two versions of a Python package" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" }, \"python:a-b 1\": { \"hash\": \"$hash\" }, \"python:A_b 2\": { \"hash\": \"$hash\" } } }"
try "all of it twice" "{ $asks, \"packages\": {} }, \"foreign\": { $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" } } }"
try "right, with two versions of a crate" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" }, \"rust:regex 0.9.0\": { \"hash\": \"$hash\" } } }"
try "right, and the crate is not on this machine" "{ $asks, \"packages\": { \"rust:regex 1.13.2\": { \"hash\": \"$hash\" } } }"
echo "== the same with a file that uses it"
echo 'import rust "regex" as regex; print(regex.escape("a.b"));' > uses.flet
CARGO_HOME="$dir/nothing" "$frog" check uses.flet 2>&1 | head -1
echo "== nothing but frog.lock was written: $(ls -A | grep -v -E '^(command|expected\.txt|run\.sh|main\.flet|uses\.flet|project\.pad|frog\.lock)$')"
