#!/usr/bin/env bash
# Proves Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv, the table of forms other languages write and their
# Froglet form (see data/README.md). For every row it writes two probe programs from the template of the row's `probe`
# column, one with the foreign form and one with the Froglet form (foreign_forms_probes.awk), and checks them with the
# Froglet-written compiler, hosted on the C# `frog run --il` (one process per batch of probes,
# foreign_forms_boot.flet). Then it runs on the C# engine's VM the Froglet probes of the rows whose `same` is `always`
# or `mostly` (and every example of `agree-when` and `intent-when`), and compares what they print with `expect`.
#
# A row is proved when:
#   - its Froglet probe compiles;
#   - `today` is what the compiler does with the foreign probe: `accepted` when it compiles, else the first error's
#     code and `write-certain`, `write-to-check` (a write line at that level), `help-only` (a help or message that
#     names every word the Froglet form adds), or `nothing-useful`;
#   - a row whose level is `certain` has `same` = `always`, and no existing rule writes another line for it, unless
#     the note pins that line as "Existing write: `<line>`" (a known wrong or partial write, listed in the handover);
#   - a row whose level is `never` has `same` = `differs` or no Froglet form;
#   - the Froglet probe and each example of agree-when and intent-when compile and print their expected output.
#
#   Tools/FletSelfHost/tests/foreign_forms.sh <C# frog with MOSS> <work folder> [--rows <first>-<last>] [--discover]
#
# <C# frog with MOSS>: Tools/FrogCli/bin/Debug/net10.0/frog built with -p:LilyFrameRoot=<LilyFrame checkout>.
# --rows checks the table's lines first to last only (a job under ten minutes: about 150 rows); --discover also
# prints, for every row, what the compiler does with the foreign form and what the Froglet probe printed.
# One `FAIL` line per failing row, then `N of M rows proved`. Exit 0 when every row is proved.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
table=$root/Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv
csfrog=${1:?usage: foreign_forms.sh <C# frog with MOSS> <work folder> [--rows a-b] [--discover]}
work=${2:?usage: foreign_forms.sh <C# frog with MOSS> <work folder> [--rows a-b] [--discover]}
shift 2
rows=""; discover=0
while [ $# -gt 0 ]; do
    case $1 in
        --rows) rows=$2; shift 2;;
        --discover) discover=1; shift;;
        *) echo "unknown argument $1" >&2; exit 2;;
    esac
done
[ -x "$csfrog" ] || { echo "no C# frog at $csfrog" >&2; exit 2; }
csfrog=$(cd "$(dirname "$csfrog")" && pwd)/$(basename "$csfrog")
mkdir -p "$work"; work=$(cd "$work" && pwd)
rm -rf "$work/probes" "$work/src"
mkdir -p "$work/probes" "$work/home"

# The table, cut to --rows (the header kept, the line numbers kept as row names).
first=2; last=999999
if [ -n "$rows" ]; then first=${rows%-*}; last=${rows#*-}; fi
awk -F '\t' -v a="$first" -v b="$last" 'NR == 1 || (NR >= a && NR <= b) { print; next } { print "#" }' "$table" > "$work/table.tsv"

# The probes and their manifest.
awk -F '\t' -v out="$work/probes" -f "$here/foreign_forms_probes.awk" "$work/table.tsv" > "$work/manifest.tsv" || exit 1

# The CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does (as q3_messages.sh).
src=$work/src
mkdir -p "$src/Ccmel" "$src/Host" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
for d in "$root"/Tools/FletSelfHost/*/; do
    case $(basename "$d") in build|bin|obj|tests) ;; *) cp -R "$d" "$src/" ;; esac
done
cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src/"
cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src/Ccmel/"
cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src/Host/"
for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$f" > "$src/Llvm/$f"
done
cp -R "$root"/Tools/FrogCliSelfHost/src/. "$src/"
rm -f "$src/Bench.flet"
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

# The hosted compiler, 100 probes per process (a loaded machine runs about 170 in ten minutes).
: > "$work/check.log"
split -l 100 -d "$work/manifest.tsv" "$work/batch."
for b in "$work"/batch.*; do
    cp "$here/foreign_forms_boot.flet" "$src/ffboot.flet"
    awk -F '\t' '{ printf "probe(\"%s\", \"%s/%s\");\n", $1, $2, $3 }' "$b" >> "$src/ffboot.flet"
    echo 'print("=== end");' >> "$src/ffboot.flet"
    (cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 590 "$csfrog" run --il ffboot.flet > "$work/run.log" 2>&1)
    grep -q '^=== end$' "$work/run.log" || { echo "the hosted compiler did not finish $b: $work/run.log" >&2; tail -5 "$work/run.log" >&2; exit 1; }
    grep -v '^=== end$' "$work/run.log" >> "$work/check.log"
    rm -f "$b"
done

# The C# VM runs the Froglet probes that are compared, three at a time (30 s each at most). FF_RUNNER=<native frog>
# runs them with the Froglet-written frog instead (FROG_REPO_ROOT set to this checkout): the String methods only it
# has (repeat, padStart, padEnd; the C# compiler is frozen) are proved that way. Each run gets FF_TIMEOUT seconds
# (30 by default; a native frog compiles with clang, give it 120 on a loaded machine). A native frog gets a home of
# its own in each probe's folder: two probes with the same program would race on one build cache.
runner=${FF_RUNNER:-$csfrog}
limit=${FF_TIMEOUT:-30}
own_home=${FF_RUNNER:+1}
awk -F '\t' '$5 == 1 { print $2 "\t" $3 }' "$work/manifest.tsv" |
    FROG_REPO_ROOT="$root" HOME="$work/home" xargs -P 3 -L 1 sh -c 'cd "$0" && { [ -z "'"$own_home"'" ] || { mkdir -p home && export HOME="$0/home"; }; } && timeout '"$limit"' "'"$runner"'" run "$1" > run.txt 2>&1; true'

# The verdict, row by row.
awk -F '\t' -v discover=$discover -v table="$work/table.tsv" -v manifest="$work/manifest.tsv" '
function trim(t) { sub(/^[ \t]+/, "", t); sub(/[ \t;]+$/, "", t); return t }
function squash(t) { gsub(/[ \t]+/, " ", t); return trim(t) }
function slurp(path,    line, text, n) {
    text = ""; n = 0
    while ((getline line < path) > 0) { text = text (n++ ? "\n" : "") line }
    close(path)
    return text
}
function lineof(path, k,    line, i) {
    i = 0
    while ((getline line < path) > 0) { if (++i == k) { close(path); return line } }
    close(path)
    return ""
}
function unesc(t) { gsub(/\\\\/, "\001", t); gsub(/\\n/, "\n", t); gsub(/\\t/, "\t", t); gsub(/\001/, "\\", t); return t }
# The words (names, keywords) the Froglet form has and the foreign form has not.
function added(foreign, froglet,    w, seen, out, n, i, a) {
    split("", seen); out = ""
    n = split(foreign, a, /[^A-Za-z0-9_]+/)
    for (i = 1; i <= n; i++) seen[a[i]] = 1
    n = split(froglet, a, /[^A-Za-z0-9_]+/)
    for (i = 1; i <= n; i++) if (a[i] != "" && !(a[i] in seen) && a[i] !~ /^[0-9]+$/ && length(a[i]) > 1) { out = out " " a[i]; seen[a[i]] = 1 }
    return trim(out)
}
BEGIN {
    while ((getline line < manifest) > 0) {
        split(line, f, "\t"); dir[f[1]] = f[2]; file[f[1]] = f[3]; at[f[1]] = f[4]; runs[f[1]] = f[5]; expect[f[1]] = f[6]
    }
    id = ""
}
FILENAME != table && /^=== / { id = substr($0, 5); seenp[id] = 1; next }
FILENAME != table && /^D\t/ {
    nerr[id]++
    if (nerr[id] == 1) { code[id] = $2; level[id] = $4; write[id] = $5; message[id] = $6; help[id] = $7; dline[id] = $3 }
    next
}
FILENAME != table && /^module / { compiled[id] = ($0 == "module true"); next }
FILENAME != table { next }
FNR == 1 { for (i = 1; i <= NF; i++) col[$i] = i; next }
/^#/ || NF < 3 { next }
{
    r = FNR; total++
    bad = ""
    kind = $col["kind"]; foreign = $col["foreign"]; froglet = $col["froglet"]; same = $col["same"]; lvl = $col["level"]; today = $col["today"]
    fid = r "/f"; gid = r "/g"
    if (!(fid in seenp)) bad = bad "; the foreign probe was not checked"
    # What the compiler does with the foreign form now.
    if (nerr[fid] == 0 && compiled[fid]) {
        now = "accepted"
    } else if (nerr[fid] == 0) {
        now = "nothing-useful"
    } else if (level[fid] == "certain") {
        now = code[fid] " write-certain"
    } else if (level[fid] == "check") {
        now = code[fid] " write-to-check"
    } else {
        words = added(unesc(foreign), unesc(froglet))
        said = message[fid] " " help[fid]
        useful = help[fid] != "" || words != ""
        n = split(words, w, " ")
        for (i = 1; i <= n; i++) if (index(said, w[i]) == 0) useful = 0
        now = code[fid] " " (useful ? "help-only" : "nothing-useful")
    }
    if (now != today) bad = bad "; today is \"" now "\", the table says \"" today "\""
    # A write line of an existing rule, against the Froglet form.
    if (froglet != "" && write[fid] != "") {
        want = squash(lineof(dir[gid] "/" file[gid], dline[fid]))
        if (squash(write[fid]) != want) {
            otherwrite = "writes \"" write[fid] "\""
            pinned = index($col["note"], "Existing write: `" write[fid] "`") > 0
            if (lvl == "certain" && !pinned) bad = bad "; an existing rule " otherwrite ", not the Froglet form (pin it in the note as Existing write: `...`)"
        } else otherwrite = ""
    } else otherwrite = ""
    # Levels against `same`.
    if (same != "always" && same != "mostly" && same != "differs") bad = bad "; same is \"" same "\""
    if (lvl == "certain" && same != "always") bad = bad "; certain needs same = always"
    if (lvl == "to check" && same != "mostly" && same != "always") bad = bad "; to check needs same = mostly or always"
    if (lvl == "never" && same != "differs" && froglet != "") bad = bad "; never needs same = differs or no Froglet form"
    if (lvl != "certain" && lvl != "to check" && lvl != "never") bad = bad "; level is \"" lvl "\""
    if ((same == "mostly" || same == "differs") && $col["note"] == "") bad = bad "; a row that is not always the same says why in note"
    # The Froglet probe and the examples.
    out = ""
    for (j = 0; j < 40; j++) {
        pid = (j == 0) ? gid : (j <= 20 ? r "/a" j : r "/i" (j - 20))
        if (!(pid in dir)) continue
        if (!(pid in seenp) || nerr[pid] > 0 || !compiled[pid]) {
            bad = bad "; " pid " does not compile (" code[pid] " " message[pid] ")"
            continue
        }
        if (runs[pid] == 1) {
            got = slurp(dir[pid] "/run.txt")
            if (got != unesc(expect[pid])) bad = bad "; " pid " prints \"" got "\", expected \"" expect[pid] "\""
            if (j == 0) out = got
        }
    }
    if (discover) {
        gsub(/\n/, "\\n", out)
        printf "row %d\t%s\t%s\t%s\tprints: %s\t%s %s\n", r, foreign, now, otherwrite, out, message[fid], help[fid]
    }
    if (bad != "") { failed++; printf "FAIL row %d (%s): %s\n", r, foreign, substr(bad, 3) }
}
END {
    printf "%d of %d rows proved\n", total - failed, total
    exit failed > 0 || total == 0
}' "$work/check.log" "$work/table.tsv"
