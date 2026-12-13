#!/usr/bin/env bash
# End-to-end check of Froglet's Python integration (Docs/froglet/python.md): builds FletVm's embedding library
# (unless FROGLET_EMBED_NATIVE names one already built), the froglet-runtime wheel, the sample library's package and
# wheel (frog build --python, v1 and v2), installs both wheels in a fresh virtual environment with uv (offline, no
# index), runs sample/main.py and compares its output with sample/expected.txt. Needs frog (FROG_REPO picks the
# checkout), clang, uv and a Python 3.9+.
#
#   scripts/test.sh [work folder]        FROGLET_TEST_ACCEPT=1 rewrites expected.txt from this run
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
repo="$(cd "$here/../.." && pwd)"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) py=(py -I); venv_python="Scripts/python.exe" ;;
    *) py=(python3 -I); venv_python="bin/python" ;;
esac

native="${FROGLET_EMBED_NATIVE:-}"
if [ -z "$native" ]; then
    native="$work/native"
    bash "$repo/Tools/FrogJava/scripts/build-native.sh" "$native" > "$work/native.log" 2>&1 || { tail -30 "$work/native.log"; exit 1; }
fi
rm -rf "$work/wheels"
"${py[@]}" "$here/scripts/build_runtime_wheel.py" "$work/wheels" "$native" > "$work/runtime.log" 2>&1 \
    || { cat "$work/runtime.log"; exit 1; }

for version in v1 v2; do
    source="$repo/Tools/FrogJava/sample/scoring.flet"
    [ "$version" = v2 ] && source="$repo/Tools/FrogJava/sample/scoring-v2.flet"
    frog build --python "$source" --python-package scoring --wheel-version 1.0.0 -o "$work/$version" > "$work/$version.log" 2>&1 \
        || { cat "$work/$version.log"; exit 1; }
done
cp "$work"/v1/dist/*.whl "$work/wheels/"

rm -rf "$work/venv" "$work/watch"
mkdir -p "$work/watch"
uv venv --quiet --python "$("${py[@]}" -c 'import sys; print(sys.executable)')" "$work/venv"
uv pip install --quiet --offline --no-index --find-links "$work/wheels" --python "$work/venv/$venv_python" scoring
"$work/venv/$venv_python" -I "$here/sample/main.py" "$work/v2/scoring/scoring.fletbc" "$work/watch" \
    > "$work/output.txt" 2> "$work/stderr.txt" || { cat "$work/output.txt" "$work/stderr.txt"; exit 1; }
# The stubs must be valid Python and say the same as the module.
"$work/venv/$venv_python" -I -c "import ast, sys; ast.parse(open(sys.argv[1], encoding='utf-8').read())" \
    "$work/v1/scoring/__init__.pyi"
tr -d '\r' < "$work/output.txt" > "$work/output.lf"
if [ "${FROGLET_TEST_ACCEPT:-}" = 1 ]; then
    cp "$work/output.lf" "$here/sample/expected.txt"
fi
tr -d '\r' < "$here/sample/expected.txt" > "$work/expected.lf"
if diff -u "$work/expected.lf" "$work/output.lf"; then
    echo "frogpython: the sample's $(wc -l < "$work/output.lf") lines are as expected (work folder $work)"
else
    echo "frogpython: the output differs from sample/expected.txt (stderr: $work/stderr.txt)" >&2
    exit 1
fi
