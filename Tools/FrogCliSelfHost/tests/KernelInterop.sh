#!/usr/bin/env bash
# KernelInterop.sh <self-hosted frog> <scratch folder> (Rust, Node and Java 8+)
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/interop.XXXXXX")
cp "$root"/Examples/modular/kernel-interop/* "$work/"
cd "$work"
export FROG_NO_CACHE=1
web() {
    "$frog" build --target web sample.label -o web
    [[ $(node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$PWD/web/labels.js") == "$1" ]]
}
[[ $("$frog" run sample.label) == "Rust: 2a" ]]
echo "ok   native operation uses Rust"
mv labels.rs unused.rs
web "TypeScript: 42"
echo "ok   web uses TypeScript without Rust"
mv browser.ts unused.ts
"$frog" build --target jvm --java-release 8 sample.label -o labels.jar
[[ $("${JAVA:-java}" -jar labels.jar) == "Java: 2a" ]]
echo "ok   JVM uses java.lang.Long without TypeScript or Rust"
"$frog" doc label.fgram --json -o page.json
python3 - <<'PY'
import json
with open("page.json") as f:
    library, = json.load(f)["libraries"]
assert library["file"] == "services.flet"
functions = library["functions"]
assert len(functions) == 4
assert {fn["signature"] for fn in functions} == {"format(id: Int): String"}
assert sorted(len(fn["declaredAvailability"]) for fn in functions) == [1, 3, 5, 9]
PY
echo "ok   inspection reads four variants without their dependencies"
if "$frog" check --target web --no-fix sample.label > error.log 2>&1; then exit 1; fi
grep -F browser error.log
sed -e '/^import webService/d' -e '/^@target(web)/,$d' \
    "$root/Examples/modular/kernel-interop/services.flet" > services.flet
web "portable: 42"
echo "ok   a broken variant fails and an absent variant uses the portable body"
