#!/usr/bin/env bash
# Validate a separate local build on a cold machine. Never substitute the seed for the candidate.
set -euo pipefail
candidate=${1:?expected native candidate}
: "${NATIVE_BUILD:?missing local build}" "${BUILD_REVISION:?missing build commit}" "${OUT:?}" "${FROG:?}"
[[ "$NATIVE_BUILD" = /* && "$candidate" != "$FROG" && ! "$candidate" -ef "$FROG" ]]
git rev-parse --verify "$BUILD_REVISION^{commit}"
git diff --exit-code "$BUILD_REVISION" -- Tools/FletSelfHost Tools/FletVm Tools/FletLlvm Tools/FletJvm \
    Tools/FrogCliSelfHost/src Tools/FrogCliSelfHost/assemble.sh Tools/Ccmel/src Froglet/Native ThirdParty/mimalloc scripts/build-vm.sh
[[ $("$candidate" --version) = *"native Froglet"* ]]
bash Tools/FrogCliSelfHost/assemble.sh "$OUT/src"
diff -qr "$NATIVE_BUILD/src" "$OUT/src"
export FROG_NO_CACHE=1
"$FROG" build --bytecode --entry main -o "$OUT/stage-a.fletbc" "$OUT/src/main.flet"
"$candidate" build --bytecode --entry main -o "$OUT/stage-b.fletbc" "$OUT/src/main.flet"
test -s "$OUT/stage-a.fletbc"
shasum -a 256 "$OUT"/stage-*.fletbc
cmp "$OUT/stage-a.fletbc" "$OUT/stage-b.fletbc"
echo 'Fixed point across the two compilers on the assembled tree.'
