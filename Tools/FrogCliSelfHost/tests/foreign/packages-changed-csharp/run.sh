# A library of a NuGet package that was changed on this machine: frog.lock pins the package, and NuGet does not look at its files again.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
bash "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages-csharp/libraries.sh" || exit
short() { hashes | grep -v '^error: a compiler' | sed "s|$NUGET_PACKAGES|<nuget>|"; }
mkdir first && cd first || exit
printf 'import csharp "Tiny.Words"\n\nprint(Words.Shout("hello"));\n' > main.flet
say add csharp Tiny.Words > /dev/null
say run main.flet
place="$NUGET_PACKAGES/tiny.words/1.2.0"
echo "== changed"
printf x >> "$place/lib/net8.0/Tiny.Words.dll"; mkdir ../second && cp main.flet project.pad frog.lock ../second && cd ../second || exit
say check main.flet | sed 's/ (.*//'
say run main.flet | short
say install | short
rm -rf "$place"
say install
say run main.flet
