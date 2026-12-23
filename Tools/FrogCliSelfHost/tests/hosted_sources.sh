#!/usr/bin/env bash
# The sources of the frog written in Froglet as the C# frog runs them on its IL tier, for the scripts of this folder and
# of Tools/FletSelfHost/tests that call Cli.Commands.runCli from a small program of theirs: the tree assemble.sh makes,
# with the files and variables its project.pad must grant there. The native frog has the rights of whoever starts it.
#
#   bash Tools/FrogCliSelfHost/tests/hosted_sources.sh <folder>      # the folder is replaced
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
src=${1:?usage: hosted_sources.sh <folder>}
bash "$here/../assemble.sh" "$src" > /dev/null
rm -rf "$src/tests"
awk '{ print }
    /^    capability process / {
        print "    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, FROG_AI_HOME, FROG_FORMAT, FROG_JOBS, HOME, INCLUDE, PATH, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD, FROG_STEP_JOBS"
        print "    capability fs \"/\""
    }' "$src/project.pad" > "$src/project.pad.new"
mv "$src/project.pad.new" "$src/project.pad"
