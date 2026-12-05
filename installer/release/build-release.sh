#!/usr/bin/env bash
# Builds a frog release into one folder: what the Forgejo release frog-v<version> of the froglet repository offers,
# and what installer/frog/install.ps1, install.sh, the Windows setup, the Homebrew formula, `frog setup` and
# `frog update --self` read.
#
#   installer/release/build-release.sh                         # every platform, into artifacts/release/<version>
#   installer/release/build-release.sh --rids "win-x64 linux-x64" --out /tmp/rel
#   installer/release/build-release.sh --froglight win-x64=C:/lf-build/.../froglight.exe --vsix path/to.vsix
#
# The folder then holds, for each runtime identifier (win-x64 linux-x64 linux-arm64 osx-arm64 osx-x64 by default):
#   frog-<rid>.zip|.tar.gz          the standalone frog (it embeds the .NET runtime)
#   froglet-lsp-<rid>.zip|.tar.gz   the standalone language server (no .NET needed either)
#   froglight-<rid>.zip|.tar.gz     FrogLight, for the platforms given with --froglight (built from lilyframe)
# and once:
#   froglet-language-<version>.vsix the VS Code extension (it also carries a portable server for .NET 10 machines)
#   frog-setup-<version>-win-x64.exe the Windows setup (Inno Setup 6, when ISCC is found and win-x64 is built)
#   frog.rb                          the Homebrew formula for the tap, with this release's checksums
#   install.ps1, install.sh          the one-line installers
#   release.json                     the version and the SHA-256 of every file; each file also has its .sha256
#
# Windows archives are .zip, the others .tar.gz: a tarball keeps the execute bit, which a zip made here would lose.
#
# Options
#   --out <dir>                   where to write (emptied first; default artifacts/release/<version>)
#   --rids "<rid> <rid>…"         the platforms to build
#   --froglight <rid>=<file>      a built froglight binary to ship for that platform (repeatable)
#   --vsix <file>                 an already packaged extension instead of `npm run package`
#   --no-vsix, --no-setup         leave the extension or the Windows setup out
#   --iscc <path>                 Inno Setup's compiler (default: ISCC on the PATH, then its per-user and system folders)
#
# Needs the .NET SDK (global.json), Node.js for the extension, Inno Setup 6 on Windows for the setup. Runs in Git Bash
# on Windows, and on Linux or macOS (the Windows setup is then left out). Publishing is a separate step:
# installer/release/publish-release.ps1, on the PC that holds the forge token.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
VERSION="$(sed -n 's/.*const string Text = "\([^"]*\)";.*/\1/p' "$REPO/Froglet.Packages/FrogHttpRegistry.cs" | head -1)"
[[ -n "$VERSION" ]] || { echo "error: FrogVersion.Text not found in Froglet.Packages/FrogHttpRegistry.cs" >&2; exit 1; }
TAG="frog-v$VERSION"

OUT=""
RIDS="win-x64 linux-x64 linux-arm64 osx-arm64 osx-x64"
declare -A FROGLIGHT=()
VSIX=""
WANT_VSIX=yes
WANT_SETUP=yes
ISCC="${ISCC:-}"
while [[ $# -gt 0 ]]; do
    case "$1" in
        --out) OUT="$2"; shift ;;
        --rids) RIDS="$2"; shift ;;
        --froglight)
            [[ "$2" == *=* ]] || { echo "error: --froglight <rid>=<file>" >&2; exit 64; }
            FROGLIGHT["${2%%=*}"]="${2#*=}"; shift ;;
        --vsix) VSIX="$2"; shift ;;
        --no-vsix) WANT_VSIX=no ;;
        --no-setup) WANT_SETUP=no ;;
        --iscc) ISCC="$2"; shift ;;
        -h|--help) sed -n '2,36p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "error: unknown option $1" >&2; exit 64 ;;
    esac
    shift
done
OUT="${OUT:-$REPO/artifacts/release/$VERSION}"

on_windows=no
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) on_windows=yes ;; esac
native_path() { if [[ $on_windows == yes ]]; then cygpath -w "$1"; else echo "$1"; fi; }

# A zip without the zip program: bsdtar makes one (Windows ships it as System32\tar.exe; macOS's tar is bsdtar).
make_zip() { # <archive> <folder> <file>…
    local archive="$1" folder="$2"; shift 2
    rm -f "$archive"
    if command -v zip >/dev/null 2>&1; then
        (cd "$folder" && zip -q -9 -r "$archive" "$@")
    elif [[ -x /c/Windows/System32/tar.exe ]]; then
        (cd "$folder" && /c/Windows/System32/tar.exe -a -c -f "$(native_path "$archive")" "$@")
    elif command -v bsdtar >/dev/null 2>&1; then
        (cd "$folder" && bsdtar -a -c -f "$archive" "$@")
    else
        echo "error: neither zip nor bsdtar is installed to make $archive" >&2; exit 1
    fi
}

make_tarball() { # <archive> <folder> <file>…
    local archive="$1" folder="$2"; shift 2
    if tar --version 2>/dev/null | grep -q 'GNU tar'; then
        # Built on Windows, the files carry no execute bit: the tarball gives it to them.
        # Written through standard output: GNU tar would take the C: of a Windows path for a remote host.
        tar -C "$folder" --owner=0 --group=0 --mode='u+rwx,go+rx' -czf - "$@" > "$archive"
    else
        chmod +x "${@/#/$folder/}"
        tar -C "$folder" -czf - "$@" > "$archive"
    fi
}

package() { # <component> <rid> <folder> <file>…: the archive's name
    local component="$1" rid="$2" folder="$3"; shift 3
    if [[ "$rid" == win-* ]]; then
        make_zip "$OUT/$component-$rid.zip" "$folder" "$@"
        echo "$component-$rid.zip"
    else
        make_tarball "$OUT/$component-$rid.tar.gz" "$folder" "$@"
        echo "$component-$rid.tar.gz"
    fi
}

sha256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi; }

if [[ -n "$(git -C "$REPO" status --porcelain --untracked-files=no)" ]]; then
    echo "warning: the checkout has uncommitted changes; release.json names $(git -C "$REPO" rev-parse --short HEAD), which lacks them." >&2
fi

rm -rf "$OUT"
mkdir -p "$OUT"
STAGE="$OUT/.staging"
export MSBUILDDISABLENODEREUSE=1
echo "frog $VERSION ($TAG) → $OUT"

for rid in $RIDS; do
    exe=""; [[ "$rid" == win-* ]] && exe=".exe"

    echo "  frog → $rid"
    rm -rf "$STAGE"
    dotnet publish "$REPO/Tools/FrogCli/FrogCli.csproj" -c Release -r "$rid" -p:SkipNativeEngineBuild=true \
        -o "$STAGE/publish" -nologo -v q >/dev/null
    mkdir -p "$STAGE/frog"
    cp "$STAGE/publish/frog$exe" "$STAGE/frog/frog$exe"
    package frog "$rid" "$STAGE/frog" "frog$exe" >/dev/null

    # One file that embeds the runtime and, extracted on first start, its languages/ and interfaces/ folders.
    echo "  froglet-lsp → $rid"
    rm -rf "$STAGE"
    dotnet publish "$REPO/Tools/FrogletLanguageServer/FrogletLanguageServer.csproj" -c Release -r "$rid" \
        --self-contained -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true \
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:SatelliteResourceLanguages=en \
        -p:InvariantGlobalization=true -o "$STAGE/publish" -nologo -v q >/dev/null
    mkdir -p "$STAGE/lsp"
    cp "$STAGE/publish/FrogletLanguageServer$exe" "$STAGE/lsp/froglet-lsp$exe"
    package froglet-lsp "$rid" "$STAGE/lsp" "froglet-lsp$exe" >/dev/null

    if [[ -n "${FROGLIGHT[$rid]:-}" ]]; then
        echo "  froglight → $rid (${FROGLIGHT[$rid]})"
        rm -rf "$STAGE"; mkdir -p "$STAGE/froglight"
        cp "${FROGLIGHT[$rid]}" "$STAGE/froglight/froglight$exe"
        package froglight "$rid" "$STAGE/froglight" "froglight$exe" >/dev/null
    fi
done
rm -rf "$STAGE"

if [[ $WANT_VSIX == yes ]]; then
    if [[ -z "$VSIX" ]]; then
        echo "  VS Code extension (npm ci, npm run package)"
        (cd "$REPO/Editors/VSCode" && npm ci --no-audit --no-fund >/dev/null && npm run package >/dev/null)
        VSIX="$(ls -t "$REPO"/Editors/VSCode/froglet-language-*.vsix | head -1)"
    fi
    extension_version="$(basename "$VSIX" .vsix)"; extension_version="${extension_version#froglet-language-}"
    cp "$VSIX" "$OUT/froglet-language-$extension_version.vsix"
fi

cp "$REPO/installer/frog/install.sh" "$REPO/installer/frog/install.ps1" "$OUT/"

# release.json and the .sha256 files, before the setup: the setup carries release.json.
write_manifest() {
    local first=yes name
    {
        printf '{\n  "version": "%s",\n  "tag": "%s",\n  "commit": "%s",\n  "files": {\n' \
            "$VERSION" "$TAG" "$(git -C "$REPO" rev-parse HEAD)"
        for file in "$OUT"/*; do
            name="$(basename "$file")"
            case "$name" in release.json|*.sha256|frog.rb) continue ;; esac
            [[ -f "$file" ]] || continue
            [[ $first == yes ]] || printf ',\n'
            first=no
            printf '    "%s": "%s"' "$name" "$(sha256 "$file")"
        done
        printf '\n  }\n}\n'
    } > "$OUT/release.json"
}
write_manifest

if [[ $WANT_SETUP == yes && " $RIDS " == *" win-x64 "* ]]; then
    if [[ -z "$ISCC" ]]; then
        for candidate in "$(command -v ISCC.exe 2>/dev/null || true)" \
            "${LOCALAPPDATA:-}/Programs/Inno Setup 6/ISCC.exe" \
            "/c/Program Files (x86)/Inno Setup 6/ISCC.exe" "/c/Program Files/Inno Setup 6/ISCC.exe"; do
            [[ -n "$candidate" && -f "$candidate" ]] && { ISCC="$candidate"; break; }
        done
    fi
    if [[ $on_windows == yes && -n "$ISCC" ]]; then
        echo "  Windows setup (Inno Setup)"
        payload="$OUT/.setup"
        rm -rf "$payload"; mkdir -p "$payload"
        (cd "$payload" && /c/Windows/System32/tar.exe -x -f "$(native_path "$OUT/frog-win-x64.zip")")
        cp "$OUT/release.json" "$OUT/froglet-lsp-win-x64.zip" "$payload/"
        [[ -f "$OUT/froglight-win-x64.zip" ]] && cp "$OUT/froglight-win-x64.zip" "$payload/"
        ls "$OUT"/froglet-language-*.vsix >/dev/null 2>&1 && cp "$OUT"/froglet-language-*.vsix "$payload/"
        # Git Bash would turn /Q and /D… into paths.
        MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' "$ISCC" /Q "/DFrogVersion=$VERSION" "/DPayload=$(native_path "$payload")" "/DOutputDir=$(native_path "$OUT")" \
            "$(native_path "$REPO/installer/windows/frog.iss")"
        rm -rf "$payload"
        write_manifest
    else
        echo "  (no Windows setup: Inno Setup 6's ISCC.exe was not found, or this is not Windows)"
    fi
fi

for file in "$OUT"/*; do
    name="$(basename "$file")"
    case "$name" in *.sha256) continue ;; esac
    # The format `shasum -c` and `sha256sum -c` read.
    printf '%s  %s\n' "$(sha256 "$file")" "$name" > "$file.sha256"
done

# The Homebrew formula, with this release's checksums (installer/homebrew/README.md says where it goes).
formula="$(cat "$REPO/installer/homebrew/frog.rb.in")"
formula="${formula//@VERSION@/$VERSION}"
for rid in osx-arm64 osx-x64 linux-arm64 linux-x64; do
    for component in frog froglet-lsp; do
        file="$OUT/$component-$rid.tar.gz"
        hash="missing"; [[ -f "$file" ]] && hash="$(sha256 "$file")"
        formula="${formula//@SHA256_${component//-/_}_${rid//-/_}@/$hash}"
    done
done
printf '%s\n' "$formula" > "$OUT/frog.rb"

echo
ls -l "$OUT" | sed 1d | awk '{ printf "  %10s  %s\n", $5, $9 }'
