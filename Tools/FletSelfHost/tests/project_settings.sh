#!/usr/bin/env bash
# Proves that the compiler written in Froglet reads the settings of a project.pad that say how its program is built and run
# (`parallel`, `allocator`, `hybrid`, `targets`, `blackbox`, `commands`, `sandbox`, `json-errors`) as the C# frog does, and
# that `parallel = off` gives std.cpuCount() 1. project-settings/answers.txt holds the C# frog's answers: `== ` and the lines
# of a project block (or, after a `|`, of a project.pad in lines), then each message `frog check` gives, none when it accepts.
#
#   Tools/FletSelfHost/tests/project_settings.sh <frog> <work folder>
#
# One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: project_settings.sh <frog> <work folder>}
work=${2:?usage: project_settings.sh <frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/settings"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
cd "$work/settings"
echo 'print(std.cpuCount());' > main.flet

check() { # check <case>: compares $work/want with what frog check says of project.pad
    timeout 300 "$frog" check --no-fix main.flet > "$work/out" 2>&1
    sed -n 's/^error FLET[0-9]*: //p' "$work/out" > "$work/got"
    total=$((total + 1))
    if diff "$work/got" "$work/want" > "$work/diff"; then passed=$((passed + 1))
    else echo "FAIL $1: $(head -3 "$work/diff" | tr '\n' ' ')"; fi
}

name=""
while IFS= read -r line; do
    case $line in
        "== "*)
            if [ -n "$name" ]; then check "$name"; fi
            name=${line#== }
            : > "$work/want"
            case $name in
                "|"*) printf 'name settings\nversion 1.0.0\ninclude std\n%s\n' "${name#|}" > project.pad;;
                *) printf 'project settings {\n    version = "1.0.0"\n    include std\n    %s\n}\n' "$name" > project.pad;;
            esac;;
        *) echo "$line" >> "$work/want";;
    esac
done < "$here/project-settings/answers.txt"
check "$name"

printf 'project settings {\n    include std\n    parallel = off\n}\n' > project.pad
timeout 1200 "$frog" run main.flet > "$work/got" 2>&1
total=$((total + 1))
if [ "$(cat "$work/got")" = 1 ]; then passed=$((passed + 1)); else echo "FAIL parallel-off: $(head -1 "$work/got")"; fi

# `flint.results`, what `frog new` writes, needs no descriptor; without the line nothing changes, and a name of flint the
# compiler does not have is refused. A project's descriptor of the same name is the one that holds.
results() { # results <case> <exit code> <what is said>: frog check of a Result that nothing reads
    timeout 300 "$frog" check --no-fix main.flet > "$work/out" 2>&1; status=$?
    total=$((total + 1))
    if [ $status = "$2" ] && grep -qF -- "$3" "$work/out"; then passed=$((passed + 1)); else echo "FAIL $1: exit $status, $(head -2 "$work/out" | tr '\n' ' ')"; fi
}
printf 'fun save(): Result<Int, String> { return Ok(1); }\nsave();\n' > main.flet
printf 'project settings {\n    include std\n    features { flint.results = [declarative] }\n}\n' > project.pad
results results-on 1 "error FLINT1006: A Result must be handled or propagated, not discarded."
results results-help 1 "ignore it on purpose with var _ = save();"
printf 'fun save(): Result<Int, String> { return Ok(1); }\nfun all(): Result<Int, String> {\n    save();\n    return Ok(2);\n}\n' > main.flet
results results-write 1 "= write: save()?;"
cat > main.flet <<'EOF'
fun save(): Result<Int, String> { return Ok(1); }
fun maybe(): Result<Int, String>? {
    save();
    return null;
}
fun all(): Result<Int, String> {
    maybe();
    return Ok(2);
}
EOF
results results-nullable 1 "Check for null first, then match the Result"
total=$((total + 1))
if ! grep -qF '= write:' "$work/out"; then passed=$((passed + 1)); else echo "FAIL results-nullable: cannot propagate from or into a nullable Result"; fi
printf 'fun save(): Result<Int, String> { return Ok(1); }\n[1].forEach(x -> save());\n' > main.flet
results results-lambda 1 "ignore it on purpose with { var _ = save(); }"
printf 'fun save(): Result<Int, String> { return Ok(1); }\nvar _ = save();\n[1].forEach(x -> { var _ = save(); });\n' > main.flet
results results-on-purpose 0 OK
printf 'fun save(): Result<Int, String> { return Ok(1); }\nsave();\n' > main.flet
printf 'project settings {\n    include std\n}\n' > project.pad
results results-off 0 OK
printf 'project settings {\n    include std\n    features { flint.result = [declarative] }\n}\n' > project.pad
results results-misspelled 1 "error FLET1601: Feature manifest 'flint.result' is not installed in this host."
echo '{"schemaVersion": 1, "id": "own.rules", "version": "1.0.0", "features": [{"name": "flint.results", "validationRules": ["no-ref"]}]}' > rules.json
printf 'project settings {\n    include std\n    extensions = ["rules.json"]\n    features { flint.results = [declarative] }\n}\n' > project.pad
results results-own 0 OK

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
