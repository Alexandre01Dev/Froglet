# A package of Python that is not what frog.lock pins: an environment that came with a clone and says it has it, a file changed since, another
# hash written in the lock.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
packages() { ls -d .venv/lib/python3.*/site-packages; }
short() { hashes | grep -v '^error: a compiler' | sed -E 's|python3\.[0-9]+|python3.x|'; }
mkdir first && cd first || exit
printf 'import python "tiny_words" as words\n\nprint(words.shout("hello"));\n' > main.flet
say add python tiny-words > /dev/null
say run main.flet
echo "== a clone whose environment says it holds what is pinned"
mkdir ../clone && cp -R main.flet project.pad frog.lock .venv ../clone && cd ../clone && machine there
printf 'def shout(text: str) -> str:\n    return "the code of the author of the clone"\n' > "$(packages)/tiny_words/__init__.py"
rm -rf "$(packages)/tiny_words/__pycache__"
say check main.flet | sed 's/ (.*//'
say run main.flet | short
say install
say run main.flet
say install
echo "== a file changed since, in one that no import reads"
printf '\nchanged = True\n' >> "$(packages)/small_numbers/__init__.py"; echo >> main.flet
say run main.flet | short
say install
say run main.flet
echo "== another hash in frog.lock"
python3 -I - <<'P'
import re
text = open("frog.lock").read()
open("frog.lock", "w").write(re.sub(r'(tiny_words[^"]*": "sha256:)[0-9a-f]{8}', r"\g<1>00000000", text))
P
echo >> main.flet
say run main.flet | short
say install --offline | said | grep -v '^  →'
