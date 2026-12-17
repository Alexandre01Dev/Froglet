#!/usr/bin/env bash
# The self-feeding loop of the local corrector (DESIGN-AI-FIRST.md, C5). No argument; safe to start from a timer.
#
#   bash Tools/FrogletEvals/scripts/corrector_feed.sh
#
# Stages, each under `timeout`, each recorded as done for the day so that a second start resumes:
#   1. translations  py2flet.py yield: the Python sources translated, checked and graded (the transpiled corpus)
#   2. pairs         pair_factory.py: mutation, half-translation and real pairs, validated; train.jsonl
#   3. training      corrector_train.sh, when it exists and says CONFIGURED=yes; else "training is not configured"
#   4. gate          corrector_gate.py on the judge, when training gave a candidate (or CORRECTOR_CANDIDATE names one)
#   5. report        $OUT/reports/<date>.md with the counts
#
# The stored-answer corpus (~/evals-out/box-corpus, built by box_corpus.py and box_replay.py) is read, never
# written: it is the judge and the source of the real pairs. A lock keeps two runs apart; the loop refuses to
# start when the load is 9 or more or 6000 MB or less are available; it uses no network (the proxy variables point
# at a closed port, so an accidental HTTP request fails; the model server is on 127.0.0.1, which they exempt).
#
# Settings (environment): CORRECTOR_OUT (~/evals-out/corrector), CORRECTOR_SEEDS (1001-1010),
# CORRECTOR_JUDGE_LIMIT (0: the whole judge), CORRECTOR_CANDIDATE (a model to gate without training),
# CORRECTOR_SOURCES (twins,python-core,stdlib), FROG (/tmp/natfrog/frog-2ccbf159), and the time bounds
# CORRECTOR_T_TRANSLATIONS (420), CORRECTOR_T_PAIRS (660), CORRECTOR_T_TRAIN (660), CORRECTOR_T_GATE (660), in seconds.
#
# Exit codes: 0 the loop ran (or had nothing to do); 3 a stage ran out of time (start again: it resumes);
# 4 another run holds the lock; 5 the machine is busy; 6 a stage failed.
# The gate stage starts no server when the load is 9 or more; if the load rises while it runs and a request times
# out, the stage stops with code 3 and the files done are kept.

set -u
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
OUT=${CORRECTOR_OUT:-$HOME/evals-out/corrector}
LOCK=${CORRECTOR_LOCK:-/tmp/corrector-feed.lock}
SEEDS=${CORRECTOR_SEEDS:-1001-1010}
SOURCES=${CORRECTOR_SOURCES:-twins,python-core,stdlib}
JUDGE_LIMIT=${CORRECTOR_JUDGE_LIMIT:-0}
CANDIDATE=${CORRECTOR_CANDIDATE:-}
FROG=${FROG:-/tmp/natfrog/frog-2ccbf159}
PY="python3 -I"
DAY=$(date +%Y-%m-%d)
STATE="$OUT/state/$DAY"
REPORT="$OUT/reports/$DAY.md"
export http_proxy=http://127.0.0.1:9 https_proxy=http://127.0.0.1:9 HTTP_PROXY=http://127.0.0.1:9 \
       HTTPS_PROXY=http://127.0.0.1:9 no_proxy=127.0.0.1,localhost NO_PROXY=127.0.0.1,localhost

mkdir -p "$OUT/reports" "$STATE"
exec 9>"$LOCK"
if ! flock -n 9; then
    echo "corrector-feed: another run holds $LOCK; not starting"
    exit 4
fi

load=$(cut -d' ' -f1 /proc/loadavg)
avail=$(awk '/^MemAvailable:/ {print int($2 / 1024)}' /proc/meminfo)
if ! awk -v l="$load" -v a="$avail" 'BEGIN { exit !(l < 9 && a > 6000) }'; then
    echo "corrector-feed: the machine is busy (load $load, $avail MB available); not starting"
    exit 5
fi
echo "corrector-feed: $DAY, load $load, $avail MB available, output $OUT"

# stage <name> <seconds> <command...>: runs once a day; 0 done, 3 out of time, 6 failed.
stage() {
    local name=$1 limit=$2
    shift 2
    if [ -f "$STATE/$name.done" ]; then
        echo "stage $name: done earlier today ($(cat "$STATE/$name.done"))"
        return 0
    fi
    local t0 code
    t0=$(date +%s)
    echo "stage $name: start, at most $limit s"
    timeout "$limit" "$@" > "$STATE/$name.log" 2>&1
    code=$?
    local secs=$(( $(date +%s) - t0 ))
    tail -n 25 "$STATE/$name.log"
    # OK_CODE: an exit code that also ends the stage when the log holds a line starting with OK_LINE
    if [ $code -eq 0 ] || { [ "$code" = "${OK_CODE:-0}" ] && grep -q "^${OK_LINE:-}" "$STATE/$name.log"; }; then
        echo "$secs s, code $code" > "$STATE/$name.done"
        echo "stage $name: done in $secs s"
        return 0
    fi
    if [ $code -eq 124 ] || [ $code -eq 3 ]; then
        echo "stage $name: out of time after $secs s; start the loop again, it resumes"
        return 3
    fi
    echo "stage $name: failed with code $code after $secs s (log: $STATE/$name.log)"
    return 6
}

finish() {
    local code=$1 training=$2 gate=$3
    {
        echo "# Corrector feed, $DAY"
        echo
        echo "Machine at the start: load $load, $avail MB available; at the end: load $(cut -d' ' -f1 /proc/loadavg)."
        echo
        echo "## Translations (py2flet.py)"
        echo
        cat "$OUT/translations/yield.md" 2>/dev/null || echo "not made"
        echo
        echo "## Pairs (pair_factory.py)"
        echo
        cat "$OUT/pairs/summary.md" 2>/dev/null || echo "not made"
        echo
        echo "Training file: $(wc -l < "$OUT/pairs/train.jsonl" 2>/dev/null || echo 0) examples in $OUT/pairs/train.jsonl"
        echo
        echo "## Training"
        echo
        echo "$training"
        echo
        echo "## Gate"
        echo
        echo "$gate"
        echo
        echo "## Stages"
        echo
        for f in "$STATE"/*.done; do [ -f "$f" ] && echo "- $(basename "$f" .done): $(cat "$f")"; done
        echo
        echo "Loop exit code: $code"
    } > "$REPORT"
    echo "corrector-feed: report $REPORT"
    exit "$code"
}

stage translations "${CORRECTOR_T_TRANSLATIONS:-420}" $PY "$HERE/py2flet.py" yield --sources "$SOURCES" \
    --seeds "$SEEDS" --out "$OUT/translations" --frog "$FROG"
c=$?; [ $c -ne 0 ] && finish $c "not reached" "not reached"

stage pairs "${CORRECTOR_T_PAIRS:-660}" $PY "$HERE/pair_factory.py" --out "$OUT/pairs" \
    --translations "$OUT/translations" --frog "$FROG"
c=$?; [ $c -ne 0 ] && finish $c "not reached" "not reached"

training="training is not configured"
TRAIN="$HERE/corrector_train.sh"
if [ -f "$TRAIN" ] && grep -q '^CONFIGURED=yes' "$TRAIN"; then
    stage training "${CORRECTOR_T_TRAIN:-660}" bash "$TRAIN" "$OUT/pairs/train.jsonl" "$OUT/models"
    c=$?; [ $c -ne 0 ] && finish $c "training stage: code $c" "not reached"
    made=$(sed -n 's/^candidate: //p' "$STATE/training.log" | tail -n 1)
    training="training made ${made:-no candidate}"
    [ -n "$made" ] && CANDIDATE=${CANDIDATE:-$made}
fi
echo "$training"

gate="no candidate to gate"
if [ -n "$CANDIDATE" ]; then
    # the gate's code 1 (the candidate refused) is a finished stage
    OK_CODE=1 OK_LINE=refused: stage gate "${CORRECTOR_T_GATE:-660}" $PY "$HERE/corrector_gate.py" --candidate "$CANDIDATE" \
        --limit "$JUDGE_LIMIT" --out "$OUT/gate" --state "$OUT/current.json" --frog "$FROG" --max-seconds \
        "$(( ${CORRECTOR_T_GATE:-660} - 30 ))"
    c=$?
    gate=$(grep -E '^(judge|current|candidate|promoted|refused|state):' "$STATE/gate.log")
    [ $c -ne 0 ] && finish $c "$training" "$gate"
fi
echo "$gate"
finish 0 "$training" "$gate"
