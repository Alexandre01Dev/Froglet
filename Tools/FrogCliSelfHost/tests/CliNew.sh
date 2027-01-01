#!/usr/bin/env bash
# `frog new` and `frog init` with the options of the C# frog, in the frog written in Froglet, against the C# frog's answers
# (tests/cli/new.txt): what they say, every file they write, and what they refuse. The C# frog does not write the `features`
# line of project.pad, nor the `capability` of a site that `--kind site` makes: the transcript has them by hand, to put back
# after a --write, and so the first version of a project, 0.0.1 here (the C# frog said 0.1.0).
#
#   Tools/FrogCliSelfHost/tests/CliNew.sh <frog> <work folder> [--write]           (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" new "$@"

all() { local each; for each in $(cd "$1" && find . -type f | LC_ALL=C sort); do shows "$1/$each"; done; }

f new ada.pond --kind app
all pond
f new ada.nets --kind lib --license none --description 'Nets and "knots"'
all nets
f new "My Game" --kind game --targets vm,native --platforms desktop --forbid net,process --ui
all "My Game"
f new ada.site --template web
all site
f new ada.kit --kind pack --license Apache-2.0
all kit
f new ada.toy --kind language --extension .ty
all toy
f new ada.pond --kind app
f new pond --kind lib
f new ada.count --template example:fletx-counter --json
f new ada.other --template example:zap
f new ada.other --template core:game --json
f new ada.x --kind zap
f new ada.x --kind app --template app
f new ada.x --lib --template app
f new ada.x --lib --json
f new ada.y --targets vm,zap
f new ada.y --targets none
f new ada.y --license 'no license'
f new ada.y --forbid zap
f new Ada.Y --kind app
f new ada.y --kind pack --ui
f new ada.y --kind pack --forbid net
f new ada.y --ui --no-ui
f new ada.y --dep 'no package' --kind app
f new std.y --kind app
f new a b --kind app
f new --kind app
f new language frogling
f new language frogling
f new language Bad
f new language moss
tree .froglet
input='{"name":"ada.form","kind":"lib","license":null,"description":"By a form","targets":["vm","native"]}' f new --from-json
shows form/project.pad
input='{"name":"ada.based"}' f new here --from-json --base-dir sub --json
input='{"name":"ada.z","zap":1}' f new --from-json
input='{"kind":"lib"}' f new --from-json
input='{"name":"ada.z","targets":"vm"}' f new --from-json
input='{"name":"ada.z","dependencies":["git+https://x/y@v1"]}' f new --from-json
input='[]' f new --from-json

f init one
all one
f init two --template lib
f init two
mkdir three; echo 'print(1);' > three/other.flet; printf 'build/' > three/.gitignore
f init three --template web
shows three/project.pad three/.gitignore
f init three/deep/er --template pack
all three/deep
mkdir four; echo 'print(1);' > four/main.flet; printf 'x\n.frog\n' > four/.gitignore
f init four --lib
shows four/project.pad four/.gitignore
mkdir five; echo 'print(1);' > five/main.flet
f init five --template pack
f init five --template zap
f init five --template web
shows five/project.pad
cd one
f init
finish
