#!/usr/bin/env bash
# Checks that the Froglet-written frog builds programs that print what the C# engine prints: the checkpoint-2 measure
# (the 100 reference programs and the 402 usage examples of the evals suites).
#
#   Tools/FrogCliSelfHost/tests/Parity.sh <C# frog> <work folder> <suite folder>... (--hosted | --native <frog>)
#       [--from N] [--count M] [--jobs J] [--keep] [--candidates <run folder>]
#
# Programs: the tasks of each suite folder (<suite>/tasks/<task>/), suites in the order given, tasks sorted by `ls`;
# --from N --count M picks a chunk of that list (default: all). A program is the task's solution.flet, then, when the
# task has a driver, a line `print("==== checks ====")` and driver.flet; then only the lines after the marker are
# compared, else the whole output. Trailing spaces and trailing empty lines are ignored.
#
# The reference lines always come from the C# engine (`<C# frog> run --vm`), cached in <work>/expected/.
#   --hosted         the Froglet-written CLI runs on the C# IL tier (`<C# frog> run --il`), one process builds the chunk
#   --native <frog>  that self-compiled frog builds each program; the C# engine builds nothing
#   --jobs J         programs built and run at the same time with --native, references taken at once (default 4)
#   --keep           keep the binaries of the chunk (removed once graded otherwise)
#   --candidates R   grade R/attempts/<condition>/<task>/t1-r1.flet instead of solution.flet, composed with the task's
#                    driver the same way and against the same reference lines, for every condition under R/attempts.
#                    Writes <work>/candidates.tsv (condition, task, outcome) and prints counts only, never a line of a
#                    candidate or of its output. Outcomes: passed, compileError, wrongOutput, runtimeError, timeout,
#                    missing (no t1-r1.flet).
#
# Output: <work>/results.tsv (id, same | compile | run<rc> | differs, first error line), a count per outcome and a
# last line `N of M programs give the C# engine's lines`. Exit 0 only when N = M (with --candidates: when the run
# completes). Programs run with a 20 s limit, the C# reference with 60 s.
set -u

usage() { sed -n '4,6p' "$0" | sed 's/^# *//' >&2; exit 2; }
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
positional=(); mode=""; native=""; from=0; count=-1; jobs=4; keep=0; candidates=""
while [ $# -gt 0 ]; do
    case "$1" in
        --hosted) mode=hosted ;;
        --native) mode=native; native=${2:?--native needs a frog}; shift ;;
        --from) from=$2; shift ;;
        --count) count=$2; shift ;;
        --jobs) jobs=$2; shift ;;
        --keep) keep=1 ;;
        --candidates) candidates=${2:?--candidates needs a run folder}; shift ;;
        --*) echo "unknown option $1" >&2; usage ;;
        *) positional+=("$1") ;;
    esac
    shift
done
[ ${#positional[@]} -ge 3 ] && [ -n "$mode" ] || usage
csfrog=$(realpath "${positional[0]}")
mkdir -p "${positional[1]}"
work=$(realpath "${positional[1]}")
suites=()
for s in "${positional[@]:2}"; do
    [ -d "$s/tasks" ] || { echo "not a suite folder (no tasks/): $s" >&2; exit 2; }
    suites+=("$(realpath "$s")")
done
[ "$mode" = native ] && { native=$(realpath "$native"); [ -x "$native" ] || { echo "no frog at $native" >&2; exit 2; }; }
[ -z "$candidates" ] || candidates=$(realpath "$candidates")
# A fresh object cache each run: the runtime objects in it are rebuilt only when missing, not when their source changes.
rm -rf "$work/home" "$work/log"
mkdir -p "$work/prog" "$work/expected" "$work/bin" "$work/out" "$work/log" "$work/home"
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root"

# The chunk: "<suite folder> <task>" lines. A program's id is <suite name without froglet->__<task>.
chunk="$work/chunk.txt"
for s in "${suites[@]}"; do ls "$s/tasks" | sed "s|^|$s |"; done | tail -n +$((from + 1)) > "$chunk.all"
if [ "$count" -ge 0 ]; then head -n "$count" "$chunk.all" > "$chunk"; else cp "$chunk.all" "$chunk"; fi
rm -f "$chunk.all"
idof() { local name; name=$(basename "$1"); echo "${name#froglet-}__$2"; }

# The lines compared: after the checks marker when the program has a driver (nothing if the marker is missing), else
# all; trailing spaces and trailing empty lines dropped.
checks() {
    sed 's/[[:space:]]*$//' "$1" | awk -v m="$2" '{l[n++]=$0} END{s=0; if(m=="1"){s=-1; for(i=0;i<n;i++) if(l[i]=="==== checks ====") s=i+1; if(s<0){exit}} e=n; while(e>s && l[e-1]=="") e--; for(i=s;i<e;i++) print l[i]}'
}

# compose <task folder> <program source> <out file>: the source, then the marker and the driver if there is one.
# Prints the compare mode (1 with a driver).
compose() {
    if [ -f "$1/driver.flet" ]; then
        printf '%s\nprint("==== checks ====")\n%s\n' "$(tr -d '\r' < "$2")" "$(tr -d '\r' < "$1/driver.flet")" > "$3"
        echo 1
    else
        tr -d '\r' < "$2" > "$3"
        echo 0
    fi
}

# 1. Compose each solution program and take the C# engine's lines (cached).
reference() {
    local s=$1 t=$2 id p prog m
    id=$(idof "$s" "$t"); p="$work/prog/$id"; mkdir -p "$p"
    prog="$p/$(echo "$t" | tr '-' '_').flet"
    m=$(compose "$s/tasks/$t" "$s/tasks/$t/solution.flet" "$prog"); echo "$m" > "$p/mode"; echo "$prog" > "$p/program"
    [ -f "$work/expected/$id.txt" ] && return 0
    (cd "$p" && timeout 60 "$csfrog" run --vm "$prog" > "$p/cs.out" 2>&1); echo $? > "$work/expected/$id.rc"
    checks "$p/cs.out" "$m" > "$work/expected/$id.tmp" && mv "$work/expected/$id.tmp" "$work/expected/$id.txt"
    rm -f "$p/cs.out"
}
export -f reference compose checks idof
export work csfrog
started=$(date +%s)
xargs -P "$jobs" -L 1 bash -c 'reference "$0" "$1"' < "$chunk"
echo "references: $(wc -l < "$chunk") programs, $(( $(date +%s) - started )) s"

# 2. The jobs to build and run: "<key> <program file> <compare mode> <id>", one a line.
jobsfile="$work/jobs.txt"; : > "$jobsfile"
if [ -z "$candidates" ]; then
    while read -r s t; do
        id=$(idof "$s" "$t"); p="$work/prog/$id"
        echo "$id $(cat "$p/program") $(cat "$p/mode") $id" >> "$jobsfile"
    done < "$chunk"
else
    : > "$work/candidates.missing"
    for c in "$candidates"/attempts/*/; do
        [ -d "$c" ] || continue
        cond=$(basename "$c")
        while read -r s t; do
            id=$(idof "$s" "$t"); file="$c$t/t1-r1.flet"
            if [ ! -f "$file" ]; then echo "$cond $t" >> "$work/candidates.missing"; continue; fi
            p="$work/cand/$cond/$id"; mkdir -p "$p"; prog="$p/$(echo "$t" | tr '-' '_').flet"
            m=$(compose "$s/tasks/$t" "$file" "$prog")
            echo "cand@$cond@$id $prog $m $id" >> "$jobsfile"
        done < "$chunk"
    done
fi

# 3. Build every job: <work>/bin/<key> when it compiles, its messages in <work>/log/<key>.log.
started=$(date +%s)
if [ "$mode" = native ]; then
    build_one() {
        local key=$1 prog=$2
        (cd "$(dirname "$prog")" && FROG_JOBS=2 timeout 300 "$native" build --native --runtime "$root" \
            -o "$work/bin/$key" "$prog") > "$work/log/$key.log" 2>&1
    }
    export -f build_one; export native root
    # The first build compiles the runtime objects into the cache, the others reuse them.
    head -n 1 "$jobsfile" | xargs -L 1 bash -c 'build_one "$0" "$1"'
    tail -n +2 "$jobsfile" | xargs -P "$jobs" -L 1 bash -c 'build_one "$0" "$1"'
else
    # The CLI's sources, with a manifest that grants the C# IL tier what the CLI needs, and an entry that calls
    # runCli once a program, each in its own try so that a compiler stop ends one program, not the chunk.
    src="$work/hosted-src"
    "$here/../assemble.sh" "$src" > /dev/null
    sed -i 's/^    capability process .*/&\n    capability env "CC","CCMEL_CWD","FROG_CWD","FROGLET_CC","FROG_REPO_ROOT","HOME","INCLUDE","PWD","USERPROFILE","WINDIR","FROG_STEP_JOBS","FROG_RUNTIME_GC_THRESHOLD"\n    capability fs "\/"/' "$src/project.pad"
    entry="$src/parity_chunk.flet"
    {
        echo 'import Cli.Commands.{runCli};'
        n=0
        while read -r key prog m id; do
            n=$((n + 1))
            echo "fun b$n() { print(\"=== $key\"); try { print(\"rc\", runCli([\"build\", \"--native\", \"--runtime\", \"$root\", \"-o\", \"$work/bin/$key\", \"$prog\"])); } catch (e: Error) { print(\"error: compiler stopped:\", e.code, e.message); } }"
        done < "$jobsfile"
        for i in $(seq 1 "$n"); do echo "b$i();"; done
    } > "$entry"
    (cd "$src" && timeout 580 "$csfrog" run --il "$(basename "$entry")") > "$work/log/hosted.log" 2>&1
    echo "hosted build exit $?" >> "$work/log/hosted.log"
    # One log a program, cut from the chunk's log.
    awk -v d="$work/log" '/^=== /{f=d "/" substr($0, 5) ".log"; next} f{print > f}' "$work/log/hosted.log"
fi
echo "builds: $(wc -l < "$jobsfile") programs, $(( $(date +%s) - started )) s ($mode)"

# 4. Run each binary from its program's folder and compare its lines with the C# engine's.
run_one() {
    local key=$1 prog=$2 m=$3 id=$4 rc exp_rc st why
    if [ ! -x "$work/bin/$key" ]; then
        why=$(grep -a -m1 -E "error|FLET" "$work/log/$key.log" 2>/dev/null | cut -c1-160)
        printf '%s\tcompile\t%s\n' "$key" "${why:-no binary}"
        return
    fi
    (cd "$(dirname "$prog")" && timeout 20 "$work/bin/$key" > "$work/out/$key.out" 2>&1); rc=$?
    checks "$work/out/$key.out" "$m" > "$work/out/$key.txt"
    exp_rc=$(cat "$work/expected/$id.rc")
    # Same lines, and the run ends in error exactly when the C# run does.
    if cmp -s "$work/expected/$id.txt" "$work/out/$key.txt" && [ $((rc == 0)) = $((exp_rc == 0)) ]; then
        st=same; why=""
    else
        if [ "$rc" != 0 ]; then st=run$rc; else st=differs; fi
        why=$(grep -a -m1 -E "FLET|error|fault|abort|\[fletllvm\]" "$work/out/$key.out" | cut -c1-160)
    fi
    printf '%s\t%s\t%s\n' "$key" "$st" "$why"
}
export -f run_one
xargs -P "$jobs" -L 1 bash -c 'run_one "$0" "$1" "$2" "$3"' < "$jobsfile" > "$work/graded.tsv"
[ "$keep" = 1 ] || rm -rf "$work/bin" "$work/out"
mkdir -p "$work/bin" "$work/out"

if [ -n "$candidates" ]; then
    # Outcomes as the evals grader names them; a run that is stopped by the limit is a timeout.
    {
        while IFS=$'\t' read -r key st why; do
            rest=${key#cand@}; cond=${rest%%@*}; id=${rest#*@}; task=${id#*__}
            case "$st" in
                same) o=passed ;; compile) o=compileError ;; run124) o=timeout ;; run*) o=runtimeError ;; *) o=wrongOutput ;;
            esac
            printf '%s\t%s\t%s\n' "$cond" "$task" "$o"
        done < "$work/graded.tsv"
        while read -r cond task; do printf '%s\t%s\tmissing\n' "$cond" "$task"; done < "$work/candidates.missing"
    } | sort > "$work/candidates.tsv"
    for c in $(cut -f1 "$work/candidates.tsv" | sort -u); do
        echo "$c: $(awk -F'\t' -v c="$c" '$1==c{n[$3]++} END{for(o in n) printf "%s %d, ", o, n[o]}' "$work/candidates.tsv" | sed 's/, $//')"
    done
    echo "$(wc -l < "$work/candidates.tsv") candidates graded in $(ls -d "$candidates"/attempts/*/ | wc -l) conditions"
    exit 0
fi

# Results in the chunk's order.
: > "$work/results.tsv"
while read -r key prog m id; do grep -m1 "^$key	" "$work/graded.tsv" >> "$work/results.tsv"; done < "$jobsfile"
cut -f2 "$work/results.tsv" | sort | uniq -c
same=$(awk -F'\t' '$2=="same"' "$work/results.tsv" | wc -l)
total=$(wc -l < "$jobsfile")
echo "$same of $total programs give the C# engine's lines"
[ "$same" -eq "$total" ] && [ "$total" -gt 0 ]
