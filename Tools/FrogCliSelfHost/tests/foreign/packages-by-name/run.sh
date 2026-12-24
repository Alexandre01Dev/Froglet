# A package called by its own name where its module has another one, and a package that is not found after one that is there.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
mkdir app && cd app
say add python tiny-words | steady
say doc python:tiny-words
printf 'import python "tiny-words" as words\n\nprint(words.shout("a"));\n' > main.flet
say check --no-fix main.flet
say add python tiny-wrods | said | steady
