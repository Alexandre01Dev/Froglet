# A Python package from nothing: added, imported by its name and by a .py file; then the project on another machine.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
cd app
say check main.flet | head -4 | steady
say add python tiny-words | steady
cat project.pad
hashes < frog.lock
say list
say doc python:tiny_words shout
say run main.flet
echo "== another machine has the sources, project.pad and frog.lock"
mkdir ../clone && cp main.flet tools.py project.pad frog.lock ../clone && cd ../clone && machine other
say check main.flet | head -4 | steady
say install | steady
say run main.flet
say install --frozen --offline
echo "== taken out: what only it needed goes too"
say remove python tiny-words
ls .venv/lib/python3.*/site-packages
cat project.pad
newer python tiny-words ==1.0.0 1.0
echo "== a package without a wheel is built, which runs its author's code: only when that is accepted"
mkdir ../source && cd ../source && machine here
say add python source-only | said | steady
say add python source-only --allow-build source-only | steady
echo 'import python "source_only" as source; print(source.built());' > main.flet
say run main.flet
mkdir ../sourced && cp main.flet project.pad frog.lock ../sourced && cd ../sourced && machine other
say install | said | steady
say install --allow-build source-only | steady
