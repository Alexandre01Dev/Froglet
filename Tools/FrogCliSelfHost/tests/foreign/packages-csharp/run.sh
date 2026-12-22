# A NuGet package from nothing: added, used by a .cs file and by the name of one of its types; then the project on another machine.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
bash libraries.sh || exit
cd app
say check main.flet | head -4
say add csharp Tiny.Words
cat project.pad
hashes < frog.lock
say list
say doc csharp:Tiny.Words
say run main.flet
echo "== another machine has the sources, project.pad and frog.lock"
mkdir ../clone && cp main.flet Loud.cs project.pad frog.lock ../clone && cd ../clone && machine other
say check main.flet | head -4
say install
say run main.flet
say install --frozen --offline
echo "== taken out"
say remove csharp tiny.words
cat project.pad
newer csharp Tiny.Words 1.0.0 ""
