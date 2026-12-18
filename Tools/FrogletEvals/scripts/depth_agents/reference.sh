#!/usr/bin/env bash
# reference.sh: a scripted agent for depth_run.sh. It calls no model: it lays the task's reference/ over the
# scratch folder, so that a run proves the task and the driver, not an agent.
#   reference.sh <scratch dir> <statement file> <transcript file>
# depth_run.sh gives the task folder in DEPTH_TASK_DIR. Last line: tokens_in=0 tokens_out=0 rounds=1.
set -eu
[ $# -eq 3 ] || { echo "usage: reference.sh <scratch dir> <statement file> <transcript file>" >&2; exit 2; }
scratch=$1 statement=$2 transcript=$3
[ -n "${DEPTH_TASK_DIR:-}" ] && [ -d "$DEPTH_TASK_DIR/reference" ] || { echo "reference.sh: DEPTH_TASK_DIR/reference/ not found" >&2; exit 2; }
{
    echo "round 1: the statement has $(wc -c < "$statement") bytes; copying reference/ over the scratch folder"
    (cd "$DEPTH_TASK_DIR/reference" && find . -type f | sort)
} >> "$transcript"
cp -R "$DEPTH_TASK_DIR/reference/." "$scratch/"
echo "tokens_in=0 tokens_out=0 rounds=1"
