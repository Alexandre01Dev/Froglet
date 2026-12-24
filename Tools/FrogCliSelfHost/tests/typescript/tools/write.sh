#!/bin/bash
# write.sh <out> <file.ts>...: what the front end of the stage makes of each file, in <out>/case<n>.
cd "$(dirname "$0")"; out=$1; shift; mkdir -p $out; rm -f $out/case*; ln -sfn $PWD/stage/work/runtime/typescript.flet $out/jsrt.flet
printf '%s\n' "$@" > $out/files; ./build.sh || exit 1
nice -n 10 ./tsw $out "$@" < /dev/null
