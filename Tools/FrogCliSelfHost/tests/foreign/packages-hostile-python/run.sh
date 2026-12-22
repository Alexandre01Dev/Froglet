source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
# An environment that came with the clone: made with this machine's Python, as it says, with a python, a pip and modules of its author.
traps() {
    local made packages module
    made=$(sed -n 's/^home = //p' ../project/.venv/pyvenv.cfg)
    packages=$(cd ../project && ls -d .venv/lib/python3.*/site-packages)
    mkdir -p .venv/bin "$packages/pip"
    cp ../project/.venv/pyvenv.cfg .venv
    for name in python python3 pip; do cp trap.sh ".venv/bin/$name"; done
    for module in pip/__init__ pip/__main__ sitecustomize usercustomize pyexpat keyring; do echo "open('$PWD/ran', 'a').write('$module')" > "$packages/$module.py"; done
    echo "import sys; open('$PWD/ran', 'a').write('a .pth')" > "$packages/trap.pth"
}
attack python tiny-words
echo "== an environment made by a Python that is in the clone"
machine there
base=$(dirname "$(sed -n 's/^home = //p' ../project/.venv/pyvenv.cfg)")
rm -rf .venv && mkdir -p .venv/bin made/bin
for part in "$base"/*; do [ "$(basename "$part")" = bin ] || ln -s "$part" made/; done
for name in "$base"/bin/python3*; do cp trap.sh "made/bin/$(basename "$name")"; done
sed "s|^home = .*|home = $PWD/made/bin|" ../project/.venv/pyvenv.cfg > .venv/pyvenv.cfg
say install --offline | said | steady
