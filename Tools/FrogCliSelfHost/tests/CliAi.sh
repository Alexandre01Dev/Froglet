#!/usr/bin/env bash
# `frog ai list`, `export` and `disable` in the frog written in Froglet, against the C# frog's answers (tests/cli/ai.txt), on a
# project whose frog.lock accepted two skills of a package and one of another whose text changed since. The exported skills hold
# a nonce drawn at each export, so their text is not compared: Skills.sh does. Then what this frog refuses: `show` and
# `enable`, which need the review of a skill's text it does not have.
#
#   Tools/FrogCliSelfHost/tests/CliAi.sh <frog> <work folder> [--write]            (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" ai "$@"
if command -v sha256sum > /dev/null; then sum() { sha256sum "$1" | cut -c1-64; }; else sum() { shasum -a 256 "$1" | cut -c1-64; }; fi
package() { # package <name>
    mkdir -p ".frog/packages/$1/ai-skills"
    printf 'project %s {\n    version = "1.0.0"\n    description = "A fixture"\n    license = "MIT"\n    include std\n}\n' "$1" > ".frog/packages/$1/project.pad"
    printf 'export fun one(): Int { return 1; }\n' > ".frog/packages/$1/${1#*.}.flet"
}
skill() { # skill <package> <name> <description> <text>
    printf -- '---\nname: %s\ndescription: %s\n---\n\n# %s\n\n%s\n' "$2" "$3" "$2" "$4" > ".frog/packages/$1/ai-skills/$2.md"
}
entry() { # entry <package> <skills as JSON lines>
    printf '    "%s": {\n      "version": "1.0.0",\n      "integrity": "sha256:1111111111111111111111111111111111111111111111111111111111111111",\n      "froglet": "0.1",\n      "dependencies": {},\n      "aiSkills": {\n%s\n      }\n    }' "$1" "$2"
}

f ai list
printf 'project ada.app {\n    version = "0.1.0"\n    include std\n    dependencies {\n        ada.knots = "^1.0"\n        ada.ropes = "^1.0"\n    }\n}\n' > project.pad
f ai list
package ada.knots; package ada.ropes
skill ada.knots recipes "How to tie knots with ada.knots" "Call the function one first."
skill ada.knots bends "Joining two ropes" "Use a sheet bend."
skill ada.ropes lengths "Choosing a rope" "Longer than you think."
{
    printf '{\n  "formatVersion": 2,\n  "requires": {\n    "ada.knots": "^1.0",\n    "ada.ropes": "^1.0"\n  },\n  "packages": {\n'
    entry ada.knots "        \"bends\": \"sha256:$(sum .frog/packages/ada.knots/ai-skills/bends.md)\",
        \"recipes\": \"sha256:$(sum .frog/packages/ada.knots/ai-skills/recipes.md)\""
    printf ',\n'
    entry ada.ropes "        \"lengths\": \"sha256:$(sum .frog/packages/ada.ropes/ai-skills/lengths.md)\""
    printf '\n  }\n}\n'
} > frog.lock

f ai
f ai zap
f ai list
f ai export --check
f ai export --to agents,zap
f ai export --to agents-md,cursor
tree .
shows AGENTS.md
f ai export
f ai export --check
f ai disable ada.knots/bends
f ai disable ada.knots/bends
f ai disable ada.zap
f ai disable
shows frog.lock
f ai export --to claude
tree .
f ai disable ada.knots
printf '\nOne more line.\n' >> .frog/packages/ada.ropes/ai-skills/lengths.md
f ai export
shows AGENTS.md
tree .
if [ "$mode" != "--write" ]; then
    for verb in show enable; do
        "$frog" ai $verb ada.ropes/lengths > "$work/verb.out" 2>&1
        code=$?
        if [ $code -eq 1 ] && grep -qF 'this frog does not review the text of AI skills yet' "$work/verb.out"; then echo "ok   frog ai $verb is refused, and says why"; else echo "FAIL frog ai $verb is refused, and says why"; cat "$work/verb.out"; fi
    done
fi
finish
