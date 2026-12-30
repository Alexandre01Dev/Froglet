#!/usr/bin/env bash
# Build the opt-in adapter and the user's own Tracy client into one library.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
source_dir=${1:?Name a local Tracy 0.14.1 checkout}
dest=${2:?Name the application native folder}
case "$(uname -s)" in
  Darwin) flags=(-dynamiclib -install_name @rpath/libfrog_tracy.dylib); suffix=dylib ;;
  Linux) flags=(-shared -fPIC -ldl); suffix=so ;;
  *) echo "Use a macOS or Linux toolchain." >&2; exit 1 ;;
esac
test -s "$source_dir/public/TracyClient.cpp"
version="$source_dir/public/common/TracyVersion.hpp"
for part in 'Major = 0;' 'Minor = 14;' 'Patch = 1;'; do
    grep -qF "$part" "$version" || { echo "Expected Tracy 0.14.1." >&2; exit 1; }
done
mkdir -p "$dest"
"${CXX:-c++}" -std=c++20 -O2 -pthread -DTRACY_ENABLE -DTRACY_ONLY_LOCALHOST -DTRACY_NO_BROADCAST \
    -DTRACY_NO_CODE_TRANSFER -DTRACY_NO_SYSTEM_TRACING -DTRACY_NO_SAMPLING -DTRACY_ONLY_IPV4 \
    -ffile-prefix-map="$here=Packages/tracy" -ffile-prefix-map="$source_dir=tracy" \
    -I"$source_dir/public" "$here/native/client.cpp" "$source_dir/public/TracyClient.cpp" \
    "${flags[@]}" -o "$dest/libfrog_tracy.$suffix"
