#!/usr/bin/env bash
# Froglet <-> Apache Fory XLang interoperability test, against the official Python library.
#
#   python3 -m pip install pyfory        # once: the Apache Fory Python library
#   Tools/ForyInterop/interop.sh         # from the repository root
#
# 1. pyfory writes one XLang message per case (python/<case>.bin);
# 2. Froglet decodes each one on the VM and on typed IL and checks the value, then writes its own messages
#    (froglet/<case>.bin, and froglet/int@guide.bin with the implementation-guide header byte);
# 3. pyfory decodes Froglet's messages and checks them.
# Every case prints PASS or FAIL with its bytes. Exit status 0 means every case passed both ways.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
python="${PYTHON:-python3}"
work="$(mktemp -d "${TMPDIR:-/tmp}/fory-interop.XXXXXX")"
trap 'rm -rf "$work"' EXIT

if ! "$python" -c "import pyfory" 2>/dev/null; then
    echo "pyfory is not installed for $python. Install it with:" >&2
    echo "    $python -m pip install pyfory" >&2
    exit 2
fi
echo "pyfory $("$python" -c 'import pyfory; print(getattr(pyfory, "__version__", "?"))')"

echo "== Python writes"
"$python" "$root/Tools/ForyInterop/peer.py" write "$work"

echo "== Froglet reads (VM and IL), then writes"
FORY_INTEROP_DIR="$work" dotnet test "$root/Tests/Froglet.Tests/Froglet.Tests.csproj" \
    -p:SkipNativeEngineBuild=true --filter "FullyQualifiedName~ForyInteropTests" \
    --logger "console;verbosity=detailed" -nologo | grep -E "PASS|FAIL|Passed|Failed|réussite|échec" || true
[ -f "$work/froglet.ok" ] || { echo "Froglet could not read every Python message (see FAIL above)." >&2; froglet_failed=1; }

echo "== Python reads"
"$python" "$root/Tools/ForyInterop/peer.py" read "$work" && python_failed=0 || python_failed=1

if [ "${froglet_failed:-0}" = 0 ] && [ "$python_failed" = 0 ]; then
    echo "Interoperability: every case passed both ways."
else
    echo "Interoperability: failures above." >&2
    exit 1
fi
