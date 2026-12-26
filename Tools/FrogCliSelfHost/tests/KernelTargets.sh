#!/usr/bin/env bash
# KernelTargets.sh <self-hosted frog> <scratch folder> (requires Node and Java 8+)
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/targets.XXXXXX")
cp "$root"/Examples/modular/kernel-targets/* "$work/"
cd "$work"
export FROG_NO_CACHE=1
[[ $("$frog" run example.notice) == "console: 42" ]]
"$frog" build --target web example.notice -o web
[[ $(node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$PWD/web/messenger.js") == "browser: 42" ]]
"$frog" build --target jvm --java-release 8 example.notice -o messenger.jar
[[ $("${JAVA:-java}" -jar messenger.jar) == "JVM: 42" ]]
echo "ok   same grammar and source, portable fallback, web and JVM variants"
sed 's/^export fun message.*console:.*/export abstract fun message(id: Int): String;/' \
    "$root/Examples/modular/kernel-targets/channels.flet" > channels.flet
if "$frog" check --no-fix example.notice > diagnostic 2>&1; then exit 1; fi
grep -F "FLET4122: 'message' has no implementation" diagnostic
echo "ok   a missing native implementation names the operation"
