#!/usr/bin/env bash
# Tests capture_screen.sh on the starters interface/counter and interface/themed-forms, and its two refusals.
#
#   test_capture_screen.sh [--frog "<command>"] [--browser <path>]
#
# --frog must be a frog with MOSS (a release); it defaults to "frog". It checks: the file names, twice the same; each
# PNG not empty and of the form's pixel width; a click changes the picture; dark differs from light; exit 2 and its
# sentence with a frog that answers FLET1280; exit 3 when no browser can be found. Prints "ok <check>" or
# "FAIL <check>: <why>", then a count, and exits with the number of failures.
set -u

frog_command="frog"
browser_args=()
while [ $# -gt 0 ]; do
    case "$1" in
        --frog) frog_command="${2:?--frog needs a command}"; shift 2 ;;
        --browser) browser_args=(--browser "${2:?--browser needs a path}"); shift 2 ;;
        -h|--help) sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "test_capture_screen.sh: unknown argument $1" >&2; exit 64 ;;
    esac
done

here="$(cd "$(dirname "$0")" && pwd)"
script="$here/capture_screen.sh"
starters="$(cd "$here/../starters/interface" && pwd)"
tmp="$(mktemp -d "${TMPDIR:-/tmp}/test-capture.XXXXXX")"
trap 'rm -rf "$tmp"' EXIT

checks=0
failures=0
ok() { checks=$((checks + 1)); echo "ok $1"; }
fail() { checks=$((checks + 1)); failures=$((failures + 1)); echo "FAIL $1: $2"; }

# The width of a PNG, from its IHDR chunk (bytes 16 to 19, big-endian).
png_width() {
    od -An -tu1 -j16 -N4 "$1" | awk '{ print $1 * 16777216 + $2 * 65536 + $3 * 256 + $4 }'
}
png_signature() {
    [ "$(od -An -tx1 -N8 "$1" | tr -d ' \n')" = "89504e470d0a1a0a" ]
}

# Checks one capture: the names printed and on disk, then each file's signature, size and width.
check_files() { # <check name> <out dir> <log> <expected names, space separated>
    local name="$1" dir="$2" log="$3" expected="$4" got file base width want
    got="$(cd "$dir" && ls -1 *.png 2>/dev/null | sort | tr '\n' ' ' | sed 's/ $//')"
    expected="$(printf '%s\n' $expected | sort | tr '\n' ' ' | sed 's/ $//')"
    if [ "$got" = "$expected" ]; then ok "$name: names ($got)"
    else fail "$name: names" "expected '$expected', got '$got'"; return; fi
    if [ "$(wc -l < "$log")" -eq "$(printf '%s\n' $expected | wc -l)" ]; then ok "$name: one line printed per image"
    else fail "$name: one line printed per image" "$(wc -l < "$log") lines for $(printf '%s\n' $expected | wc -l) images"; fi
    for file in "$dir"/*.png; do
        base="$(basename "$file")"
        case "$base" in
            mobile-*) want=390 ;;
            tablet-*) want=820 ;;
            *) want=1280 ;;
        esac
        width="$(png_width "$file")"
        if ! png_signature "$file"; then fail "$name: $base" "not a PNG file"
        elif [ "$(wc -c < "$file")" -lt 2000 ]; then fail "$name: $base" "only $(wc -c < "$file") bytes: a blank page?"
        elif [ "$width" != "$want" ]; then fail "$name: $base" "width $width, expected $want"
        else ok "$name: $base ($(wc -c < "$file") bytes, ${width} px wide)"; fi
    done
}

# 1. The counter, with two clicks, twice.
printf '%s\n' '[{"click": "#more", "name": "one"}, {"click": "#more", "name": "two"}]' > "$tmp/actions.json"
counter_names="mobile-light.png mobile-light-01-one.png mobile-light-02-two.png desktop-light.png desktop-light-01-one.png desktop-light-02-two.png"
for run in 1 2; do
    bash "$script" --frog "$frog_command" "${browser_args[@]}" "$starters/counter" "$tmp/counter-$run" "$tmp/actions.json" \
        > "$tmp/counter-$run.log" 2> "$tmp/counter-$run.err"
    status=$?
    if [ $status -eq 0 ]; then
        ok "counter run $run: exit 0"
        check_files "counter run $run" "$tmp/counter-$run" "$tmp/counter-$run.log" "$counter_names"
    else
        fail "counter run $run: exit 0" "exit $status: $(head -n 3 "$tmp/counter-$run.err" | tr '\n' ' ')"
    fi
done
if [ -f "$tmp/counter-1/desktop-light.png" ] && [ -f "$tmp/counter-1/desktop-light-02-two.png" ]; then
    if cmp -s "$tmp/counter-1/desktop-light.png" "$tmp/counter-1/desktop-light-02-two.png"; then
        fail "counter: a click changes the picture" "the picture after two clicks is the first one"
    else ok "counter: a click changes the picture"; fi
fi

# 2. A themed project with a phone form: four pictures, dark differs from light.
bash "$script" --frog "$frog_command" "${browser_args[@]}" "$starters/themed-forms" "$tmp/themed" \
    > "$tmp/themed.log" 2> "$tmp/themed.err"
status=$?
if [ $status -eq 0 ]; then
    ok "themed-forms: exit 0"
    check_files "themed-forms" "$tmp/themed" "$tmp/themed.log" \
        "mobile-light.png mobile-dark.png desktop-light.png desktop-dark.png"
    if [ -f "$tmp/themed/mobile-dark.png" ] && ! cmp -s "$tmp/themed/mobile-light.png" "$tmp/themed/mobile-dark.png"; then
        ok "themed-forms: dark differs from light"
    else fail "themed-forms: dark differs from light" "the same picture, or missing"; fi
else
    fail "themed-forms: exit 0" "exit $status: $(head -n 3 "$tmp/themed.err" | tr '\n' ' ')"
fi

# 3. A frog without MOSS: exit 2 and the sentence.
cat > "$tmp/frog-without-moss" <<'EOF'
#!/usr/bin/env bash
echo "error FLET1280: No source module provider handles '.moss' files (no extension is claimed by this host)." >&2
exit 1
EOF
chmod +x "$tmp/frog-without-moss"
bash "$script" --frog "$tmp/frog-without-moss" "${browser_args[@]}" "$starters/counter" "$tmp/no-moss" \
    > "$tmp/no-moss.log" 2>&1
status=$?
if [ $status -eq 2 ] && grep -q "this frog was built without MOSS" "$tmp/no-moss.log"; then
    ok "refusal: a frog without MOSS gives exit 2 and says so"
else fail "refusal: a frog without MOSS gives exit 2 and says so" "exit $status: $(head -n 2 "$tmp/no-moss.log" | tr '\n' ' ')"; fi

# 4. No browser anywhere: an empty home, a PATH of system folders and python3, no --browser.
mkdir -p "$tmp/empty-home" "$tmp/bin"
ln -s "$(command -v python3)" "$tmp/bin/python3"
env -i HOME="$tmp/empty-home" PATH="$tmp/bin:/usr/bin:/bin" TMPDIR="$tmp" \
    bash "$script" --frog "$frog_command" "$starters/counter" "$tmp/no-browser" > "$tmp/no-browser.log" 2>&1
status=$?
if [ $status -eq 3 ] && grep -q "no headless Chromium found" "$tmp/no-browser.log"; then
    ok "refusal: no browser gives exit 3 and says so"
else fail "refusal: no browser gives exit 3 and says so" "exit $status: $(head -n 2 "$tmp/no-browser.log" | tr '\n' ' ')"; fi

echo "test_capture_screen: $checks checks, $failures failed"
exit "$failures"
