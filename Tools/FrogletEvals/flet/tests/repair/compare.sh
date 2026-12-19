# The repair of one stored run by the C# harness beside its repair by the Froglet harness, sourced by
# repair_example.sh and repair_core.sh after common.sh. Reads only repair.jsonl (counts, rule names, outcomes and
# codes; never an answer's text) and counterparts.tsv; needs jq.
#
#   compare_repairs <name> <C# repair folder> <Froglet repair folder>
#
# Checks, each adding to `pass` and `total`:
#   - the same attempts in both files;
#   - per model and condition: the same attempts, the same passes at round 1 as stored, and every first answer graded
#     the same today by both graders;
#   - per attempt: "same" (both pass or both fail, and the rules applied are counterparts: the same rules on each side,
#     counted once each, since frog fix repairs one diagnostic per application where a C# rule rewrites a whole line,
#     two `s[i]` of one line included), or
#     "explained" (a rule one box has and the other lacks: the side that passes applied one, or, both passing or both
#     failing, either side applied one); "unexplained" fails the check.
# Prints the counts of repair.md side by side, each paired rule's applications and rescues, and every attempt that is
# not "same", with its reason. Tables go to $TEST_WORK/<name>.*.tsv.
COUNTERPARTS="$TESTS/repair/counterparts.tsv"

# key: model / condition / task #trial
JQ_KEY='def key: "\(.model) / \(.condition) / \(.task) #\(.trial)";'
JQ_ROWS='def rows: [$map | split("\n")[] | select(length > 0 and (startswith("#") | not)) | split("\t")];'

compare_repairs() {
    local name="$1" cs="$2/repair.jsonl" fl="$3/repair.jsonl"
    if [ ! -s "$cs" ] || [ ! -s "$fl" ]; then
        echo "  $name: a repair.jsonl is missing ($cs, $fl)"; total=$((total + 1)); return
    fi

    total=$((total + 1))
    if diff <(jq -r "$JQ_KEY key" "$cs" | sort) <(jq -r "$JQ_KEY key" "$fl" | sort) > "$TEST_WORK/$name.keys.diff"; then
        pass=$((pass + 1)); echo "  $name: the same $(wc -l < "$cs") attempts in both"
    else
        echo "  $name: the attempts differ ($TEST_WORK/$name.keys.diff)"
    fi

    # model, condition, attempts C#, Froglet, stored passes C#, Froglet, graded the same before the box,
    # passed after the box C#, Froglet, rescued C#, Froglet, solved by the model C#, Froglet
    jq -n -r --slurpfile cs "$cs" --slurpfile fl "$fl" "$JQ_KEY"'
        ($fl | map({(key): .}) | add // {}) as $flat
        | $cs | group_by([.model, .condition])[] as $g
        | ($g | map($flat[key])) as $h
        | [$g[0].model, $g[0].condition, ($g | length), ($h | map(select(. != null)) | length),
           ($g | map(select(.storedFirst == "passed")) | length), ($h | map(select(. != null and .storedFirst == "passed")) | length),
           ([range(0; $g | length) | select($h[.] != null and $g[.].before == $h[.].before)] | length),
           ($g | map(select(.after == "passed")) | length), ($h | map(select(. != null and .after == "passed")) | length),
           ($g | map(select(.rescued)) | length), ($h | map(select(. != null and .rescued)) | length),
           ($g | map(select(.solvedByModel != null)) | length), ($h | map(select(. != null and .solvedByModel != null)) | length)]
        | @tsv' > "$TEST_WORK/$name.counts.tsv"
    echo "  model / condition: attempts, stored passes, graded the same before the box | after the box C# / Froglet," \
        "rescued C# / Froglet, solved by the model"
    local model condition a1 a2 s1 s2 graded p1 p2 r1 r2 m1 m2
    while IFS=$'\t' read -r model condition a1 a2 s1 s2 graded p1 p2 r1 r2 m1 m2; do
        total=$((total + 1))
        if [ "$a1" = "$a2" ] && [ "$s1" = "$s2" ] && [ "$graded" = "$a1" ]; then
            pass=$((pass + 1)); printf '    %s / %s: %s, %s, %s' "$model" "$condition" "$a1" "$s1" "$graded"
        else
            printf '    %s / %s: DIFFERENT INPUTS attempts %s/%s, stored %s/%s, same before %s' "$model" "$condition" "$a1" "$a2" "$s1" "$s2" "$graded"
        fi
        printf ' | %s / %s, %s / %s, %s / %s\n' "$p1" "$p2" "$r1" "$r2" "$m1" "$m2"
    done < "$TEST_WORK/$name.counts.tsv"

    # C# rule, frog fix rule, level, applications C#, Froglet, attempts rescued C#, Froglet
    jq -n -r --slurpfile cs "$cs" --slurpfile fl "$fl" --rawfile map "$COUNTERPARTS" "$JQ_ROWS"'
        rows[] as $r
        | [$r[0], $r[1], $r[2],
           ([$cs[] | .applications[] | select(.rule == $r[0])] | length),
           ([$fl[] | .applications[] | select(.rule == $r[1])] | length),
           ([$cs[] | select(.rescued and any(.applications[]; .rule == $r[0]))] | length),
           ([$fl[] | select(.rescued and any(.applications[]; .rule == $r[1]))] | length)]
        | select(.[3] + .[4] > 0)
        | @tsv' > "$TEST_WORK/$name.rules.tsv"
    echo "  rules of the C# box: applications C# / Froglet, attempts rescued C# / Froglet"
    local rule fix level x1 x2 y1 y2
    while IFS=$'\t' read -r rule fix level x1 x2 y1 y2; do
        printf '    %s (frog fix: %s, %s): %s / %s, %s / %s\n' "$rule" "$fix" "$level" "$x1" "$x2" "$y1" "$y2"
    done < "$TEST_WORK/$name.rules.tsv"
    jq -n -r --slurpfile fl "$fl" --rawfile map "$COUNTERPARTS" "$JQ_ROWS"'
        ([rows[] | .[1]]) as $known
        | [$fl[] | .applications[] | .rule | select(. as $r | $known | any(. == $r) | not)]
        | "  rules of frog fix with no C# counterpart: \(unique | length), \(length) applications"'

    # key, verdict, after C#, after Froglet, rules C#, rules Froglet, reason
    jq -n -r --slurpfile cs "$cs" --slurpfile fl "$fl" --rawfile map "$COUNTERPARTS" "$JQ_KEY $JQ_ROWS"'
        (rows | map(select(.[2] == "certain")) | map({(.[0]): .[1]}) | add // {}) as $pair
        | ($pair | [.[]]) as $paired
        | ($fl | map({(key): .}) | add // {}) as $flat
        | $cs[] as $c
        | ($flat[$c | key]) as $f
        | select($f != null)
        | [$c.applications[].rule] as $cr
        | [$f.applications[].rule] as $fr
        | ($cr | map(select($pair[.] == null)) | unique) as $csOnly
        | ($fr | map(select(. as $r | $paired | any(. == $r) | not)) | unique) as $flOnly
        | ($cr | map($pair[.] // empty) | unique) as $crPaired
        | ($fr | map(select(. as $r | $paired | any(. == $r))) | unique) as $frPaired
        | ($c.after == "passed") as $cp
        | ($f.after == "passed") as $fp
        | (if $cp == $fp and ($csOnly | length) == 0 and ($flOnly | length) == 0 and $crPaired == $frPaired then "same"
           elif $cp and ($fp | not) and ($csOnly | length) > 0 then "explained"
           elif $fp and ($cp | not) and ($flOnly | length) > 0 then "explained"
           elif $cp == $fp and (($csOnly | length) > 0 or ($flOnly | length) > 0) then "explained"
           else "unexplained" end) as $verdict
        | [($c | key), $verdict, $c.after, $f.after, ($cr | unique | join(",")), ($fr | unique | join(",")),
           ([(if ($csOnly | length) > 0 then "C# box only: " + ($csOnly | join(", ")) else empty end),
             (if ($flOnly | length) > 0 then "frog fix only: " + ($flOnly | join(", ")) else empty end)] | join("; "))]
        | map(if . == "" then "-" else . end)
        | @tsv' > "$TEST_WORK/$name.attempts.tsv"
    local key verdict after1 after2 rules1 rules2 reason counted=0 same=0 explained=0
    while IFS=$'\t' read -r key verdict after1 after2 rules1 rules2 reason; do
        total=$((total + 1)); counted=$((counted + 1))
        case "$verdict" in
            same) pass=$((pass + 1)); same=$((same + 1)) ;;
            explained) pass=$((pass + 1)); explained=$((explained + 1))
                if [ "$after1" != "$after2" ]; then echo "    outcome differs: $key: C# $after1, Froglet $after2; $reason"; fi ;;
            *) echo "    UNEXPLAINED: $key: C# $after1 after $rules1, Froglet $after2 after $rules2" ;;
        esac
    done < "$TEST_WORK/$name.attempts.tsv"
    echo "  attempts: $same the same in both boxes, $explained explained by a rule one box lacks, $((counted - same - explained)) unexplained"
}
