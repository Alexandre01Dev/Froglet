#!/usr/bin/env bash
# `frog examples check` in the frog written in Froglet, against the C# frog's answers (tests/cli/examples.txt): folders,
# manifests and Markdown pages, what each example must give, the reports, and the refusals. A line on the time is left out, and
# so are the fields of a JSON report that depend on the runner (its messages' words, instructions, timings). The new frog's own
# answers, for the tier il it does not have, are checked at the end.
#
#   Tools/FrogCliSelfHost/tests/CliExamples.sh <frog> <work folder> [--write]      (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" examples "$@"
quiet() { sed -e 's/^  [0-9.]* m\{0,1\}s$/  (time)/' "$said" > "$work/quiet" && cp "$work/quiet" "$said"; }

example() { # example <folder> <main.flet> <example.json or -> <expected.txt or ->
    mkdir -p "$1"; printf '%s' "$2" > "$1/main.flet"
    [ "$3" = - ] || printf '%s' "$3" > "$1/example.json"
    [ "$4" = - ] || printf '%s' "$4" > "$1/expected.txt"
}
example good/hello 'print("Hello");
print(1 + 2);
' - 'Hello
3
'
example good/two 'import helper.{twice};
print(twice(21));
' '{"id":"two-files"}' '42'
printf 'export fun twice(n: Int): Int { return n + n; }\n' > good/two/helper.flet
example good/refused 'var score = 3;
print(scor);
' '{"expectCodes":["FLET1202"],"expectExit":1}' -
example good/fails 'print("before");
List<Int> xs = [];
print(xs[3]);
' '{"expectExit":2}' 'before'
example good/unrun 'print("x");' '{"run":false,"reason":"Only shown."}' -
example good/native 'print("n");' '{"tiers":["vm","native"]}' 'n'
example bad/output 'print("one");
print("two");
' - 'one
three
'
example bad/exit 'print(1);' '{"expectExit":2}' -
example bad/code 'print(1);' '{"expectCodes":["FLET1202"]}' -
example bad/field 'print(1);' '{"zap":1}' -
example bad/tier 'print(1);' '{"tiers":["jvm"]}' -
example bad/cap 'print(1);' '{"caps":["zap"]}' -
example bad/loop 'var n = 0;
while (true) { n = n + 1; if (n > 9) { n = 0; } }
' '{"budget":1000,"expectExit":2,"expectCodes":["FLET5001"]}' -
mkdir -p pages many
cat > pages/guide.md <<'P'
# Guide

```froglet run
print("from a page");
```

```output
from a page
```

```froglet
not run at all
```

```froglet run expect=FLET1202 exit=1
print(nope);
```

~~~froglet run norun
print("shown");
~~~

```froglet run zap
print(1);
```
P
printf '{"format":"coderun-examples/1","examples":[{"id":"m1","files":{"main.flet":"print(7);"},"expected":"7"},{"id":"m2","files":{"main.flet":"print(8);"},"expected":"9"},{"id":"m3"}]}' > many/coderun-examples.json

f examples
f examples zap
f examples check good --tiers zap
f examples check good --tiers ,
f examples check good
f examples check good/hello
f examples check bad
f examples check pages
f examples check many
f examples check many/coderun-examples.json
f examples check good --tiers native
f examples check nowhere
mkdir empty
f examples check empty
quiet
if [ "$mode" != "--write" ]; then
    example il/one 'print(1);' '{"tiers":["il"]}' '1'
    "$frog" examples check il > "$work/il.out" 2>&1
    grep -qF 'one il skipped: this frog has no IL tier' "$work/il.out" && echo "ok   the tier il is skipped, and said" || { echo "FAIL the tier il is skipped, and said"; cat "$work/il.out"; }
    "$frog" examples check good/hello --json > "$work/json.out" 2>&1
    grep -qF '"status": "passed"' "$work/json.out" && grep -qF '"format": "coderun-check/1"' "$work/json.out" && echo "ok   --json" || { echo "FAIL --json"; cat "$work/json.out"; }
    for kind in compile run; do
        meta='{}'
        if [ "$kind" = compile ]; then meta='{"run":false,"reason":"Needs a native library."}'; fi
        example "foreign/$kind" 'extern "m" fun cos(x: Float): Float
print(cos(0.0));
' "$meta" -
        printf 'project example {\n    include std\n    native m\n}\n' > "foreign/$kind/project.pad"
    done
    "$frog" examples check foreign/compile foreign/run good/hello --json > "$work/foreign.json" 2> "$work/foreign.err"
    if [ "$?" != 1 ] || ! python3 -I - "$work/foreign.json" <<'PY'
import json, sys
with open(sys.argv[1]) as stream:
    report = json.load(stream)
assert report["format"] == "coderun-check/1"
rows = report["examples"]
assert [item["status"] for item in rows] == ["compiled", "failed", "passed"]
assert "CCMEL04" in rows[1]["detail"]
PY
    then
        cat "$work/foreign.json"
        exit 1
    fi
    echo "ok   compile-only extern, VM refusal and subsequent run in one JSON report"
    python3 -I "$tests/example_descriptions.py" "$frog" "$work/descriptions" || exit 1
    python3 -I "$tests/example_diagnostics.py" "$frog" "$work/diagnostics" || exit 1
    python3 -I "$tests/example_modules.py" "$frog" "$work/modules" || exit 1
    python3 -I "$tests/example_projects.py" "$frog" "$work/projects" || exit 1
    python3 -I "$tests/example_json.py" "$frog" "$work/json" || exit 1
fi
finish
