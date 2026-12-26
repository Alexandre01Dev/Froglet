#!/usr/bin/env bash
# FROG=/path/to/frog bash Tools/FletSelfHost/tests/kernel_extension.sh [scratch parent]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
example="$here/../../../Examples/modular/kernel-extension"
frog=${FROG:?set FROG to a built frog}
work=$(mktemp -d "${1:-${TMPDIR:-/tmp}}/kernel-extension.XXXXXX")
work=$(cd "$work" && pwd -P)
export TMPDIR="$work" FROG_NO_CACHE=1
cp "$example"/*.{fgram,flet,pad,json,calc} "$work/"
source_file="$work/totals.calc"
kernel="$work/extend.flet"
grammar="$work/calc.fgram"
pad="$work/project.pad"
count=0

refuse() {
    local reason=$1
    shift
    local file=$source_file
    if [[ $1 == doc ]]; then file=$grammar; fi
    if "$frog" "$@" "$file" > "$work/diagnostic" 2>&1; then
        echo "Unexpected success: $* (expected $reason)" >&2
        exit 1
    fi
    if ! grep -Fq "$reason" "$work/diagnostic"; then
        echo "Expected $reason from $*" >&2
        cat "$work/diagnostic" >&2
        exit 1
    fi
    count=$((count + 1))
}

body() {
    printf 'export fun extend(language: String, version: String): String {\n    %s\n}\n' "$1" > "$kernel"
}

run() {
    local expected=$1 actual
    "$frog" build --target web "$source_file" -o "$work/web"
    actual=$(node "$here/shortcuts_web.mjs" "$work/web/totals.js")
    [[ $actual == "$expected" ]] || { echo "Expected $expected, got $actual" >&2; exit 1; }
    echo "ok   combine 6 7 -> $actual"
}

# Changing the version, then just the extension, must change what runs.
"$frog" lower "$source_file" | grep -F '6 * 7'
run 42
sed 's/2\.0\.0/1.0.0/' "$example/calc.fgram" > "$grammar"
run 13
body 'return "combine=product";'
run 42
cp "$example/calc.fgram" "$grammar"

python3 -B "$here/../../FrogCliSelfHost/tests/kernel_lsp.py" "$frog" "$work"

# Even a missing module is not looked up without an explicit grant.
sed 's/extend.flet/missing.flet/' "$example/calc.fgram" > "$grammar"
sed '/features/d' "$example/project.pad" > "$pad"
refuse FLET1750 lower
refuse FLET1750 check --no-fix
PYTHONPATH="$here/../../FrogCliSelfHost/tests" python3 -B - "$frog" "$work" <<'PY'
import sys
from pathlib import Path
from lsp_client import Program

frog, work = sys.argv[1:]
files = {name: (Path(work) / name).read_text() for name in
         ("project.pad", "froglet-package.json", "calc.fgram", "totals.calc")}
project = Program(frog, work, "ungranted", files)
try:
    for name in ("calc.fgram", "totals.calc"):
        notes = project.client.diagnostics(project.uri(name), project.open(name), 10)
        assert notes and len(notes) == 1 and "FLET1750" in notes[0]["message"], notes
    assert "lowering-code" in project.hover("calc.fgram", "kernel", delta=1)
    print("ok   opening grammar and source in frog lsp without permission")
finally:
    project.client.stop()
PY
sed 's/lowering-code/declarative/' "$example/project.pad" > "$pad"
refuse FLET1750 lower
sed 's/calc.kernel/other.kernel/' "$example/project.pad" > "$pad"
refuse FLET1750 lower
sed 's/\[lowering-code\]/[lowering-code], calc.kernel = [declarative]/' "$example/project.pad" > "$pad"
refuse FLET1750 lower
cp "$example/project.pad" "$pad"
refuse "no 'missing.flet'" lower
sed 's/extend.flet/extend.flet" kernel = "again.flet/' "$example/calc.fgram" > "$grammar"
refuse "only one kernel" lower
sed 's|extend.flet|../extend.flet|' "$example/calc.fgram" > "$grammar"
refuse "beside the grammar" lower
cp "$example/calc.fgram" "$work/base.fgram"
printf 'language calc { forms = module }\nextends "base.fgram"\n' > "$grammar"
refuse "cannot be inherited" lower
cp "$example/calc.fgram" "$grammar"
refuse FLET1750 doc --json

for prefix in 'include std.fs as fs;' 'include std.http as http;' 'extern "m" fun cos(x: Float): Float' \
              'include "missing.flet" as code;' 'print("initializer");'; do
    printf '%s\n' "$prefix" > "$kernel"
    cat "$example/extend.flet" >> "$kernel"
    refuse "no imports, externs or initializers" lower
done
body 'if (language == "other") { now(); }
    return "combine=sum";'
refuse "CallNative" lower
body 'return language.toLower();'
refuse "not allowed in a kernel" lower
body 'return extend(language, version);'
refuse "CallFlet" lower
body 'return language + version;'
refuse "not allowed in a kernel" lower
body 'List<String> values = [language, version];
    return "combine=sum";'
refuse "CreateList" lower
sed 's/export fun/fun/' "$example/extend.flet" > "$kernel"
refuse "expected only export fun extend" lower
body 'while (true) {}
    return "combine=sum";'
refuse "4096 instructions (FLET5001)" lower
# Even a project that grants execution must not run a kernel for documentation.
refuse FLET1750 doc
refuse FLET1750 doc --json
body "if (language == \"$(printf '%0600d' 0)\") { return \"$(printf '%0600d' 1)\"; }
    return \"combine=sum\";"
refuse "FLET5002: kernel memory budget" lower
body "return \"$(printf '%04100d' 0)\";"
refuse "FLET5002: kernel source" lower
body "$(printf 'true;\n%.0s' {1..130})"
refuse "FLET5002: kernel source exceeds 256 tokens" lower
body "$(printf 'String value%s = language;\n' {1..16})
    return \"combine=sum\";"
refuse "FLET5002: kernel memory budget" lower

for text in "core.add=sum" "combine=other.sum" "combine=sum=product" "combine=sum;print()" ""; do
    body "return \"$text\";"
    refuse "two unqualified names" lower
done
body 'return "sum=product";'
refuse "cannot replace 'calc.sum'" lower
body 'return "combine=missing";'
refuse "unknown local operation 'calc.missing'" lower
body 'return "combine=sum";'
sed 's/calc.combine(core.number(left), core.number(right))/calc.combine(core.number(left))/' "$example/calc.fgram" > "$grammar"
refuse "'right' is not given" lower
sed 's/core.add(left, right)/calc.combine(left, right)/' "$example/calc.fgram" > "$grammar"
refuse "made of each other" lower

# A second project language can define the kernel. Its generated code is subject
# to the same checks as a handwritten extension, even for an unused branch.
sed 's/extend.flet/extend.policy/' "$example/calc.fgram" > "$grammar"
cp "$example/extend.policy" "$work/"
refuse "map 'extend.policy'" lower
sed 's/languages {/languages { policy = "policy.fgram",/' "$example/project.pad" > "$pad"
run 42
echo 'combine = sum' > "$work/extend.policy"
run 13
refuse FLET1750 doc --json
sed 's/policy.fgram/calc.fgram/' "$pad" > "$work/loop"
cp "$work/loop" "$pad"
echo 'combine 6 7' > "$work/extend.policy"
refuse 'kernel cycle: calc.fgram -> extend.policy -> calc.fgram' lower
echo 'combine = sum' > "$work/extend.policy"
sed 's/languages {/languages { "extend.policy" = "policy.fgram",/' "$example/project.pad" > "$pad"
run 13
sed 's/start = File/start = File kernel = "extend.policy"/' "$example/policy.fgram" > "$work/policy.fgram"
refuse 'cannot request a kernel' lower
sed 's/ return / now(); return /' "$example/policy.fgram" > "$work/policy.fgram"
refuse 'CallNative' lower
sed 's/export fun/include std.fs as fs; export fun/' "$example/policy.fgram" > "$work/policy.fgram"
refuse 'no imports' lower
cp "$example/policy.fgram" "$work/policy.fgram"
echo 'include "missing.fgram"' >> "$work/policy.fgram"
refuse 'cannot include files' lower
sed 's/extend.flet/secrets.env/' "$example/calc.fgram" > "$grammar"
refuse 'beside the grammar' lower
echo "ok   $count refusals"
