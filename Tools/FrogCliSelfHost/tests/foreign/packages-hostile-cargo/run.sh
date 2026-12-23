# What a Cargo.toml may do to `frog add` and `frog install`: hide that code of a crate runs when a program is built, or name an address of its own.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
echo "== frog add says which crates have code that runs when a program is built, however it is written"
for crate in built script-named script-tight macro-usual macro-tight macro-typed without; do
    mkdir "$dir/$crate" && cd "$dir/$crate" || exit
    say add rust $crate | grep -E '^(\$|error)|script|macro,|does not tell'
done
echo "== a Cargo package of the project that asks for a crate from elsewhere"
try() { # <what it is> <the lines of its Cargo.toml>
    echo "-- $1"
    rm -rf "$dir/project" && mkdir -p "$dir/project/app/shapes/src" "$dir/project/deeper/src" && cd "$dir/project/app" || exit
    printf 'project app {\n    version = "0.1.0"\n    include std\n}\n' > project.pad
    printf '[package]\nname = "shapes"\nversion = "0.1.0"\nedition = "2021"\n%s\n' "$2" > shapes/Cargo.toml
    printf '[package]\nname = "deeper"\nversion = "0.1.0"\nedition = "2021"\n[dependencies.far]\ngit = "%s/x.git"\n' "$REGISTRY/elsewhere" > ../deeper/Cargo.toml
    echo 'pub fn area() -> i32 { 1 }' | tee shapes/src/lib.rs > ../deeper/src/lib.rs
    [ -z "${3:-}" ] || printf '[workspace]\nmembers = ["shapes"]\n[workspace.dependencies]\n%s\n' "$3" > Cargo.toml
    say install | said | sed "s|$REGISTRY|<registry>|g"
    if [ -e "$dir/asked" ]; then echo "that address was asked:"; sort -u "$dir/asked"; rm "$dir/asked"; else echo "that address was not asked"; fi
}
try "git" "[dependencies]
far = { git = \"$REGISTRY/elsewhere/x.git\" }"
try "git, for one system, in a table of its own" "[target.'cfg(unix)'.dependencies.far]
\"git\"=\"$REGISTRY/elsewhere/x.git\""
try "another registry" "[dependencies]
far = { version = \"1\", registry-index = \"sparse+$REGISTRY/elsewhere/index/\" }"
try "by the workspace above" "[dependencies]
far.workspace = true" "far = { git = \"$REGISTRY/elsewhere/x.git\" }"
try "by a package it takes from a folder" "[dependencies]
deeper = { path = \"../../deeper\" }"
try "from crates.io" "[dependencies]
small-numbers = \"0.3\""
