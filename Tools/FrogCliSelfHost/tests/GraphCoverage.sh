#!/usr/bin/env bash
# GraphCoverage.sh <native frog> <scratch folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
unset PYTHONOPTIMIZE
python3 -B "$here/GraphSources.py"
python3 -B "$here/GraphCoverage.py"
python3 -B "$here/GraphHosts.py"
python3 -B "$here/GraphStates.py"
python3 -B "$here/GraphTraceTests.py"
python3 -B "$here/GraphRelease.py" --control
python3 -B "$here/GraphRelease.py"
python3 -B "$here/GraphRelease.py" --mode NONEMPTY
python3 -B "$here/GraphRelease.py" --mode CAPTURES --workers
python3 -B "$here/GraphProbe.py"
python3 -B "$here/GraphLibProbe.py"
python3 -B "$here/GraphAllocator.py" "$1" "$2"
python3 -B "$here/GraphWarnings.py" "$1" "$2"
python3 -B "$here/GraphErrors.py" "$1" "$2"
python3 -B "$here/GraphReserve.py" "$1" "$2"
python3 -B "$here/GraphPlain.py" "$1" "$2"
python3 -B "$here/GraphAbi.py" "$1" "$2"
python3 -B "$here/GraphCallbacks.py" "$1" "$2"
python3 -B "$here/GraphRetained.py" "$1" "$2"
python3 -B "$here/GraphCaptures.py" "$1" "$2"
python3 -B "$here/GraphPressure.py" "$1" "$2"
python3 -B "$here/GraphWorkers.py" "$1" "$2"
python3 -B "$here/GraphChildren.py" "$1" "$2"
python3 -B "$here/variants/LibVariants.py" "$1" "$2"
python3 -B "$here/GraphLists.py" "$1" "$2"
python3 -B "$here/GraphRings.py" "$1" "$2"
python3 -B "$here/GraphCascades.py" "$1" "$2"
python3 -B "$here/GraphLanguages.py" "$1" "$2" 7 --probe
python3 -B "$here/GraphPrograms.py" "$1" "$2" --probe
python3 -B "$here/GraphVm.py" "$1" "$2" 129
python3 -B "$here/FletobjRegions.py"
