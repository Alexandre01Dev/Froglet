#!/usr/bin/env bash
# fix_measure.sh <worktree> <work> <cases folder>...: what `frog fix` alone does to programs that do not compile,
# with no model. <worktree> is a checkout that holds the Froglet-written frog (Tools/FrogCliSelfHost) and a built C#
# frog (Tools/FrogCli/bin/Debug/net10.0/frog); a cases folder is trials/q3/cases or one written by
# stored_failures_cases.py (each case: failing.flet, expected.txt, driver.flet when the task has one, solution.flet).
# It runs the hosted `frog fix` on a copy of each <case>/failing.flet, then
# grades each result the way the harness does (the file, then print("==== checks ====") and driver.flet when there is
# one, run by the C# frog, compared with expected.txt after the marker), and writes <work>/measure.tsv:
# case, result (compiles, to-check, refused, fails, compiles-already), repairs applied, repairs printed to check,
# exit code, grade (expected, other-output, -). It prints the count of each result and grade, then one last line.
# Written by the agent that built `frog fix` (2026-12-17); the counting lines at the end were added afterwards.
set -u
root=$1; work=$2; shift 2
F=$root/Tools/FrogCli/bin/Debug/net10.0/frog
mkdir -p "$work"; work=$(cd "$work" && pwd)
src=$work/src; mkdir -p "$work/cases"
hosted=$root/Tools/FrogCliSelfHost/tests/hosted_sources.sh
if [ -f "$hosted" ]; then
  bash "$hosted" "$src" || exit 1
else
  # Older worktrees predate the shared assembly script.
  mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
  for d in "$root"/Tools/FletSelfHost/*/; do case $(basename "$d") in build|bin|obj|tests) ;; *) cp -R "$d" "$src/";; esac; done
  cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src/"
  cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src/Ccmel/"
  cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src/Host/"
  for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' "$root/Tools/FletLlvm/$f" > "$src/Llvm/$f"; done
  cp -R "$root"/Tools/FrogCliSelfHost/src/* "$src/"; rm -f "$src/Bench.flet"
  sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR\n    capability fs "\/"/' "$src/project.pad"
fi
names=()
{
  echo 'import Cli.Commands.{runCli};'
  echo 'include std.cli as cli;'
  n=0
  for cases in "$@"; do
    for d in "$cases"/*/; do
      [ -f "$d/failing.flet" ] || continue
      c=$(basename "$d"); names+=("$c|$d")
      mkdir -p "$work/cases/$c"; cp "$d/failing.flet" "$work/cases/$c/candidate.flet"
      n=$((n+1))
      echo "fun c$n() { print(\"=== $c\"); print(\"exit \${runCli([\"fix\", \"$work/cases/$c/candidate.flet\"])}\"); }"
    done
  done
  for i in $(seq 1 $n); do echo "c$i();"; done
  echo 'print("=== end");'
} > "$src/measure_boot.flet"
(cd "$src" && USERPROFILE=$work/home HOME=$work/home timeout 600 "$F" run --il measure_boot.flet > "$work/run.log" 2>&1)
grep -q '^=== end$' "$work/run.log" || { echo "hosted run did not finish"; tail -5 "$work/run.log"; exit 1; }
printf 'case\tresult\tapplied\ttocheck\texit\tgrade\n' > "$work/measure.tsv"
for e in "${names[@]}"; do
  c=${e%%|*}; d=${e#*|}
  awk -v m="=== $c" '$0 == m {f=1; next} /^=== / {f=0} f' "$work/run.log" | sed "s#$work/cases/$c/candidate.flet#candidate.flet#g" > "$work/cases/$c/fix.txt"
  t=$work/cases/$c/fix.txt
  ex=$(grep -o '^exit [0-9]*' "$t" | tail -1 | cut -d' ' -f2)
  applied=$(grep -c '^fixed ' "$t"); tocheck=$(grep -c '^to check ' "$t")
  if grep -q '^refused: ' "$t"; then result=refused
  elif grep -q '^nothing to fix' "$t"; then result=compiles-already
  elif [ "$ex" = 0 ]; then result=compiles
  elif [ "$tocheck" -gt 0 ]; then result=to-check
  else result=fails; fi
  grade=-
  if [ "$result" = compiles ] && [ -f "$d/solution.flet" ]; then
    g=$work/cases/$c/graded.flet; cp "$work/cases/$c/candidate.flet" "$g"
    if [ -f "$d/driver.flet" ]; then printf '\nprint("==== checks ====")\n' >> "$g"; cat "$d/driver.flet" >> "$g"; fi
    (cd "$work/cases/$c" && timeout 60 "$F" run graded.flet > out.raw 2>&1)
    if [ -f "$d/driver.flet" ]; then awk 'f; /^==== checks ====$/ {f=1}' "$work/cases/$c/out.raw" > "$work/cases/$c/out.txt"; else cp "$work/cases/$c/out.raw" "$work/cases/$c/out.txt"; fi
    if cmp -s <(sed 's/[[:space:]]*$//' "$work/cases/$c/out.txt") <(sed 's/[[:space:]]*$//' "$d/expected.txt"); then grade=expected; else grade=other-output; fi
  fi
  printf '%s\t%s\t%s\t%s\t%s\t%s\n' "$c" "$result" "$applied" "$tocheck" "$ex" "$grade" >> "$work/measure.tsv"
done
awk -F'\t' 'NR>1 {c[$2 " | " $6]++} END {for (k in c) printf "%4d  %s\n", c[k], k}' "$work/measure.tsv" | sort -k2
awk -F'\t' 'NR>1 {n++; if ($2 == "compiles" && $6 == "expected") ok++} END {printf "%d of %d compile after the certain repairs and print the expected output\n", ok, n}' "$work/measure.tsv"
