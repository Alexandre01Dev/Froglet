#!/usr/bin/env bash
# Build the native subscriber against an existing Tracy checkout. No network access.
set -euo pipefail
if [ "$#" -ne 4 ]; then
    echo "Usage: build.sh TRACY_SOURCE TRACY_CAPTURE FROG_TRACY_EXPORT DESTINATION" >&2
    exit 64
fi
here=$(cd "$(dirname "$0")" && pwd)
source_dir=$(cd "$1" && pwd)
case "$(uname -s)" in
  Darwin)
    link=(-dynamiclib -install_name @rpath/libprofiler.dylib)
    for event in start enter leave stop; do
        link+=("-Wl,-exported_symbol,_frog_profiler_${event}_v1")
    done
    suffix=dylib ;;
  Linux) link=(-shared -ldl "-Wl,--version-script=$here/native/exports.map"); suffix=so ;;
  *) echo "Use a macOS or Linux toolchain." >&2; exit 1 ;;
esac
test -s "$source_dir/public/TracyClient.cpp"
version="$source_dir/public/common/TracyVersion.hpp"
for part in 'Major = 0;' 'Minor = 14;' 'Patch = 1;'; do
    grep -qF "$part" "$version" || { echo "Expected Tracy 0.14.1." >&2; exit 1; }
done
for tool in "$2" "$3"; do
    [[ -f "$tool" && -x "$tool" ]] || { echo "Missing executable: $tool" >&2; exit 1; }
done
mkdir -p "$4"
"${CXX:-c++}" -std=c++20 -O2 -pthread -fPIC -fvisibility=hidden -DTRACY_ENABLE \
    -DTRACY_MANUAL_LIFETIME -DTRACY_DELAYED_INIT -DTRACY_ONLY_LOCALHOST -DTRACY_NO_BROADCAST \
    -DTRACY_NO_CODE_TRANSFER -DTRACY_NO_SYSTEM_TRACING -DTRACY_NO_SAMPLING -DTRACY_ONLY_IPV4 \
    -DTRACY_NO_CRASH_HANDLER -DTRACY_NO_FRAME_IMAGE \
    -ffile-prefix-map="$here=Packages/canon/tracy-profiler" -ffile-prefix-map="$source_dir=tracy" \
    -I"$source_dir/public" "$here/native/profiler.cpp" "$source_dir/public/TracyClient.cpp" \
    "${link[@]}" -o "$4/libprofiler.$suffix"
cp "$2" "$4/tracy-capture"
cp "$3" "$4/frog-tracy-export"
