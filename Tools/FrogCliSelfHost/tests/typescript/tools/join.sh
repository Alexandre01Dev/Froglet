#!/bin/bash
# join.sh <types revision> <meaning revision>: the tree's front end with both copies merged into it, in join/{front,runtime}; conflicts are counted.
H=$HOME/build/frog-wt/typescript-out; R=$HOME/build/frog-wt/typescript/Tools/FletSelfHost/Bundled/interop.typescript; W=$H/join
T=$H/bench-types/work; M=$H/bench-meaning/work; tb=$(git -C "$T" rev-list --max-parents=0 HEAD); mb=$(git -C "$M" rev-list --max-parents=0 HEAD)
cp "$R"/front/*.flet $W/front/; cp "$R"/runtime/*.flet $W/runtime/
for f in front/TsChecker.flet front/TsWriter.flet front/TsSyntax.flet front/TsText.flet front/TsFroglet.flet runtime/typescript.flet; do
  git -C "$T" show "${tb}:${f}" > $W/base; git -C "$T" show "${1:-HEAD}:${f}" > $W/ours; git -C "$M" show "${2:-HEAD}:${f}" > $W/theirs
  git merge-file -q --diff3 -L tree -L base -L types "$W/$f" $W/base $W/ours; a=$?
  git merge-file -q --diff3 -L types -L base -L meaning "$W/$f" $W/base $W/theirs; b=$?
  echo "$f: types $a, meaning $b conflicts"
done; rm -f $W/base $W/ours $W/theirs
