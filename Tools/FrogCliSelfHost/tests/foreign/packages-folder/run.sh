# A Froglet library, a folder of the project, that uses a crate: the project's frog.lock pins it, and the two may not ask for different versions.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
cd app
say install | head -4
say install --allow-capability ffi
say run main.flet
say list
echo "== the project asks for the crate too, in other versions"
say add rust tiny-words@=1.0.0
echo "== in the same ones"
say add rust tiny-words@1.2 | head -2
say run main.flet
