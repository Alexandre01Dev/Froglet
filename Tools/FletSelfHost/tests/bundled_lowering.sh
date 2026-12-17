#!/usr/bin/env bash
# Extensions/ParallelLowering.flet is Bundled/std.parallel/lower.flet compiled into this compiler, behind a header of
# three comment lines (Extensions/FletBundledLowering.flet says why). Exits 1 when the two differ.
#
#   Tools/FletSelfHost/tests/bundled_lowering.sh
set -u
root=$(cd "$(dirname "$0")/../../.." && pwd)
if diff <(tail -n +4 "$root/Tools/FletSelfHost/Extensions/ParallelLowering.flet") "$root/Bundled/std.parallel/lower.flet" > /dev/null; then
    echo "Extensions/ParallelLowering.flet is Bundled/std.parallel/lower.flet"
else
    echo "Extensions/ParallelLowering.flet differs from Bundled/std.parallel/lower.flet: copy the package's file again." >&2
    exit 1
fi
