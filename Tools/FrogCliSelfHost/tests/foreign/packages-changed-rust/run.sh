# A crate whose files were changed on this machine after cargo unpacked them: frog.lock pins the archive, and cargo does not look at them again.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
other() { # <name>: another project of this machine, with the same frog.lock
    mkdir "$dir/$1" && cp "$dir/first/main.flet" "$dir/first/project.pad" "$dir/first/frog.lock" "$dir/$1" && cd "$dir/$1" || exit
}
short() { hashes | grep -v '^error: a compiler' | sed -E "s#$CARGO_HOME/registry/(src|cache)/[^/]*#<cargo>/\1#"; }
mkdir first && cd first || exit
printf 'import rust "tiny-words" as words\n\nprint(words.shout("hello"));\n' > main.flet
say add rust tiny-words > /dev/null
say run main.flet
source=$(ls -d "$CARGO_HOME"/registry/src/*/tiny-words-1.2.0); archive=$(ls "$CARGO_HOME"/registry/cache/*/tiny-words-1.2.0.crate)
change() { chmod -R u+w "$source" && printf '\npub fn added() {}\n' >> "$source/src/lib.rs"; }
echo "== written again as it was"
touch "$source/src/lib.rs"; other second
say run main.flet
echo "== changed"
change; other third
say check main.flet | sed 's/ (.*//'
say run main.flet | short
say install
say run main.flet
echo "== a file more"
echo 'fn main() {}' > "$source/build.rs"; other fourth
say run main.flet | short
say install | head -2
echo "== changed before this frog saw it"
change; export USERPROFILE="$dir/another/home"; other fifth
say run main.flet | short
say install | head -2
say run main.flet
echo "== its archive too"
change; printf x | dd of="$archive" bs=1 seek=20 conv=notrunc 2> /dev/null; export USERPROFILE="$dir/last/home"; other sixth
say run main.flet | short
say install --offline | said | grep -v '^  →'
say install | head -2
say run main.flet
