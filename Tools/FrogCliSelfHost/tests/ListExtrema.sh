#!/usr/bin/env bash
# ListExtrema.sh <native frog> <scratch folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
python3 -I "$here/CompactExtrema.py" "$1" "$2"
python3 -I "$here/IntegerExtrema.py" "$1" "$2"
