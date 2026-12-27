#!/usr/bin/env bash
# PairedProducts.sh <native frog> <scratch folder> | --source
# The unit build keeps the original calls. Compare all three lists, including
# the intermediate results, untouched suffixes and partial writes on failure.
set -euo pipefail

source_program() {
python3 -I - <<'PY'
print('''include std.math as math;
Int calls = 0;
fun fee(u: Int, v: Int): Float { return 1.5 / Float(3 * u + v + 2); }
fun fixed(u: Int, v: Int): Float { return 1.0 / 1.0; }
fun axis(u: Int, v: Int): Float { return 1.0 / Float(v + 1); }
fun scaled(u: Int, v: Int): Float { return Float(u + v + 1) / 0.5; }
fun ignored(u: Int, v: Int): Float { Float unused = 1.0 / Float(u + v + 1); return 0.5; }
fun zeroed(u: Int, v: Int): Float { return 1.0 / Float(u * 0 + v * 0 + 1); }
fun row(u: Int, v: Int): Float { Int r = u + 2; return 1.5 / Float(r); }
fun colzero(u: Int, v: Int): Float { return 1.0 / Float(u * 0 + v + 1); }
fun onlyzero(u: Int, v: Int): Float { return Float(u * 0) / Float(v + 1); }
fun middle(u: Int, v: Int): Float { return 1.0 / Float(u + v + 1); }
fun output(u: Int, v: Int): Float { return 1.0 / Float(u + v + 1); }
fun pole(u: Int, v: Int): Float { return 1.0 / Float(u + v); }
fun large(u: Int, v: Int): Float { return 1.0 / Float((u + 1) * 4611686018427387904 + v); }
fun counted(u: Int, v: Int): Float { calls += 1; return 1.0 / Float(u + v + 1); }
''')
for k in ('fee', 'pole', 'large', 'counted', 'fixed', 'axis', 'scaled', 'ignored', 'zeroed', 'row', 'colzero', 'onlyzero', 'middle', 'output'):
    for role, indices in [('forward', 'a, b'), ('back', 'b, a')]:
        print(f'''fun {role}{k}(n: Int, x: List<Float>, y: List<Float>): Void {{
    Int a = 0;
    while (a < n) {{
        Float sum = 0.0;
        Int b = 0;
        while (b < n) {{
            sum += {k}({indices}) * x[b];
            b += 1;
        }}
        y[a] = sum;
        a += 1;
    }}
}}''')
    print(f'''fun use{k}(n: Int, x: List<Float>, y: List<Float>, z: List<Float>): Void {{
    forward{k}(n, x, y);
    back{k}(n, y, z);
}}''')
# Writing either watched list must invalidate the iterator after its first turn.
for k, watched in [('middle', 'y'), ('output', 'z')]:
    print(f'''fun observe{k}(n: Int) {{
    List<Float> x = [];
    List<Float> y = [];
    List<Float> z = [];
    x.resize(n, 0.75);
    y.resize(n, -1.0);
    z.resize(n, -2.0);
    List<Float> seen = {watched};
    Int count = 0;
    try {{
        for (v in seen) {{
            if (count == 0) {{ use{k}(n, x, y, z); }}
            count += 1;
        }}
    }} catch (e: Error) {{ print(e.code, count); }}
}}''')
print('''
fun twice(n: Int, x: List<Float>, y: List<Float>, z: List<Float>): Void {
    forwardfee(n, x, y);
    forwardfee(n, y, z);
}
fun show(xs: List<Float>) {
    Int i = 0;
    while (i < xs.length) {
        Float v = xs[i];
        if (v == 0.0) { print(math.atan2(v, -1.0)); }
        else if (math.isFinite(v)) { print(v.toFixed(20)); }
        else { print(v); }
        i += 1;
    }
}
fun sample(n: Int, mode: Int) {
    List<Float> x = [];
    List<Float> y = [];
    List<Float> z = [];
    Int capacity = if (n > 67) n + 4 else 71;
    x.resize(capacity, -0.0);
    y.resize(capacity, 2.0);
    z.resize(capacity, -7.0);
    if (mode != 8) {
        x[0] = 9007199254740992.0;
        x[1] = 1.0;
        x[2] = -18014398509481984.0;
        x[37] = 0.75;
    }
    if (mode == 1 || mode == 22) { y = x; }
    if (mode == 2 || mode == 23) { z = x; }
    if (mode == 3 || mode == 24) { z = y; }
    if (mode == 4) { x.resize(60, 0.0); }
    if (mode == 5) { y.resize(60, 0.0); }
    if (mode == 6) { z.resize(60, 0.0); }
    if (mode == 7) { x[9] = math.sqrt(-1.0); }
    if (mode == 9) { x[5] = math.pow(2.0, 512.0); }
    try {
        if (mode == 10) { usepole(n, x, y, z); }
        else if (mode == 11) { uselarge(n, x, y, z); }
        else if (mode == 12) { usecounted(n, x, y, z); }
        else if (mode == 13) { twice(n, x, y, z); }
        else if (mode == 14) { usefixed(n, x, y, z); }
        else if (mode == 15) { useaxis(n, x, y, z); }
        else if (mode == 16) { usescaled(n, x, y, z); }
        else if (mode == 17) { useignored(n, x, y, z); }
        else if (mode == 18) { usezeroed(n, x, y, z); }
        else if (mode == 19 || mode == 22) { userow(n, x, y, z); }
        else if (mode == 20 || mode == 23) { usecolzero(n, x, y, z); }
        else if (mode == 21) { useonlyzero(n, x, y, z); }
        else if (mode == 24) { usefixed(n, x, y, z); }
        else { usefee(n, x, y, z); }
    } catch (e: Error) { print(e.code); }
    show(x);
    show(y);
    show(z);
}
fun main(): Int {
    for (n in [-1, 0, 1, 63, 64, 67]) { sample(n, 0); }
    for (mode in 1..25) { sample(67, mode); }
    for (n in [63, 64, 65]) { sample(n, 14); sample(n, 15); sample(n, 19); }
    for (n in [255, 256, 257]) { sample(n, 15); }
    for (n in [383, 384, 385]) { sample(n, 14); }
    observemiddle(67);
    observeoutput(67);
    print(calls);
    return 0;
}''')
PY
}

if [[ ${1:-} == --source ]]; then source_program; exit 0; fi
frog=$1
work=$(mktemp -d "$2/paired.XXXXXX")
export HOME="$work" USERPROFILE="$work" TMPDIR="$work" NO_COLOR=1
source_program > "$work/paired.flet"
for chunks in 1 128; do
    "$frog" build --native --release --no-cache --entry main --chunks "$chunks" "$work/paired.flet" -o "$work/probe"
    "$work/probe" > "$work/out-$chunks"
done
cmp "$work/out-1" "$work/out-128"
# 39 small samples, three shortened lists, six large samples, five
# expected arithmetic/index errors, two iterator errors and the call count.
test "$(wc -l < "$work/out-128")" -eq $((39*3*71 - 3*11 + 9*(260+388) + 5+2+1))
grep -qx '8978' "$work/out-128"
test "$(grep -cx 'FLET2501' "$work/out-128")" = 3
test "$(grep -cx 'FLET2002' "$work/out-128")" = 1
test "$(grep -cx 'FLET2003' "$work/out-128")" = 1
test "$(grep -cx 'FLET2504 1' "$work/out-128")" = 2
if [[ $(uname -sm) == 'Darwin arm64' ]]; then
    ir=("$work"/.frog/cache/selfhost-rt/work_paired-*/module.ll)
    # Two formulas vary with both indices. Four yield constants, one
    # depends on the row only, and two on the column only.
    test "$(grep -c '^pair.dot:$' "${ir[@]}")" = 2
    test "$(grep -c '^forward.dot:$' "${ir[@]}")" = 7
    test "$(grep -Fc '%forward.i = phi i64 [0, %forward.dot]' "${ir[@]}")" = 6
    test "$(grep -Fc '%back.i = phi i64 [0, %back.dot]' "${ir[@]}")" = 5
    test "$(grep -Fc '%span = sub i64 %p0.0, 64' "${ir[@]}")" = 9
    grep -q '^pair.original:$' "${ir[@]}"
fi
echo 'ok   paired products: ordering, transpose, aliases, boundaries, non-finite values and effects'
