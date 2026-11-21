#!/usr/bin/env bash
# Builds the standalone `frog`: one executable per platform that embeds the .NET runtime, so the people
# who run it need nothing installed. Output: artifacts/frog/<rid>/frog (frog.exe on Windows), a
# ready-to-share archive next to it with its .sha256, and the two install scripts: artifacts/frog/ is
# then exactly what a release offers for download (installer/frog/install.sh reads it from there).
#
#   Tools/FrogCli/publish.sh                 # the platform of this machine
#   Tools/FrogCli/publish.sh osx-arm64 linux-x64 win-x64
#   Tools/FrogCli/publish.sh all             # osx-arm64 osx-x64 linux-x64 linux-arm64 win-x64 win-arm64
#
# Building needs the .NET SDK; running the result does not.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
OUT="$REPO/artifacts/frog"

host_rid() {
    local os arch
    case "$(uname -s)" in
        Darwin) os=osx ;;
        Linux) os=linux ;;
        MINGW*|MSYS*|CYGWIN*) os=win ;;
        *) echo "unknown OS $(uname -s)" >&2; exit 1 ;;
    esac
    case "$(uname -m)" in
        arm64|aarch64) arch=arm64 ;;
        x86_64|amd64) arch=x64 ;;
        *) echo "unknown architecture $(uname -m)" >&2; exit 1 ;;
    esac
    echo "$os-$arch"
}

rids=("$@")
if [[ ${#rids[@]} -eq 0 ]]; then
    rids=("$(host_rid)")
elif [[ "${rids[0]}" == "all" ]]; then
    rids=(osx-arm64 osx-x64 linux-x64 linux-arm64 win-x64 win-arm64)
fi

for rid in "${rids[@]}"; do
    staging="$OUT/.staging-$rid"
    rm -rf "$staging" "$OUT/$rid"
    echo "frog → $rid"
    dotnet publish "$REPO/Tools/FrogCli/FrogCli.csproj" -c Release -r "$rid" \
        -p:SkipNativeEngineBuild=true -o "$staging" -nologo -v q >/dev/null
    mkdir -p "$OUT/$rid"
    exe="frog"
    [[ "$rid" == win-* ]] && exe="frog.exe"
    # The single file is the whole tool; symbols and docs of the referenced libraries stay behind.
    cp "$staging/$exe" "$OUT/$rid/$exe"
    rm -rf "$staging"
    if [[ "$rid" == win-* ]]; then
        (cd "$OUT/$rid" && zip -q -9 "../frog-$rid.zip" "$exe")
        archive="frog-$rid.zip"
    else
        chmod +x "$OUT/$rid/$exe"
        tar -C "$OUT/$rid" -czf "$OUT/frog-$rid.tar.gz" "$exe"
        archive="frog-$rid.tar.gz"
    fi
    # The installers check this before installing; the format is the one `shasum -c` reads.
    (cd "$OUT" && { shasum -a 256 "$archive" 2>/dev/null || sha256sum "$archive"; } > "$archive.sha256")
    size=$(du -h "$OUT/$rid/$exe" | cut -f1)
    packed=$(du -h "$OUT/$archive" | cut -f1)
    echo "   $OUT/$rid/$exe ($size), archive $archive ($packed)"
done

cp "$REPO/installer/frog/install.sh" "$REPO/installer/frog/install.ps1" "$OUT/"
echo "   $OUT/install.sh, $OUT/install.ps1"
