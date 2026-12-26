#!/usr/bin/env bash
# RecurrenceJumps.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/jumps.XXXXXX")
export HOME="$work" USERPROFILE="$work"
python3 -I - "$work" <<'PY'
from pathlib import Path
import sys

root = Path(sys.argv[1])
low, high = -(1 << 63), (1 << 63) - 1
cases = [(k, k, None, op) for k in range(2, 9) for op in ("add", "sub", "reverse")]
cases.extend([(3, 6, 3, "add"), (3, high - 90, 1, "add"),
              (4, 4, high, "sub"), (3, 3, 0, "sub")])
with (root/"jumps.flet").open("w") as code, (root/"expected").open("w") as expected:
    for i, (k, first, fixed, op) in enumerate(cases):
        x, y = (k, 1) if op == "reverse" else (1, k)
        symbol = "+" if op == "add" else "-"
        seed = "n" if fixed is None else str(fixed)
        count = min(390, high - first + 1)
        print(f"""fun series{i}(n: Int): Int {{
    if (n < {first}) {{ return {seed}; }}
    return series{i}(n - {x}) {symbol} series{i}(n - {y});
}}
for (j in 0..{count + 1}) {{
    try {{ print(series{i}({first - 1} + j)); }}
    catch (e: Error) {{ print(e.code); }}
}}""", file=code)
        past = list(range(first-k, first)) if fixed is None else [fixed] * k
        print(past[-1], file=expected)
        failed = False
        for _ in range(count):
            if not failed:
                v = past[-x] + past[-y] if symbol == "+" else past[-x] - past[-y]
                failed = v < low or v > high
                past = past[1:] + [v]
            # Every subsequent call includes the failed term, even if its own
            # mathematical result would fit (e.g. sub of order 3 at 312).
            print("FLET2003" if failed else v, file=expected)
PY
for chunks in 1 4; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$work/jumps.flet" -o "$work/program"
    grep -q '^kdot:' "$work"/.frog/cache/selfhost-rt/work_jumps-*/*.ll
    "$work/program" > "$work/got"
    diff -u "$work/expected" "$work/got"
done
echo "ok   checked recurrence jumps, both subtraction orders, constants, overflow and high ranks"
