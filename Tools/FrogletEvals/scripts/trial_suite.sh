#!/usr/bin/env bash
# Assembles a suite for one trial: the tasks of an existing suite under the conditions of a trial.
#
#   trial_suite.sh --suite <suite folder> --trial <trial folder> --out <new folder>
#
# A suite's own conditions are fixed (the harness's tests count them), so a trial keeps its conditions apart, in
# trials/<name>/conditions/*.json, with the texts they read in trials/<name>/context/. This script writes to <out>
# a folder the harness reads as a suite: the suite's suite.json and tasks, the trial's conditions and context, and
# the context files of froglet-core (the texts of today, which a trial compares against).
# <out> must not exist. Nothing is run and no model is called. Exit code: 0 written, 64 on a bad call.
set -eu

suite=""
trial=""
out=""
while [ $# -gt 0 ]; do
    case "$1" in
        --suite|--trial|--out)
            [ $# -ge 2 ] || { echo "trial_suite.sh: $1 needs a folder" >&2; exit 64; }
            case "$1" in
                --suite) suite="$2" ;;
                --trial) trial="$2" ;;
                --out) out="$2" ;;
            esac
            shift 2
            ;;
        -h|--help)
            sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        *)
            echo "trial_suite.sh: unknown argument '$1'" >&2
            exit 64
            ;;
    esac
done

[ -n "$suite" ] && [ -n "$trial" ] && [ -n "$out" ] || { echo "trial_suite.sh: --suite, --trial and --out are required" >&2; exit 64; }
[ -f "$suite/suite.json" ] || { echo "trial_suite.sh: '$suite' has no suite.json" >&2; exit 64; }
[ -d "$suite/tasks" ] || { echo "trial_suite.sh: '$suite' has no tasks folder" >&2; exit 64; }
[ -d "$trial/conditions" ] || { echo "trial_suite.sh: '$trial' has no conditions folder" >&2; exit 64; }
[ ! -e "$out" ] || { echo "trial_suite.sh: '$out' already exists" >&2; exit 64; }

here="$(cd "$(dirname "$0")" && pwd)"
today="$here/../suites/froglet-core/context"

mkdir -p "$out/conditions" "$out/context"
cp "$suite/suite.json" "$out/suite.json"
cp -R "$suite/tasks" "$out/tasks"
cp "$trial"/conditions/*.json "$out/conditions/"
if [ -d "$today" ]; then
    cp "$today"/* "$out/context/"
fi
if [ -d "$trial/context" ]; then
    cp "$trial"/context/* "$out/context/"
fi

tasks=$(find "$out/tasks" -mindepth 1 -maxdepth 1 -type d | wc -l)
conditions=$(find "$out/conditions" -name '*.json' | wc -l)
echo "wrote $out: $tasks tasks, $conditions conditions"
