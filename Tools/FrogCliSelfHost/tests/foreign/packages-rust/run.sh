# A crate from nothing: searched, added, used by a .rs file and by its own name; then the project on another machine.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
cd app
say search rust tiny
say check main.flet | head -4
say add rust tiny_words
cat project.pad
hashes < frog.lock
say list
say doc rust:tiny-words bag
say doc rust:tiny-words joined
say run main.flet
echo "== a feature is asked for: the crate is compiled again"
say add rust tiny-words --features loud > /dev/null
grep tiny project.pad
say run louder.flet
echo "== another machine has the sources, project.pad and frog.lock"
mkdir ../clone && cp *.flet *.rs project.pad frog.lock ../clone && cd ../clone && machine other
say check main.flet | head -4
say run louder.flet | head -4
say install
say run louder.flet
say install --frozen --offline
echo "== taken out"
say remove rust tiny-words
cat project.pad
newer rust tiny-words =1.0.0 1.0
echo "== a crate whose module is the file it is in"
say add rust looped > /dev/null
say doc rust:looped
