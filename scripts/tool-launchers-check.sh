#!/usr/bin/env bash
# Checks the Unix launchers of `frog tool install` (Docs/PACKAGES.md, "Command-line tools") end to end: a package with
# a command is published to a folder registry, installed into a throwaway FROG_HOME, and its launcher is run under
# every shell found here (sh, dash, bash, zsh, ksh) with arguments a shell would mangle if it re-read them. Each must
# reach the command exactly, one argument per word, and the command's Int must be the exit code. Also: a command named
# like a program on PATH is refused, and `--as` installs it under another name.
#
#   scripts/tool-launchers-check.sh            # builds Tools/FrogCli (Debug) first
#   FROG="path/to/frog" scripts/tool-launchers-check.sh
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
export FROG_HOME="$WORK/home"
export NO_COLOR=1

if [[ -z "${FROG:-}" ]]; then
    dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -m:2 -nologo -v q >/dev/null
    FROG_DLL="$(ls "$REPO"/Tools/FrogCli/bin/Debug/net*/frog.dll | head -1)"
    frog() { dotnet "$FROG_DLL" "$@"; }
else
    frog() { "$FROG" "$@"; }
fi

failures=0
fail() { echo "FAIL: $*" >&2; failures=$((failures + 1)); }

mkdir -p "$WORK/pkg" "$WORK/registry"
cat > "$WORK/pkg/project.pad" <<'EOF'
project alice.argv {
    version = "1.0.0"
    froglet = "0.1"
    description = "Prints its arguments"
    license = "MIT"
    include std
    commands { argv = main }
}
EOF
cat > "$WORK/pkg/argv.flet" <<'EOF'
export fun main(args: List<String>): Int {
    for (word in args) { print("[" + word + "]") }
    return args.length
}
EOF
(cd "$WORK/pkg" && frog publish --registry "$WORK/registry" --plain >/dev/null)
(cd "$WORK" && frog tool install alice.argv --registry "$WORK/registry" --allow-new --plain >/dev/null)

launcher="$FROG_HOME/bin/argv"
[[ -x "$launcher" ]] || fail "no executable launcher at $launcher"
grep -q '^# frog tool launcher' "$launcher" || fail "the launcher lacks frog's marker"
if grep -qiE 'token|password|secret' "$launcher"; then fail "the launcher holds something secret-looking"; fi

args=('a b' '' '"q"' "it's" '$HOME' '*' '\back\' $'new\nline' '--' '-x' '--plain' 'é 漢' '%PATH%' '!x' '`id`' '$(id)' ';' '|' '&')
expected=""
for word in "${args[@]}"; do expected+="[$word]"$'\n'; done

for shell in sh dash bash zsh ksh; do
    command -v "$shell" >/dev/null || { echo "skip: $shell not installed"; continue; }
    set +e
    output="$("$shell" "$launcher" "${args[@]}")"
    code=$?
    set -e
    [[ "$output"$'\n' == "$expected" ]] || fail "$shell: the arguments changed on the way:"$'\n'"$output"
    [[ $code -eq ${#args[@]} ]] || fail "$shell: exit code $code, expected ${#args[@]}"
    echo "ok: $shell"
done
# Started directly, through its shebang.
set +e
output="$("$launcher" "${args[@]}")"; code=$?
set -e
[[ "$output"$'\n' == "$expected" && $code -eq ${#args[@]} ]] || fail "direct: arguments or exit code differ"
echo "ok: direct"

# A name already on PATH is refused, and --as renames it.
mkdir -p "$WORK/path"
printf '#!/bin/sh\n' > "$WORK/path/argv2"; chmod +x "$WORK/path/argv2"
sed -i.bak 's/commands { argv = main }/commands { argv2 = main }/; s/"1.0.0"/"1.0.1"/' "$WORK/pkg/project.pad"
sed -i.bak 's/alice.argv/alice.argvtwo/' "$WORK/pkg/project.pad"; mv "$WORK/pkg/argv.flet" "$WORK/pkg/argvtwo.flet"
(cd "$WORK/pkg" && frog publish --registry "$WORK/registry" --plain >/dev/null)
set +e
refused="$(cd "$WORK" && PATH="$WORK/path:$PATH" frog tool install alice.argvtwo --registry "$WORK/registry" --allow-new --plain 2>&1)"; code=$?
set -e
[[ $code -ne 0 && "$refused" == *"$WORK/path/argv2"* ]] || fail "a name on PATH was not refused: $refused"
[[ ! -e "$FROG_HOME/bin/argv2" ]] || fail "a refused install left a launcher"
(cd "$WORK" && PATH="$WORK/path:$PATH" frog tool install alice.argvtwo --registry "$WORK/registry" --allow-new --plain --as argv2=argv-two >/dev/null)
[[ "$("$FROG_HOME/bin/argv-two" x)" == "[x]" ]] || fail "--as: the renamed launcher does not run"
echo "ok: shadowing and --as"

frog tool uninstall alice.argv alice.argvtwo --plain >/dev/null
[[ ! -e "$launcher" && ! -e "$FROG_HOME/bin/argv-two" ]] || fail "uninstall left launchers"
echo "ok: uninstall"

if [[ $failures -ne 0 ]]; then
    echo "$failures failure(s)" >&2
    exit 1
fi
echo "all launcher checks passed"
