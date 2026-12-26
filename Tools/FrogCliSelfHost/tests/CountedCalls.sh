#!/usr/bin/env bash
# CountedCalls.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/counted.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/counted.flet" <<'FLET'
Int ticks = 0;
fun weighted(n: Int): Int {
    Int sum = 7;
    Int i = 0;
    while (i < n) { sum += i * (i % 7); i += 1; }
    return sum;
}
fun last(n: Int): Int {
    Int sum = 7;
    Int i = n - 1;
    while (i < n) { sum += i * (i % 7); i += 1; }
    return sum;
}
fun step(n: Int): Int {
    Int i = 0;
    Int sum = 0;
    while (i < n) { sum += i; i += 10; }
    return sum;
}
fun early(n: Int): Int {
    Int i = 0;
    Int sum = 0;
    while (i < n) {
        if (i == 2) { return sum; }
        sum += i;
        i += 1;
    }
    return sum;
}
fun observed(n: Int): Int {
    Int i = 0;
    Int sum = 0;
    while (i < n) { sum += ticks; i += 1; }
    ticks += 1;
    return sum;
}
fun checked(n: Int): Int {
    Int i = 0;
    Int sum = 0;
    while (i < n) { sum += i; i += 1; }
    return sum / (n - 66);
}
fun run(n: Int, span: Int): Int {
    Int sum = 0;
    for (j in 0..11) { sum += weighted(n + j % span); }
    return sum;
}
fun fail(n: Int, span: Int): Int {
    Int sum = 0;
    for (j in 0..11) {
        Int group = j / 3;
        sum += checked(n + group % span);
    }
    return sum;
}
fun tail(n: Int): Int {
    Int sum = 0;
    for (j in 0..11) { sum += last(n); }
    return sum;
}
fun exits(n: Int): Int {
    Int sum = 0;
    for (j in 0..11) { sum += early(n); }
    return sum;
}
fun strides(n: Int): Int {
    Int sum = 0;
    for (j in 0..11) { sum += step(n); }
    return sum;
}
fun writes(n: Int): Int {
    Int sum = 0;
    for (j in 0..11) { sum += observed(n); }
    return sum;
}
for (n in [-5, 0, 1, 4, 31, 32, 33, 63, 64, 65, 112, 4097]) {
    for (span in [-3, 0, 1, 2, 3, 4, 97]) {
        try { print(run(n, span)); } catch (e: Error) { print(e.code); }
    }
}
print(tail(103) + exits(103) + strides(103) + writes(103));
print(ticks);
try { print(fail(64, 3)); } catch (e: Error) { print(e.code); }
print(fail(64, 2));
Int size = 1024;
Int total = 0;
for (k in 0..12) { total += weighted(size + k % 3); }
print(total);
FLET
python3 -I - > "$d/want" <<'PY'
def weighted(n):
    return 7 + sum(i * (i % 7) for i in range(n))
for n in [-5, 0, 1, 4, 31, 32, 33, 63, 64, 65, 112, 4097]:
    for span in [-3, 0, 1, 2, 3, 4, 97]:
        print(sum(weighted(n + j % abs(span)) for j in range(11)) if span else 'FLET2002')
print(11 * (7 + 102 * (102 % 7) + 1 + sum(range(0, 103, 10))) + 103 * sum(range(11)))
print(11)
print('FLET2002')
print(-1008 * 6 - 2080 * 5)
print(sum(weighted(1024 + k % 3) for k in range(12)))
PY
# Two successful groups before a new argument raises at the original division.
sed '/^for (n in /,$d' "$d/counted.flet" > "$d/divide.flet"
echo 'print(fail(64, 3));' >> "$d/divide.flet"
line=$(grep -n 'return sum /' "$d/divide.flet" | cut -d: -f1)
for chunks in 128 1; do
    for check in 0 1; do
        export FROG_CHECK_KINDS=$check
        "$frog" build --native --release --no-cache --chunks "$chunks" "$d/counted.flet" -o "$d/prog"
        "$d/prog" > "$d/got"
        diff -u "$d/want" "$d/got"
        if [ "$chunks" = 128 ] && [[ $(uname -s) = Darwin || $(uname -s) = Linux ]]; then
            ir=("$d"/.frog/cache/selfhost-rt/work_counted-*/module.ll)
            if [ "$check" = 0 ]; then
                [ "$(grep -c '^reuse_' "${ir[@]}")" = 3 ]
                [ "$(grep -c '^ordinary:' "${ir[@]}")" = 2 ]
            else
                if grep -q '^reuse_' "${ir[@]}"; then exit 1; fi
            fi
        fi
        rc=0
        "$frog" run --release --no-cache --chunks "$chunks" "$d/divide.flet" > "$d/err" 2>&1 || rc=$?
        [ "$rc" = 2 ]
        grep -q 'FLET2002' "$d/err"
        grep -q "divide.flet:$line:" "$d/err"
    done
done
echo "ok   counted calls, invariant inputs, short loops, effects and caught arithmetic failures"
