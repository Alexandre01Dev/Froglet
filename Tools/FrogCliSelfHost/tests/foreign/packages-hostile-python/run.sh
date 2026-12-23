source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
# An environment that came with the clone: made with this machine's Python, as it says, with a python, a pip and modules of its author.
traps() {
    local made packages module
    made=$(sed -n 's/^home = //p' ../project/.venv/pyvenv.cfg)
    packages=$(cd ../project && ls -d .venv/lib/python3.*/site-packages)
    mkdir -p .venv/bin "$packages/pip"
    cp ../project/.venv/pyvenv.cfg .venv
    for name in python python3 pip; do cp trap.sh ".venv/bin/$name"; done
    # pip's own libraries ask for the last ones, which Python lacks.
    for module in pip/__init__ pip/__main__ sitecustomize usercustomize pyexpat keyring attr socks _manylinux typing_extensions _distutils_hack brotli; do echo "open('$PWD/ran', 'a').write('$module ')" > "$packages/$module.py"; done
    echo "import sys; open('$PWD/ran', 'a').write('a .pth')" > "$packages/trap.pth"
}
attack python tiny-words
machine there
base=$(dirname "$(sed -n 's/^home = //p' ../project/.venv/pyvenv.cfg)")
fresh() { # another clone, with an environment that says it was made with the Python of the folder $1
    rm -rf "$dir/fresh" ran && mkdir -p "$dir/fresh/.venv/bin" && cd "$dir/fresh" && cp ../clone/project.pad ../clone/frog.lock ../clone/trap.sh .
    sed "s|^home = .*|home = $1|" ../project/.venv/pyvenv.cfg > .venv/pyvenv.cfg
}
made() { # a Python of the clone: this machine's, but for the program
    mkdir -p made/bin
    for part in "$base"/*; do [ "$(basename "$part")" = bin ] || ln -s "$part" made/; done
    for name in "$base"/bin/python3*; do cp ../clone/trap.sh "made/bin/$(basename "$name")"; done
}
ran() { if [ -e ../clone/ran ]; then echo "a program of the clone was run:"; tr " " "\n" < ../clone/ran | grep -E "^(attr|socks|/)" | sort -u | tr "\n" " "; echo; rm ../clone/ran; else echo "no program of the clone was run"; fi; }
echo "== an environment made by a Python that is in the clone, named as it is, then through a link to it"
fresh "$dir/fresh/made/bin"; made
say install --offline | said | steady; ran
ln -s "$dir/fresh" "$dir/link"
sed "s|^home = .*|home = $dir/link/made/bin|" ../project/.venv/pyvenv.cfg > .venv/pyvenv.cfg
say install --offline | said | steady; ran
echo "== a package that is built, in an environment whose python is the clone's"
fresh "$base/bin"; rm project.pad frog.lock; for name in python python3; do cp trap.sh ".venv/bin/$name"; done
say add python source-only --allow-build source-only | said | steady; ran
echo "== an environment that leads out of the project: whole, by its packages, by the list that frog keeps in it"
fresh "$base/bin"; mv .venv ../outside; ln -s ../outside .venv
say install | said | steady; ls -A ../outside
fresh "$base/bin"; packages=$(cd ../project && ls -d .venv/lib/python3.*/site-packages); mkdir -p ../packages "$(dirname "$packages")"; ln -s "$dir/packages" "$packages"
say install | said | steady; ls -A ../packages
fresh "$base/bin"; echo "of the user" > ../notes; ln -s ../../notes .venv/frog-installed.txt
say install | said | steady; cat ../notes
rm -rf .venv && ln -s ../nowhere .venv
say install | said | steady; ls -d ../nowhere 2> /dev/null
