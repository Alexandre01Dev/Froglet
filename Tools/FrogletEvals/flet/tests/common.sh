# Shared settings of the test scripts. Each can be overridden from the environment:
#   FROG            the frog that grades (--frog); default: the repository's C# frog when built, else frog on PATH
#   FROG_EVALS_HOST the frog that runs the harness itself; default: FROG
#   CSHARP_EVALS    the C# harness to compare with (Froglet.Evals.dll); default: the repository's build
#   TEST_WORK       where the tests write; default: a new folder under ${TMPDIR:-/tmp}
TESTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
FLET="$(dirname "$TESTS")"
EVALS="$(dirname "$FLET")"
REPO="$(cd "$EVALS/../.." && pwd -P)"
SUITES="$EVALS/suites"
if [ -z "${FROG:-}" ]; then
    if [ -x "$REPO/Tools/FrogCli/bin/Debug/net10.0/frog" ]; then FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"; else FROG=frog; fi
fi
export FROG_EVALS_HOST="${FROG_EVALS_HOST:-$FROG}"
CSHARP_EVALS="${CSHARP_EVALS:-$EVALS/bin/Debug/net10.0/Froglet.Evals.dll}"
if [ -z "${TEST_WORK:-}" ]; then TEST_WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-evals-tests.XXXXXX")"; fi
mkdir -p "$TEST_WORK"

flet_evals() { "$FLET/frog-evals" "$@"; }
csharp_evals() { dotnet "$CSHARP_EVALS" "$@"; }

# A results.jsonl without the fields that hold times, sorted (parallel runs finish in any order).
stable_results() { sed -E 's/,"elapsedMs":[-0-9.Ee+]+//g' "$1" | sort; }

# A profile of the fake model: fake_profile <file> <name> <mode> <suite> [timeout] [seconds] [log]
fake_profile() {
    printf '{"name": "%s", "kind": "command", "command": ["bash", "%s", "%s", "%s", "%s", "%s"], "stdin": "{prompt}", "timeoutSeconds": %s}\n' \
        "$2" "$TESTS/fake/fake.sh" "$3" "$4" "${6:-0}" "${7:-}" "${5:-60}" > "$1"
}

# Prints each line of standard input after the seconds since the epoch at which it arrived.
stamp_lines() { while IFS= read -r line; do printf '%s %s\n' "$(date +%s.%N)" "$line"; done; }

# The seconds between the run's header line and its "Written:" line, in a stamped log.
run_seconds() { awk '/ attempts → /{s=$1} /^[0-9.]+ Written: /{e=$1} END{printf "%.1f", e-s}' "$1"; }
