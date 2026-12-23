#!/usr/bin/env bash
# `frog config` in the frog written in Froglet, against the C# frog's answers (tests/cli/config.txt): list, get, set, unset,
# add, remove, apply and schema, their refusals, and the project.pad they leave, comments and layout kept.
#
#   Tools/FrogCliSelfHost/tests/CliConfig.sh <frog> <work folder> [--write]        (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" config "$@"

cat > project.pad <<'P'
// My project.
project ada.pond {
    version = "0.2.0"   // the version
    description = "A pond"
    license = "MIT"
    authors = ["Ada", "Bob \"the\" frog"]

    startup = "main.flet"
    include std
    forbid net, process
    forbid module std.process
    capability env HOME, "FROG_*"
    capability camera "Why."
    dependencies {
        json = "^1.2.0"   // parsing
    }
    app { id = "org.ada.pond", title = "Pond" }
}
P
echo 'print(1);' > main.flet

f config
f config list --advanced
f config list --json
f project get license
f config get forbid --json
f config get dependencies --json
f config get nope
f config get lic
f config get
f config set version 1.x
f config set platforms desktop,plan9
f config set version 0.3.0
f config set authors Ada, Zed
f config add forbid env
f config remove forbid net
f config unset forbid.module
f config set app.id 'bad id'
f config set app.orientation portrait
f config unset app.id
f config unset app.title
shows project.pad
f config unset app.orientation
f config set grant net api.example.org:443 env HOME
f config unset name
f config set edition strict
f config add languages toy
f config add languages toy
f config remove languages toy
f config set mods.game pond
f config set homepage 'x"y'
f config set description 'A "big" $pond'
f config set targets vm,native,vm
f config add license MIT
f config set keywords none
f config set
f config zap
f config set registry http://x
input='[{"id":"license","op":"set","value":{"text":"Apache-2.0"}},{"id":"forbid","op":"add","item":"ffi"},{"id":"keywords","op":"set","value":{"items":["pond","frog"]}}]' f config apply
input='{"changes":[{"id":"license","op":"unset"}]}' f config apply --json
input='[{"id":"license","op":"zap"}]' f config apply
input='[{"id":"license","op":"set"}]' f config apply
input='[{"id":"license","op":"set","value":{"txt":"a"}}]' f config apply
input='{"change":[]}' f config apply
shows project.pad
tree .
shows .froglet/languages/toy/language.json .froglet/languages/toy/corpus/expect.json .froglet/languages/toy/corpus/example.toy

mkdir -p ../tight ../old ../none
cd ../tight
printf 'project tight { version = "0.1.0", license = "MIT" }\r\n' > project.pad
f config set description 'On one line'
f config unset license
shows project.pad
printf 'project empty {\n}\n' > project.pad
f config set targets native
f config set app.id org.ada.empty
f config add dependencies.x y
shows project.pad
printf 'project broken {\n    version = 1.2.0\n    zap = \n}\n' > project.pad
f config
cd ../old
printf 'name ecs\nversion 0.1.0\n' > project.pad
f config get name
cd ../none
f config
f config --root ../p get startup
f config schema
finish
