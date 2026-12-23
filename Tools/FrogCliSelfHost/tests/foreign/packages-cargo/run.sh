# A Cargo package of the project, whose Cargo.toml asks for a crate: `frog install` pins it with the others, and a build takes no other.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
cd app
say run main.flet
say install
hashes < frog.lock
say list
say run main.flet
echo "== a program that is called as the tool that compiles its crates"
cp main.flet cargo.flet
say run cargo.flet
rm cargo.flet
echo "== its Cargo.toml asks for more than frog.lock pins"
printf 'built = "1"\n' >> text/Cargo.toml
say run main.flet
say install
say run main.flet
echo "== another machine"
mkdir ../clone && cp -R main.flet project.pad text frog.lock ../clone && cd ../clone && machine other
say run main.flet
say install
say run main.flet
echo "== a Cargo.toml that cargo refuses"
printf 'built = "1"\n' >> text/Cargo.toml
say run main.flet | ours
