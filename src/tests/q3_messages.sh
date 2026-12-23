#!/usr/bin/env bash
# Runs the cases of trial Q3 (Tools/FrogletEvals/trials/q3/cases on branch feat/evals: one folder per case, holding
# failing.flet and today.txt) through the Froglet-written compiler, hosted on the C# `frog run --il` of this
# repository: the Froglet-written `frog check` (Tools/FrogCliSelfHost) is called in one process, case after case,
# through Cli.Commands.runCli, the way HANDOVER-std-from-froglet.md hosts it.
#
#   Tools/FletSelfHost/tests/q3_messages.sh --cases <folder> --out <folder> [--format agent|agent-line|human] [--work <folder>]
#                                           [--frog <C# frog>] [--check]
#
# Writes in --out one <case>.txt per case (the case's name in lower case, as q3_suite.py names its tasks): what the
# compiler prints for failing.flet copied to candidate.flet, the location reading candidate.flet:<line>:<column> as in
# today.txt; another path in the case folder (FLET1302 names the module file it looked for) is printed relative to it.
# Then summary.tsv (one row per case) and summary.txt (per code): the first code and message against
# today.txt, whether the first diagnostic carries a specific line, and how many diagnostics are printed now and today.
# --format human prints the compiler's default format; agent (the default) prints `file:line:col CODE message`;
# agent-line adds, under a diagnostic with no hint, `  line: <the source line>`.
# A case folder may hold failing.fletx (a screen) instead of failing.flet: it is checked as candidate.fletx.
# A case folder holding format.txt (one word) is checked in that format instead; its .moss files are copied beside
# candidate.flet.
# Any folder of <name>/failing.flet works: for one file, mkdir -p /tmp/one/x && cp file.flet /tmp/one/x/failing.flet,
# run with --cases /tmp/one --out /tmp/one/out, and read /tmp/one/out/x.txt (no summary without a today.txt).
# --check compares each <case>.txt with the expected.txt of its case folder, when there is one, and exits 1 when one
# differs: Tools/FletSelfHost/tests/hints.sh runs the hint tests that way.
# The C# frog must be built (dotnet build Tools/FrogCli -c Debug). One process, under ten minutes.
set -u
root=$(cd "$(dirname "$0")/../../.." && pwd)
cases=""; out=""; format=agent; work=""; frog=$root/Tools/FrogCli/bin/Debug/net10.0/frog; check=0
while [ $# -gt 0 ]; do
    case $1 in
        --cases) cases=$2; shift 2;;
        --out) out=$2; shift 2;;
        --format) format=$2; shift 2;;
        --work) work=$2; shift 2;;
        --frog) frog=$2; shift 2;;
        --check) check=1; shift;;
        *) echo "unknown argument $1" >&2; exit 2;;
    esac
done
[ -n "$cases" ] && [ -n "$out" ] || { echo "usage: q3_messages.sh --cases <folder> --out <folder> [--format agent|agent-line|human] [--work <folder>] [--frog <C# frog>]" >&2; exit 2; }
[ -x "$frog" ] || { echo "no C# frog at $frog: dotnet build Tools/FrogCli -c Debug" >&2; exit 2; }
cases=$(cd "$cases" && pwd)
mkdir -p "$out"; out=$(cd "$out" && pwd)
[ -n "$work" ] || work=$(mktemp -d "${TMPDIR:-/tmp}/q3_messages.XXXXXX")
mkdir -p "$work"; work=$(cd "$work" && pwd)

# The source tree of the Froglet-written frog, as Tools/FrogCliSelfHost/assemble.ps1 builds it.
src=$work/src
mkdir -p "$src" "$work/cases" "$work/home"
for dir in "$root"/Tools/FletSelfHost/*/; do
    name=$(basename "$dir"); case $name in build|bin|obj|tests) continue;; esac
    cp -R "$dir" "$src/"
done
cp "$root/Tools/FletSelfHost/CompileDriver.flet" "$root/Tools/FletSelfHost/Driver.flet" "$src/"
mkdir -p "$src/Ccmel" "$src/Host" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
cp "$root/Tools/Ccmel/src/Ccmel/ByteSink.flet" "$root/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet" "$src/Ccmel/"
cp "$root/Tools/Ccmel/src/Host/Numbers.flet" "$src/Host/Numbers.flet"
for rel in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' "$root/Tools/FletLlvm/$rel" > "$src/Llvm/$rel"
done
cp -R "$root/Tools/FrogCliSelfHost/src/." "$src/"
# Hosted on `frog run --il`, the CLI reads its environment and files through std: grant them.
cat > "$src/project.pad" <<'PAD'
project frog_selfhost {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capability process "Invoke clang/linker and run compiled programs"
    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR
    capability fs "/"
}
PAD

# One call of `check` per case, each announced on stderr, where the diagnostics are printed too. `--no-fix`: these are
# the messages themselves; frog check would otherwise apply the certain repairs first and check what they leave.
names=()
{
    echo 'import Cli.Commands.{runCli};'
    echo 'include std.cli as cli;'
    n=0
    for d in "$cases"/*/; do
        ext=flet; [ -f "$d/failing.fletx" ] && ext=fletx
        [ -f "$d/failing.$ext" ] || continue
        lc=$(basename "$d" | tr '[:upper:]' '[:lower:]')
        names+=("$(basename "$d")")
        mkdir -p "$work/cases/$lc"
        cp "$d/failing.$ext" "$work/cases/$lc/candidate.$ext"
        for m in "$d"/*.moss; do [ -f "$m" ] && cp "$m" "$work/cases/$lc/"; done
        n=$((n + 1))
        fmt=$format; [ -f "$d/format.txt" ] && fmt=$(tr -d '[:space:]' < "$d/format.txt")
        echo "fun c$n() { cli.eprint(\"=== $lc\"); runCli([\"check\", \"--no-fix\", \"--format\", \"$fmt\", \"$work/cases/$lc/candidate.$ext\"]); }"
    done
    for i in $(seq 1 $n); do echo "c$i();"; done
    echo 'cli.eprint("=== end");'
} > "$src/q3boot.flet"

(cd "$src" && USERPROFILE=$work/home HOME=$work/home timeout 660 "$frog" run --il q3boot.flet > "$work/run.log" 2>&1)
grep -q '^=== end$' "$work/run.log" || { echo "the hosted compiler did not finish: $work/run.log" >&2; tail -5 "$work/run.log" >&2; exit 1; }

# Split the log per case, the path of each copy read as candidate.flet.
for name in "${names[@]}"; do
    lc=$(echo "$name" | tr '[:upper:]' '[:lower:]')
    awk -v m="=== $lc" '$0 == m { f = 1; next } /^=== / { f = 0 } f' "$work/run.log" |
        sed -e "s#$work/cases/$lc/candidate.flet#candidate.flet#g" -e "s#$work/cases/$lc/##g" > "$out/$lc.txt"
done

if [ $check -eq 1 ]; then
    total=0; failed=0
    for name in "${names[@]}"; do
        lc=$(echo "$name" | tr '[:upper:]' '[:lower:]')
        [ -f "$cases/$name/expected.txt" ] || continue
        total=$((total + 1))
        if cmp -s "$cases/$name/expected.txt" "$out/$lc.txt"; then
            echo "ok   $name"
        else
            echo "FAIL $name"; diff "$cases/$name/expected.txt" "$out/$lc.txt" | head -8
            failed=$((failed + 1))
        fi
    done
    echo "$((total - failed)) of $total hint tests print their expected message"
    [ $failed -eq 0 ] && [ $total -gt 0 ]
    exit $?
fi

# first <file>: "<code>\t<line:col>\t<message>" of the first diagnostic, in either format.
first() {
    awk '
        /^(error|warning) FLET[0-9]+: / { if (!c) { c = $2; sub(/:$/, "", c); m = $0; sub(/^[a-z]+ FLET[0-9]+: /, "", m); want = 1 } next }
        want && /^ *--> / { n = split($0, p, ":"); loc = p[n-1] ":" p[n]; want = 0; next }
        /^[^ ]+:[0-9]+:[0-9]+ FLET[0-9]+ / { if (!c) { split($1, p, ":"); n = length(p); loc = p[n-1] ":" p[n]; c = $2; m = $0; sub(/^[^ ]+ FLET[0-9]+ /, "", m) } next }
        END { printf "%s\t%s\t%s", c, loc, m }' "$1"
}
count() { grep -c -E '^(error|warning) FLET[0-9]+: |^[^ ]+:[0-9]+:[0-9]+ FLET[0-9]+ ' "$1"; }
# The agent format spells token kinds as source text (Hints.spellTokenKinds): today's message, spelled the same way.
spell() {
    case $format in agent|agent-line) ;; *) printf '%s' "$1"; return;; esac
    printf '%s' "$1" | sed -e "s/OpenParenthesisToken/'('/g" -e "s/CloseParenthesisToken/')'/g" -e "s/OpenBraceToken/'{'/g" \
        -e "s/CloseBraceToken/'}'/g" -e "s/OpenBracketToken/'['/g" -e "s/CloseBracketToken/']'/g" -e "s/ColonToken/':'/g" \
        -e "s/SemicolonToken/';'/g" -e "s/CommaToken/','/g" -e "s/ArrowToken/'->'/g" -e "s/IdentifierToken/a name/g" \
        -e "s/NumberToken/a number/g" -e "s/StringToken/a string/g" -e "s/InKeyword/'in'/g" -e "s/ForKeyword/'for'/g" \
        -e "s/VarKeyword/'var'/g" -e "s/ConstKeyword/'const'/g" -e "s/IfKeyword/'if'/g" -e "s/ReturnKeyword/'return'/g" \
        -e "s/EndOfFileToken/the end of the file/g" -e "s/NewLineToken/a line break/g" -e "s/QuestionToken/'?'/g"
}

printf 'case\tcode\tsame_first_as_today\tspecific\twrite_line\tdiagnostics_now\tdiagnostics_today\tfirst_now\n' > "$out/summary.tsv"
for name in "${names[@]}"; do
    lc=$(echo "$name" | tr '[:upper:]' '[:lower:]')
    code=${name%%-*}
    [ -f "$cases/$name/today.txt" ] || continue
    IFS=$'\t' read -r tc tl tm < <(first "$cases/$name/today.txt")
    IFS=$'\t' read -r nc nl nm < <(first "$out/$lc.txt")
    tm=$(spell "$tm")
    # Same: the first diagnostic's code, location and message are today's, nothing added. Specific: the same code and
    # location, with text added after today's message (a member list, a named Froglet form, a constructor).
    same=no; [ "$tc" == "$nc" ] && [ "$tl" == "$nl" ] && [ "$tm" == "$nm" ] && same=yes
    specific=no
    if [ "$tc" == "$nc" ] && [ "$tl" == "$nl" ] && [ "$nm" != "$tm" ] && [ "${nm#"$tm"}" != "$nm" ]; then specific=yes; fi
    write=no; grep -q '^  write: ' "$out/$lc.txt" && write=yes
    printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$lc" "$code" "$same" "$specific" "$write" "$(count "$out/$lc.txt")" \
        "$(count "$cases/$name/today.txt")" "$nc $nl $nm" >> "$out/summary.tsv"
done
awk -F '\t' 'NR > 1 {
        k = $2; n[k]++; if ($3 == "yes") same[k]++; if ($4 == "yes") spec[k]++; if ($5 == "yes") wr[k]++
        if ($4 == "no") today[k]++; dn[k] += $6; dt[k] += $7
        if ($6 < $7) fewer[k]++
    }
    END {
        printf "%-9s %5s %13s %9s %11s %12s %15s %17s %11s\n", "code", "cases", "first=today", "specific", "write line", "only today", "diagnostics now", "diagnostics today", "fewer now"
        for (k in n) printf "%-9s %5d %13d %9d %11d %12d %15d %17d %11d\n", k, n[k], same[k], spec[k], wr[k], today[k], dn[k], dt[k], fewer[k] | "sort"
    }' "$out/summary.tsv" > "$out/summary.txt"
cat "$out/summary.txt"
