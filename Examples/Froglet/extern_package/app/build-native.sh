#!/bin/sh
# Builds the C library this program calls, for this machine, with cc.
set -e
cd "$(dirname "$0")/native"
if [ "$(uname)" = Darwin ]; then
    "${CC:-cc}" -O2 -Wall -Werror -dynamiclib -o libtally.dylib tally.c
else
    "${CC:-cc}" -O2 -Wall -Werror -shared -fPIC -o libtally.so tally.c
fi
