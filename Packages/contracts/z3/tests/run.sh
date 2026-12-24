#!/usr/bin/env bash
# Tests of contracts.z3: every answer read back from a solver (proved, counterexample with values, unknown for each
# reason), the Froglet obligations written as SMT-LIB, the settings of project.pad, how the solver is found, and the
# install step, offline: a fake archive served from 127.0.0.1 or read from a file, in a throw-away home. Nothing is
# downloaded from anywhere and no real ~/.frog is read or written.
#
#   Packages/contracts/z3/tests/run.sh <native frog> <work folder> [<FletVm binary>]
#
# The solver is tests/fake-z3.sh, which answers what each obligation's `; fake:` line asks. When a real z3 is on PATH
# (REAL_Z3=1 to require it), section 6 also asks it the example obligations; section 6b always hands the package
# answers recorded from the real Z3 (tests/real-z3/), byte for byte. With a FletVm binary, section 7 says
# whether the package runs there. One `ok` or `FAIL` line per check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
pkg=$(cd "$here/.." && pwd)
root=$(cd "$pkg/../../.." && pwd)
frog=${1:?usage: run.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: run.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
rm -rf "$work"; mkdir -p "$work/home" "$work/bin"; work=$(cd "$work" && pwd)
export HOME=$work/home FROG_HOME=$work/home/.frog FROG_REPO_ROOT=$root
unset FROG_AI_HOME
basepath=/usr/bin:/bin
# Looked for here: `basepath`, all the PATH some checks have, holds none on a Mac.
limit=$(command -v timeout) || { echo "run.sh: this needs timeout (GNU coreutils)" >&2; exit 2; }
timeout() { "$limit" "$@"; }
passed=0; total=0
ok() { total=$((total + 1)); passed=$((passed + 1)); echo "ok   $1"; }
fail() { total=$((total + 1)); echo "FAIL $1: $2"; }
# expect <name> <file> <fixed text that must be in it>
expect() {
    if grep -qF -- "$3" "$2"; then ok "$1"; else fail "$1" "no '$3' in $(head -c 400 "$2" | tr '\n' '|')"; fi
}
# refute <name> <file> <fixed text that must not be in it>
refute() {
    if grep -qF -- "$3" "$2"; then fail "$1" "'$3' is in $(head -c 400 "$2" | tr '\n' '|')"; else ok "$1"; fi
}

# 0. A project with the package installed where `frog add contracts.z3` puts it, and the package's commands built
#    once (frog run would build them at each call).
echo "== 0 build"
proj=$work/project
mkdir -p "$proj/.frog/packages"
cp -R "$pkg" "$proj/.frog/packages/contracts.z3"
rm -rf "$proj/.frog/packages/contracts.z3/tests"
cat > "$proj/project.pad" <<'PAD'
project demo {
    version = "0.1.0"
    contracts {
        solver = "z3"
        solverTimeout = 1
    }
}
PAD
cp "$here/fake-z3.sh" "$work/bin/z3"; chmod 755 "$work/bin/z3"
cli=$work/contracts-z3
(cd "$proj" && timeout 600 "$frog" build .frog/packages/contracts.z3/cli.flet --entry main -o "$cli" > "$work/build.log" 2>&1)
if [ ! -x "$cli" ]; then
    echo "FAIL build: $(tail -20 "$work/build.log")"
    echo "0 of 1 checks passed"
    exit 1
fi
ok build
# z <args>: the package's command in the project, with the fake z3 on PATH (FAKEPATH= to leave it out).
z() { (cd "$proj" && PATH=${FAKEPATH-$work/bin:}$basepath FAKE_Z3_LOG=$work/z3.log timeout 120 "$cli" "$@"); }
ob=$here/obligations

# 1. Froglet obligations written as SMT-LIB.
echo "== 1 translation"
z translate "$ob/square.obligation" > "$work/square.smt2" 2>&1
if diff "$work/square.smt2" "$here/expected/square.smt2" > "$work/square.diff"; then ok translate-square
else fail translate-square "$(head -6 "$work/square.diff" | tr '\n' '|')"; fi
z translate "$ob/division.obligation" > "$work/division.smt2" 2>&1
if diff "$work/division.smt2" "$here/expected/division.smt2" > "$work/division.diff"; then ok translate-division
else fail translate-division "$(head -6 "$work/division.diff" | tr '\n' '|')"; fi
z translate "$ob/unsupported.obligation" > "$work/unsupported.out" 2>&1; code=$?
expect translate-unsupported "$work/unsupported.out" "unsupported: line 3: the call 'isSorted(...)' cannot be given to the solver"
[ "$code" = 1 ] && ok translate-unsupported-exit || fail translate-unsupported-exit "exit $code"

# 2. Each answer, read back (the fake solver's answer, the package's reading).
echo "== 2 answers"
z check "$ob/proved.smt2" > "$work/proved.out" 2>&1
expect proved "$work/proved.out" "solver-result id=square.ensures.1 verdict=proved solver=z3 ms="
z check "$ob/counterexample.smt2" > "$work/cex.out" 2>&1
expect counterexample "$work/cex.out" "solver-result id=clamp.ensures.1 verdict=counterexample solver=z3"
expect counterexample-int "$work/cex.out" "value p = -3"
expect counterexample-bool "$work/cex.out" "value strict = true"
refute counterexample-no-helper "$work/cex.out" "froglet.div"
z check "$ob/free.smt2" > "$work/free.out" 2>&1
expect free-int "$work/free.out" "value x = 7"
expect free-left "$work/free.out" "value y = 0"
expect free-float "$work/free.out" "value half = 0.5"
expect free-note "$work/free.out" "note: y: left free by the solver; any value gives the counterexample"
expect free-real-note "$work/free.out" "note: found over the real numbers"
z check "$ob/unknown.smt2" > "$work/unknown.out" 2>&1
expect unknown "$work/unknown.out" "verdict=unknown reason=solver-unknown"
z check "$ob/timeout.smt2" > "$work/timeout.out" 2>&1
expect timeout-text "$work/timeout.out" "verdict=unknown reason=timeout"
start=$(date +%s)
z check "$ob/hang.smt2" > "$work/hang.out" 2>&1
spent=$(( $(date +%s) - start ))
expect hang-stopped "$work/hang.out" "verdict=unknown reason=timeout"
expect hang-note "$work/hang.out" "note: no answer within 1 s: the solver was stopped"
[ "$spent" -le 6 ] && ok "hang-bounded (${spent} s)" || fail hang-bounded "took ${spent} s for a 1 s limit"
z check "$ob/crash.smt2" > "$work/crash.out" 2>&1
expect crash "$work/crash.out" "verdict=unknown reason=solver-crashed"
z check "$ob/garbage.smt2" > "$work/garbage.out" 2>&1
expect garbage "$work/garbage.out" "verdict=unknown reason=unreadable-output"
z check "$ob/error.smt2" > "$work/error.out" 2>&1
expect error "$work/error.out" "verdict=unknown reason=bad-obligation"
expect error-note "$work/error.out" "unknown constant y"
z check "$ob/nocheck.smt2" > "$work/nocheck.out" 2>&1
expect nocheck "$work/nocheck.out" "verdict=unknown reason=bad-obligation"
z check "$ob/square.obligation" > "$work/square.out" 2>&1
expect froglet-obligation "$work/square.out" "solver-result id=square.ensures.1 verdict=proved"
z check "$ob/float.obligation" > "$work/float.out" 2>&1
expect float-as-real "$work/float.out" "verdict=unknown reason=float-as-real"
z check "$ob/unsupported.obligation" > "$work/unsup.out" 2>&1
expect unsupported "$work/unsup.out" "verdict=unknown reason=unsupported"
z check "$ob/nogoal.obligation" > "$work/nogoal.out" 2>&1
expect no-goal "$work/nogoal.out" "verdict=unknown reason=bad-obligation"
expect no-goal-note "$work/nogoal.out" "note: the obligation has no goal"
refute hang-quiet "$work/hang.out" "Killed"
: > "$work/z3.log"
z check "$ob/proved.smt2" > /dev/null 2>&1
expect time-limit-passed "$work/z3.log" "-smt2 -T:1 "
z check "$ob/proved.smt2" --timeout 7 > /dev/null 2>&1
expect timeout-option "$work/z3.log" "-smt2 -T:7 "

# 3. The hand-off: a folder of obligations, one call, one .result per obligation.
echo "== 3 solve"
mkdir -p "$work/batch"
cp "$ob/proved.smt2" "$ob/counterexample.smt2" "$ob/square.obligation" "$ob/hang.smt2" "$work/batch/"
z solve "$work/batch" > "$work/batch.out" 2>&1; code=$?
[ "$code" = 0 ] && ok solve-exit || fail solve-exit "exit $code"
n=$(ls "$work/batch"/*.result 2>/dev/null | wc -l)
[ "$n" = 4 ] && ok "solve-results (4)" || fail solve-results "$n result files"
expect solve-file "$work/batch/counterexample.result" "value p = -3"
expect solve-hang "$work/batch/hang.result" "reason=timeout"
[ "$(grep -c '^solver-result ' "$work/batch.out")" = 4 ] && ok solve-stdout || fail solve-stdout "$(cat "$work/batch.out" | tr '\n' '|')"

# 4. Finding the solver, and the settings.
echo "== 4 locating and settings"
FAKEPATH= z check "$ob/proved.smt2" > "$work/none.out" 2>&1
expect not-found "$work/none.out" "verdict=unknown reason=solver-not-found"
z check "$ob/proved.smt2" --solver /nowhere/z3 > "$work/nowhere.out" 2>&1
expect solver-path-missing "$work/nowhere.out" "note: solverPath names /nowhere/z3, which does not exist"
FAKEPATH= z check "$ob/proved.smt2" --solver "$work/bin/z3" > "$work/given.out" 2>&1
expect solver-path "$work/given.out" "verdict=proved"
z status > "$work/status.out" 2>&1
expect status-project "$work/status.out" "solver = \"z3\", solverTimeout = 1 s"
expect status-path "$work/status.out" "(found on PATH)"
expect status-version "$work/status.out" "version   Z3 version 4.99.0-fake - 64 bit"
expect status-release "$work/status.out" "release   Z3 5.5.0 for linux-x64: z3-5.5.0-x64-glibc-2.43.zip, 79.72 MB, sha256 fad139a681b8cbf5bb3a26e910238235b4a7a6e4dff592e76dc15321f128740e"
mkdir -p "$work/badpad"
printf 'project bad {\n    contracts { solver = "best"; solverTimeout = 99 }\n}\n' > "$work/badpad/project.pad"
z status --project "$work/badpad" > "$work/badpad.out" 2>&1
expect settings-solver "$work/badpad.out" "contracts { solver = \"best\" }: write \"z3\" or \"none\""
expect settings-timeout "$work/badpad.out" "contracts { solverTimeout = 99 }: write whole seconds from 1 to 60"
mkdir -p "$work/offpad"
printf 'project off {\n    version = "1.0.0"\n}\n' > "$work/offpad/project.pad"
z status --project "$work/offpad" > "$work/offpad.out" 2>&1
expect settings-off "$work/offpad.out" "does not turn the solver on: add contracts { solver = \"z3\" }"

# 5. The install step, offline. A fake release archive (the layout of Z3's: <top>/bin/z3, <top>/LICENSE.txt, and more
#    that must not be unpacked), served from 127.0.0.1 by python3's http.server, or read from a file.
echo "== 5 install (offline)"
srv=$work/served; mkdir -p "$srv"
python3 -I - "$srv" "$here/fake-z3.sh" <<'PY'
import sys, zipfile
srv, fake = sys.argv[1], sys.argv[2]
def build(path, top, members):
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for name, data, mode in members:
            info = zipfile.ZipInfo(top + name)
            info.external_attr = (mode & 0xFFFF) << 16
            z.writestr(info, data)
script = open(fake, "rb").read()
licence = b"Z3\nMIT License (a fake copy for a test)\n"
full = [("bin/z3", script, 0o100755), ("LICENSE.txt", licence, 0o100644),
        ("bin/libz3.so", b"not a library", 0o100644), ("include/z3.h", b"/* header */", 0o100644)]
build(srv + "/z3-5.5.0-x64-glibc-2.43.zip", "z3-5.5.0-x64-glibc-2.43/", full)
build(srv + "/fake.zip", "z3-9.9.9-x64-glibc-2.17/", full)
build(srv + "/noprogram.zip", "z3-9.9.9/", [("LICENSE.txt", licence, 0o100644)])
build(srv + "/escape.zip", "z3-9.9.9/", full + [("../../escaped.txt", b"outside", 0o100644)])
build(srv + "/broken.zip", "z3-9.9.9/", [("bin/z3", b"#!/bin/sh\nexit 3\n", 0o100755), ("LICENSE.txt", licence, 0o100644)])
PY
port=$((20000 + $$ % 20000))
python3 -I -m http.server "$port" --bind 127.0.0.1 --directory "$srv" > "$work/http.log" 2>&1 &
server=$!
trap 'kill $server 2>/dev/null' EXIT
for i in 1 2 3 4 5 6 7 8 9 10; do
    if curl -s -o /dev/null "http://127.0.0.1:$port/fake.zip"; then break; fi
    sleep 0.3
done
: > "$work/http.log"
sha() { sha256sum "$1" | cut -c1-64; }
tool=$FROG_HOME/tools/contracts.z3
# A getconf that reports a newer glibc than this machine's, for the steps past the glibc check.
mkdir -p "$work/newglibc"; printf '#!/bin/sh\necho "glibc 2.45"\n' > "$work/newglibc/getconf"; chmod 755 "$work/newglibc/getconf"
mkdir -p "$work/oldglibc"; printf '#!/bin/sh\necho "glibc 2.41"\n' > "$work/oldglibc/getconf"; chmod 755 "$work/oldglibc/getconf"
# zi <getconf folder> <args>: the install command, without the fake z3 on PATH.
zi() { local g=$1; shift; (cd "$proj" && PATH=$g:$basepath timeout 300 "$cli" install "$@"); }

zi "$work/oldglibc" --mirror "http://127.0.0.1:$port/" > "$work/i-glibc.out" 2>&1; code=$?
expect install-glibc-refused "$work/i-glibc.out" "This machine's C library is glibc 2.41, and the Z3 5.5.0 archive for"
expect install-glibc-names "$work/i-glibc.out" "(z3-5.5.0-x64-glibc-2.43.zip) is built for glibc 2.43 or newer"
expect install-glibc-instead "$work/i-glibc.out" "apt install z3"
[ "$code" = 1 ] && ok install-glibc-exit || fail install-glibc-exit "exit $code"
[ ! -s "$work/http.log" ] && ok install-glibc-no-download || fail install-glibc-no-download "$(cat "$work/http.log")"
zi "$work/newglibc" --dry-run > "$work/i-dry.out" 2>&1
expect install-dry-url "$work/i-dry.out" "from     https://github.com/Z3Prover/z3/releases/download/z3-5.5.0/z3-5.5.0-x64-glibc-2.43.zip (79.72 MB)"
expect install-dry-sha "$work/i-dry.out" "sha256   fad139a681b8cbf5bb3a26e910238235b4a7a6e4dff592e76dc15321f128740e"
expect install-dry-nothing "$work/i-dry.out" "--dry-run: nothing was downloaded or installed."
zi "$work/newglibc" --mirror "http://127.0.0.1:$port/" > "$work/i-pinned.out" 2>&1; code=$?
expect install-pinned-mismatch "$work/i-pinned.out" "not installed. The SHA-256 of z3-5.5.0-x64-glibc-2.43.zip is $(sha "$srv/z3-5.5.0-x64-glibc-2.43.zip"), not fad139a6"
[ "$code" = 1 ] && [ ! -e "$tool/current" ] && [ ! -e "$tool/downloads/z3-5.5.0-x64-glibc-2.43.zip" ] && ok install-pinned-nothing-left || fail install-pinned-nothing-left "exit $code; $(ls -R "$tool" 2>&1 | tr '\n' ' ')"
zi "$work/newglibc" --archive "http://127.0.0.1:$port/fake.zip" --sha256 0000000000000000000000000000000000000000000000000000000000000000 > "$work/i-wrong.out" 2>&1
expect install-wrong-sha "$work/i-wrong.out" "not installed. The SHA-256 of fake.zip is"
zi "$work/newglibc" --archive "http://127.0.0.1:$port/fake.zip" --sha256 abc > "$work/i-short.out" 2>&1
expect install-sha-required "$work/i-short.out" "--archive needs --sha256 with the archive's SHA-256"
zi "$work/newglibc" --archive "http://example.org/fake.zip" --sha256 "$(sha "$srv/fake.zip")" > "$work/i-http.out" 2>&1
expect install-plain-http-refused "$work/i-http.out" "is refused: an archive comes over https, from a file, or over http from this machine"
zi "$work/newglibc" --archive "http://127.0.0.1:$port/noprogram.zip" --sha256 "$(sha "$srv/noprogram.zip")" > "$work/i-noprog.out" 2>&1
expect install-no-program "$work/i-noprog.out" "not installed: the archive holds no bin/z3."
zi "$work/newglibc" --archive "http://127.0.0.1:$port/broken.zip" --sha256 "$(sha "$srv/broken.zip")" > "$work/i-broken.out" 2>&1
expect install-does-not-start "$work/i-broken.out" "not installed: the unpacked z3 does not start here"
[ ! -e "$tool/current" ] && ok install-broken-not-used || fail install-broken-not-used "current: $(cat "$tool/current")"
fakesha=$(sha "$srv/fake.zip")
zi "$work/newglibc" --archive "http://127.0.0.1:$port/fake.zip" --sha256 "$fakesha" > "$work/i-ok.out" 2>&1; code=$?
expect install-ok "$work/i-ok.out" "contracts.z3: installed Z3 version 4.99.0-fake - 64 bit"
expect install-ok-licence "$work/i-ok.out" "LICENSE.txt (MIT: keep it with the program)"
folder=$tool/z3-custom-${fakesha:0:12}
[ "$code" = 0 ] && [ "$(cat "$tool/current")" = "z3-custom-${fakesha:0:12}" ] && ok install-current || fail install-current "exit $code"
[ "$(cd "$folder" && LC_ALL=C ls | tr '\n' ' ')" = "LICENSE.txt installed.txt z3 " ] && ok install-two-members-only || fail install-two-members-only "$(ls -R "$folder" | tr '\n' ' ')"
expect install-record "$folder/installed.txt" "sha256: $fakesha"
[ ! -e "$tool/downloads/fake.zip" ] && ok install-download-removed || fail install-download-removed "still there"
FAKEPATH= z status > "$work/i-status.out" 2>&1
expect installed-found "$work/i-status.out" "$folder/z3 (installed by this package)"
expect installed-licence "$work/i-status.out" "licence   $folder/LICENSE.txt"
FAKEPATH= z check "$ob/proved.smt2" > "$work/i-check.out" 2>&1
expect installed-answers "$work/i-check.out" "verdict=proved"
escsha=$(sha "$srv/escape.zip")
zi "$work/newglibc" --archive "file://$srv/escape.zip" --sha256 "$escsha" > "$work/i-escape.out" 2>&1
expect install-file-url "$work/i-escape.out" "contracts.z3: installed Z3 version 4.99.0-fake - 64 bit"
[ ! -e "$tool/escaped.txt" ] && [ ! -e "$FROG_HOME/escaped.txt" ] && [ ! -e "$FROG_HOME/tools/escaped.txt" ] && ok install-no-escape || fail install-no-escape "a member left the folder"
cp "$srv/fake.zip" "$work/local copy.zip"
zi "$work/newglibc" --archive "$work/local copy.zip" --sha256 "$fakesha" > "$work/i-path.out" 2>&1
expect install-local-file "$work/i-path.out" "contracts.z3: installed Z3 version 4.99.0-fake - 64 bit"
[ -e "$work/local copy.zip" ] && ok install-local-file-kept || fail install-local-file-kept "the user's own file was removed"
kill $server 2>/dev/null

# 6. A real z3, when this machine has one (never installed by these tests).
echo "== 6 real z3"
real=$(PATH=$basepath:/usr/local/bin command -v z3 || true)
if [ -n "$real" ]; then
    for f in square float division; do
        (cd "$proj" && PATH=$basepath timeout 60 "$cli" check "$ob/$f.obligation" --solver "$real") > "$work/real-$f.out" 2>&1
    done
    expect real-square "$work/real-square.out" "verdict=proved"
    expect real-float "$work/real-float.out" "reason=float-as-real"
    expect real-division "$work/real-division.out" "verdict=proved"
    exo=$root/Examples/Froglet/contracts-z3/obligations
    (cd "$proj" && PATH=$basepath timeout 60 "$cli" check "$exo/square.ensures.1.obligation" --solver "$real") > "$work/real-ex-square.out" 2>&1
    (cd "$proj" && PATH=$basepath timeout 60 "$cli" check "$exo/pagesFor.ensures.1.obligation" --solver "$real") > "$work/real-ex-pages.out" 2>&1
    expect real-example-square "$work/real-ex-square.out" "verdict=proved"
    expect real-example-pagesFor "$work/real-ex-pages.out" "verdict=counterexample"
    echo "real z3: $("$real" --version)"
elif [ "${REAL_Z3:-0}" = 1 ]; then
    fail real-z3 "REAL_Z3=1 but no z3 on PATH"
else
    echo "skip real-z3: no z3 on this machine (none is installed by the tests)"
fi

# 6b. Answers recorded from the real Z3 5.5.0 (tests/real-z3/README.md), handed back byte for byte, CRLF included:
#     the package must read real output, not only the fake solver's.
echo "== 6b recorded real z3"
rz=$here/real-z3
cp "$rz/replay-z3.sh" "$work/replay-z3"; chmod 755 "$work/replay-z3"
replay() { # replay <answer file> <obligation> [options]: the package's check, with the recorded answer as the solver's
    answer=$1; shift
    (cd "$proj" && PATH=$basepath REPLAY_Z3_ANSWER=$answer timeout 60 "$cli" check "$@" --solver "$work/replay-z3")
}
exo=$root/Examples/Froglet/contracts-z3/obligations
replay "$rz/square.out" "$exo/square.ensures.1.obligation" > "$work/rec-square.out" 2>&1
expect recorded-square-proved "$work/rec-square.out" "solver-result id=square.ensures.1 verdict=proved solver=z3"
replay "$rz/pagesFor.out" "$exo/pagesFor.ensures.1.obligation" > "$work/rec-pages.out" 2>&1
expect recorded-pagesFor-counterexample "$work/rec-pages.out" "solver-result id=pagesFor.ensures.1 verdict=counterexample solver=z3"
expect recorded-pagesFor-count "$work/rec-pages.out" "value count = 1"
expect recorded-pagesFor-perPage "$work/rec-pages.out" "value perPage = 2"
expect recorded-pagesFor-result "$work/rec-pages.out" "value result = 0"
refute recorded-pagesFor-no-div0 "$work/rec-pages.out" "div0"
refute recorded-pagesFor-no-cr "$work/rec-pages.out" "$(printf '\r')"
replay "$rz/cube.out" "$rz/cube.smt2" --timeout 1 > "$work/rec-cube.out" 2>&1
expect recorded-timeout "$work/rec-cube.out" "solver-result id=cube.ensures.1 verdict=unknown reason=timeout solver=z3"

# 7. FletVm: whether the package's commands run on the bytecode virtual machine.
echo "== 7 FletVm"
if [ -n "$fletvm" ]; then
    (cd "$proj" && timeout 600 "$frog" build --bytecode .frog/packages/contracts.z3/cli.flet --entry main -o "$work/cli.fletbc" > "$work/bc.log" 2>&1)
    (cd "$proj" && PATH=$work/bin:$basepath FLETVM_FILE=$work/cli.fletbc timeout 60 "$fletvm" translate "$ob/square.obligation") > "$work/vm-translate.out" 2>&1
    if diff -q "$work/vm-translate.out" "$here/expected/square.smt2" > /dev/null; then ok fletvm-translate
    else echo "note fletvm-translate: $(head -3 "$work/vm-translate.out" | tr '\n' '|')"; fi
    (cd "$proj" && PATH=$work/bin:$basepath FLETVM_FILE=$work/cli.fletbc timeout 60 "$fletvm" check "$ob/proved.smt2") > "$work/vm-check.out" 2>&1
    if grep -q "verdict=proved" "$work/vm-check.out"; then ok fletvm-check
    else echo "note fletvm-check (std.process on FletVm): $(head -3 "$work/vm-check.out" | tr '\n' '|')"; fi
else
    echo "skip fletvm: no FletVm binary given"
fi

# 8. The example, Examples/Froglet/contracts-z3: the outputs its README shows (times of the solver lines replaced by
#    ms=N), with the package installed in it as `frog add` puts it, and its own fake solver.
echo "== 8 example"
ex=$work/example
cp -R "$root/Examples/Froglet/contracts-z3" "$ex"
rm -rf "$ex/.frog"; mkdir -p "$ex/.frog/packages"
cp -R "$pkg" "$ex/.frog/packages/contracts.z3"; rm -rf "$ex/.frog/packages/contracts.z3/tests"
exp=$root/Examples/Froglet/contracts-z3/expected
same() { # same <name> <got> <expected file>
    sed -E 's/ms=[0-9]+/ms=N/' "$2" > "$2.n"
    if diff "$2.n" "$3" > "$work/$1.diff" 2>&1; then ok "$1"; else fail "$1" "$(head -6 "$work/$1.diff" | tr '\n' '|')"; fi
}
(cd "$ex" && timeout 300 "$frog" run main.flet > "$work/ex-run.out" 2>&1)
same example-run "$work/ex-run.out" "$exp/run.txt"
(cd "$ex" && timeout 300 "$frog" run main.flet -- replay > "$work/ex-replay.out" 2>&1)
expect example-replay "$work/ex-replay.out" "FLET2017: pagesFor(count = 1, perPage = 2) breaks its ensures: result * perPage >= count (result = 0)"
(cd "$ex" && PATH=$basepath timeout 300 "$frog" run .frog/packages/contracts.z3/cli.flet --entry main -- translate obligations/square.ensures.1.obligation > "$work/ex-translate.out" 2>&1)
same example-translate "$work/ex-translate.out" "$exp/translate-square.txt"
(cd "$ex" && PATH=$basepath timeout 60 "$cli" check obligations/square.ensures.1.obligation --solver tools/fake-z3.sh > "$work/ex-square.out" 2>&1)
same example-check-square "$work/ex-square.out" "$exp/check-square.txt"
(cd "$ex" && PATH=$basepath timeout 60 "$cli" check obligations/pagesFor.ensures.1.obligation --solver tools/fake-z3.sh > "$work/ex-pages.out" 2>&1)
same example-check-pagesFor "$work/ex-pages.out" "$exp/check-pagesFor.txt"
(cd "$ex" && PATH=$basepath timeout 60 "$cli" solve obligations --solver tools/fake-z3.sh > "$work/ex-solve.out" 2>&1)
same example-solve "$work/ex-solve.out" "$exp/solve.txt"
same example-solve-file "$ex/obligations/pagesFor.ensures.1.result" "$exp/pagesFor.ensures.1.result"
mkdir -p "$work/empty-home"
(cd "$ex" && PATH=$basepath FROG_HOME=$work/empty-home timeout 60 "$cli" check obligations/square.ensures.1.obligation > "$work/ex-none.out" 2>&1)
same example-no-solver "$work/ex-none.out" "$exp/check-no-solver.txt"

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
