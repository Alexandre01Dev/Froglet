#!/usr/bin/env bash
# ReleaseChecks.sh <native frog> <scratch folder>
# Check the release driver's failure paths without rebuilding the compiler.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "$2/verify.XXXXXX")
work=$(cd "$work" && pwd)
driver="$work/Tools/FrogCliSelfHost"
mkdir -p "$driver/tests" "$work/Froglet/Native" "$work/Tools/FletLlvm/runtime" "$work/Tools/FletVm/tests"
cp "$here/../selfcompile.sh" "$driver/"
touch "$work/Froglet/Native/empty.h" "$work/Tools/FletLlvm/runtime/empty.h"
cat > "$driver/assemble.sh" <<'SH'
#!/usr/bin/env bash
mkdir -p "$1"
touch "$1/main.flet"
SH
export OUT="$work/out" FROG="$work/stage" LOG="$work/trace"
cat > "$FROG" <<'SH'
#!/usr/bin/env bash
set -eu
if [ "$1" = --version ]; then echo "native Froglet"; exit 0; fi
test "$FROG_NO_CACHE" = 1
test -z "${FROGLET_MEMORY_QUOTA:-}${FROGLET_FAIL_ALLOC_AT:-}${FROGLET_FAIL_ALLOC_ONE_IN:-}"
mode=$2
while [ "$1" != -o ]; do
    test "$1" != --dev
    shift
done
echo "${0##*/} $mode" >> "$LOG"
if [ "$mode" = --native ]; then
    cp "$0" "$2"
elif [ "$FAULT" = mismatch ] && [ "$0" != "$FROG" ]; then
    echo changed > "$2"
else
    echo unchanged > "$2"
fi
SH
chmod +x "$FROG" "$driver/assemble.sh"
suites=(CountedCalls ListTransfers ListZeroFill PairedProducts RecordTransfers RecordLifetimes LentValues
        CheckedVectorAdds IntegerLoops DivisionGuards PowerRemainders ByteStreams ByteFiles ReverseBytes
        ScalarFieldBorrows IntegerScans RangeLists ListAppendRows SlicePeriods BoundedIndices CarryRanges
        ListExtrema SlotLookups CaughtPeriods StructCalls EnumReturns ScalarCallStatus BoundedRemainders
        Utf8Bytes ByteLookup LocalGraphs GraphRegions GraphCoverage RetainedTrees FieldStores MemoryHost NativeModule BodyChecks UnitCache BuildCache)
for suite in "${suites[@]}"; do
    script="tests/$suite.sh"
    case "$suite" in FieldStores|MemoryHost) script="../FletVm/tests/$suite.sh";; esac
    test -f "$here/../$script"
    cat > "$driver/$script" <<'SH'
set -eu
case "$1" in "$OUT/frog-next"|"$OUT/frog-next.exe") ;; *) exit 1 ;; esac
test "$2" = "$HOME"
test "$HOME" = "$USERPROFILE"
test -z "${FROG_NO_CACHE:-}"
test -z "${FROGLET_MEMORY_QUOTA:-}${FROGLET_FAIL_ALLOC_AT:-}${FROGLET_FAIL_ALLOC_ONE_IN:-}"
name=${0##*/}
echo "$name" >> "$LOG"
if [ "$FAULT" = "$name" ]; then exit 17; fi
SH
done
run() {
    local want=$1 rc=0
    export FAULT=$2
    shift 2
    : > "$LOG"
    bash "$driver/selfcompile.sh" --verify-release "$@" > "$work/log" 2>&1 || rc=$?
    if [ "$rc" != "$want" ]; then cat "$work/log"; exit 1; fi
    if [ "$rc" != 0 ] && grep -q '^release checks passed' "$work/log"; then exit 1; fi
}
run 2 none --dev
test ! -s "$LOG"
run 2 none --runs 0
test ! -s "$LOG"
run 1 mismatch
grep -q 'the bytecode differs' "$work/log"
test "$(wc -l < "$LOG")" -eq 3
run 17 PairedProducts.sh
test "$(tail -1 "$LOG")" = PairedProducts.sh
run 17 ByteStreams.sh
test "$(tail -1 "$LOG")" = ByteStreams.sh
run 17 CarryRanges.sh
test "$(tail -1 "$LOG")" = CarryRanges.sh
run 17 ListExtrema.sh
test "$(tail -1 "$LOG")" = ListExtrema.sh
for suite in SlotLookups CaughtPeriods StructCalls EnumReturns ScalarCallStatus BoundedRemainders Utf8Bytes ByteLookup LocalGraphs GraphRegions GraphCoverage RetainedTrees FieldStores MemoryHost BodyChecks; do
    run 17 "$suite.sh"
    test "$(tail -1 "$LOG")" = "$suite.sh"
done
FROGLET_MEMORY_QUOTA=1 FROGLET_FAIL_ALLOC_AT=1 FROGLET_FAIL_ALLOC_ONE_IN=1 run 0 none
grep -qx 'release checks passed' "$work/log"
printf '%s.sh\n' "${suites[@]}" > "$work/expected"
grep '\.sh$' "$LOG" > "$work/actual"
diff -u "$work/expected" "$work/actual"
echo 'ok   release checks use the new compiler and stop on a mismatch or failing suite'
