#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/ParallelSurface.sh <self-hosted frog> [work folder]
# Check both copies against the package, even when frog itself still embeds the previous version.
set -euo pipefail
frog=${1:?usage: ParallelSurface.sh <self-hosted frog> [work folder]}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=${2:-$(mktemp -d "${TMPDIR:-/tmp}/parallel-surface.XXXXXX")}
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="${FROG_REPO_ROOT:-$root}"
export FROG_JOBS="${FROG_JOBS:-4}"

source="$root/Bundled/std.parallel/parallel.flet"
table="$root/Tools/Ccmel/host-surface.txt"
embedded="$root/Tools/FrogCliSelfHost/src/Cli/DefaultHostSurface.flet"

# Each tab starts a new source line. The final empty field preserves the last newline.
check_source() {
    awk -F '\t' '$1 == "generatedSource" && $2 == "std.parallel" {
        for (i = 3; i <= NF; i++) {
            sub(/\\r$/, "", $i)
            gsub(/\\\\/, "\\", $i)
            printf "%s%s", $i, (i == NF ? "" : "\n")
        }
    }' "$1" > "$work/decoded.flet"
    diff -u <(tr -d '\r' < "$source") "$work/decoded.flet" || {
        echo "std.parallel in $1 differs from $source" >&2
        exit 1
    }
}
check_source "$table"
cat "$embedded" > "$work/export.flet"
echo 'print(defaultHostSurfaceText());' >> "$work/export.flet"
"$frog" run "$work/export.flet" > "$work/surface.txt"
check_source "$work/surface.txt"
echo "std.parallel matches its source in both host surfaces"

cat > "$work/parallel.flet" <<'FLET'
include std.parallel as parallel;

fun square(n: Int): Int { return n * n; }

fun positive(n: Int): Int {
    if (n < 0) { throw Error("Negative", str(n)); }
    return n;
}

fun main() {
    const workers = parallel.pool(2);
    // Both maps refill a worker's inbox and finish with a short chunk.
    List<Int> xs = [8, 3, 5, 1, 4, 9, 2];
    print("blocking", parallel.mapBlocking(xs, square, on: workers, chunk: 2, sequential: false));
    print("async", await parallel.map(xs, square, on: workers, chunk: 3, sequential: false));
    List<Int> done = parallel.mapBlocking(xs, square, on: workers, order: parallel.Order.Completion,
        chunk: 2, sequential: false);
    done.sort();
    print("completion", done);
    print("range", parallel.rangeBlocking(8, square, from: 3, on: workers, chunk: 2, sequential: false));

    // The outer call holds the pool, so the inner map must use its original items locally.
    print("nested", parallel.mapBlocking([2, 4, 6], fun(n: Int): Int {
        var pair = parallel.mapBlocking([n, n + 1], square, on: workers, sequential: false);
        return pair[0] + pair[1];
    }, on: workers, chunk: 1, sequential: false));

    try {
        var failed = parallel.mapBlocking([1, -2, -3, 4], positive, on: workers, chunk: 2, sequential: false);
    } catch (e) {
        print("first error", e.code, e.message);
    }
    const token = parallel.cancelToken();
    parallel.cancel(token);
    try {
        var cancelled = parallel.mapBlocking(xs, square, on: workers, cancel: token, chunk: 2, sequential: false);
    } catch (e) {
        print("cancel", e.code);
    }

    // A mutable value in the last chunk must fail the probe before the first item runs.
    const seen = WorkerChannel<Int>();
    List<Any> mixed = [1, 2, 3, [4]];
    try {
        print("local", parallel.mapBlocking(mixed, fun(value: Any): Int {
            var put = seen.trySend(1);
            return if (value is Int) value else 0;
        }, on: workers, chunk: 1, sequential: false));
    } catch (e) {
        print("crossing", e.code);
    }
    print("seen", seen.size());
    print("reuse", parallel.mapBlocking([11, 12, 13], square, on: workers, chunk: 1, sequential: false));
    parallel.shutdown(workers);
}
main().detach();
FLET

for threads in 2 1; do
    FROGLET_THREADS=$threads "$frog" run --surface "$work/surface.txt" "$work/parallel.flet" > "$work/actual"
    if [ "$threads" = 2 ]; then
        probe="crossing FLET2040
seen 0"
    else
        probe="local [1, 2, 3, 0]
seen 4"
    fi
    diff -u - "$work/actual" <<EXPECTED
blocking [64, 9, 25, 1, 16, 81, 4]
async [64, 9, 25, 1, 16, 81, 4]
completion [1, 4, 9, 16, 25, 64, 81]
range [9, 16, 25, 36, 49]
nested [13, 41, 85]
first error Negative -2
cancel Cancelled
$probe
reuse [121, 144, 169]
EXPECTED
    echo "std.parallel passed with FROGLET_THREADS=$threads"
done
