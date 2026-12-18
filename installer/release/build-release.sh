#!/usr/bin/env bash
# Builds a frog release into one folder: what the Forgejo release frog-v<version> of the froglet repository offers,
# and what installer/frog/install.ps1, install.sh, the Windows setup, the Homebrew formula, `frog setup` and
# `frog update --self` read.
#
#   installer/release/build-release.sh                         # every platform, into artifacts/release/<version>
#   installer/release/build-release.sh --rids "win-x64 linux-x64" --out /tmp/rel
#   installer/release/build-release.sh --froglight win-x64=C:/lf-build/.../froglight.exe \
#       --froglight-lib win-x64=C:/.../Engine.dll --froglight-lib win-x64=C:/.../libwinpthread-1.dll --vsix path/to.vsix
#
# The folder then holds, for each runtime identifier (win-x64 linux-x64 linux-arm64 osx-arm64 osx-x64 by default):
#   frog-<rid>.zip|.tar.gz          the standalone frog (it embeds the .NET runtime), and ai/: what an AI agent
#                                   reads offline (installer/ai/assemble.sh), which the installers put in ~/.frog/ai
#   froglet-lsp-<rid>.zip|.tar.gz   the standalone language server (no .NET needed either)
#   froglight-<rid>.zip|.tar.gz     FrogLight, for the platforms given with --froglight (built from lilyframe), and
#                                   the libraries it loads beside it (--froglight-lib: FrogEngine's Engine.dll…)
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
#   --froglight-lib <rid>=<file>  a library FrogLight loads, shipped beside it (repeatable). FrogLight looks for the
#                                 engine (Engine.dll, Engine.dylib, libEngine.so) beside its executable first, and a
#                                 machine without FrogEngine has it nowhere else: give the engine FrogLight was tested
#                                 with and what that engine links (a MinGW build: libwinpthread-1.dll)
#   --project-window <rid>=<dir>  the built project window (Tools/ProjectWindow/build.ps1's site folder) for that
#                                 platform, shipped as project-window/ in FrogLight's archive: frog new --gui and
#                                 frog config --gui open it, and frog setup installs it beside FrogLight
#   --vsix <file>                 an already packaged extension instead of `npm run package`
#   --no-vsix, --no-setup         leave the extension or the Windows setup out
#   --iscc <path>                 Inno Setup's compiler (default: ISCC on the PATH, then its per-user and system folders)
#
# Needs the .NET SDK (global.json), a LilyFrame checkout (LILYFRAME_ROOT: frog's MOSS provider), Node.js for the
# extension, Inno Setup 6 on Windows for the setup. Runs in Git Bash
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
declare -A PROJECT_WINDOW=()   # <rid> → the window's site folder
declare -A FROGLIGHT_LIBS=()   # <rid> → the libraries' paths, one per line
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
        --froglight-lib)
            [[ "$2" == *=* ]] || { echo "error: --froglight-lib <rid>=<file>" >&2; exit 64; }
            [[ -f "${2#*=}" ]] || { echo "error: --froglight-lib: ${2#*=} does not exist" >&2; exit 66; }
            FROGLIGHT_LIBS["${2%%=*}"]+="${2#*=}"$'\n'; shift ;;
        --project-window)
            [[ "$2" == *=* ]] || { echo "error: --project-window <rid>=<dir>" >&2; exit 64; }
            [[ -f "${2#*=}/project.native.html" ]] || { echo "error: --project-window: ${2#*=} holds no project.native.html (build it with Tools/ProjectWindow/build.ps1)" >&2; exit 66; }
            PROJECT_WINDOW["${2%%=*}"]="${2#*=}"; shift ;;
        --vsix) VSIX="$2"; shift ;;
        --no-vsix) WANT_VSIX=no ;;
        --no-setup) WANT_SETUP=no ;;
        --iscc) ISCC="$2"; shift ;;
        -h|--help) sed -n '2,/^set -euo/{/^#/p}' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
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

# frog reads a `.moss` include (frogpkg's pages, Tadpole, Scalpel v4, the project window) only when it was built with
# LilyFrame's MOSS compiler (Tools/FrogCli/FrogCli.csproj: LILYFRAME_ROOT names a LilyFrame checkout). Built without it,
# frog answers FLET1280 to every project that includes a .moss file: 0.1.0 shipped like that, so refuse to build one.
LILYFRAME_ROOT="${LILYFRAME_ROOT:-$REPO/../LillyFrame}"
if [[ ! -f "$LILYFRAME_ROOT/src/LilyFrame.Style/LilyFrame.Style.csproj" ]]; then
    echo "error: LILYFRAME_ROOT must name a LilyFrame checkout (src/LilyFrame.Style/LilyFrame.Style.csproj not found in '$LILYFRAME_ROOT')." >&2
    echo "       Without it frog is built with no MOSS provider and cannot compile projects that include .moss files." >&2
    exit 1
fi
export LILYFRAME_ROOT
echo "frog $VERSION ($TAG) → $OUT"

host_rid() {
    local os arch
    case "$(uname -s)" in Darwin) os=osx ;; Linux) os=linux ;; MINGW*|MSYS*|CYGWIN*) os=win ;; *) os=unknown ;; esac
    case "$(uname -m)" in arm64|aarch64) arch=arm64 ;; x86_64|amd64) arch=x64 ;; *) arch=unknown ;; esac
    echo "$os-$arch"
}
HOST_RID="$(host_rid)"

# The checked frog of each platform must carry MOSS, whatever LILYFRAME_ROOT held: the guard above checks the input,
# this one the output. A single-file frog lists the assemblies it embeds by name, and Froglet.Moss.dll is there only
# when Tools/FrogCli/FrogCli.csproj found LilyFrame (FROGLET_MOSS). On this machine's platform the frog also builds
# installer/ai/examples/site, the screen the release ships, and must write its CSS.
check_moss() { # <rid> <frog>
    local rid="$1" frog="$2" check="$STAGE/moss-check"
    if ! grep -a -q 'Froglet.Moss.dll' "$frog"; then
        echo "error: the frog built for $rid has no MOSS provider (no Froglet.Moss.dll inside): it would answer FLET1280" >&2
        echo "       to every .moss include. Check LILYFRAME_ROOT ($LILYFRAME_ROOT) and Tools/FrogCli/FrogCli.csproj." >&2
        exit 1
    fi
    [[ "$rid" == "$HOST_RID" ]] || return 0
    rm -rf "$check"; mkdir -p "$check"
    cp -R "$REPO/installer/ai/examples/site/ui" "$check/ui"
    if ! (cd "$check" && "$frog" build --target web ui -o out > "$check/build.log" 2>&1) || [[ ! -s "$check/out/app.css" ]]; then
        echo "error: the frog built for $rid does not turn installer/ai/examples/site into a page with its CSS:" >&2
        sed 's/^/       /' "$check/build.log" >&2
        exit 1
    fi
    rm -rf "$check"
}

for rid in $RIDS; do
    exe=""; [[ "$rid" == win-* ]] && exe=".exe"

    echo "  frog → $rid"
    rm -rf "$STAGE"
    dotnet publish "$REPO/Tools/FrogCli/FrogCli.csproj" -c Release -r "$rid" -p:SkipNativeEngineBuild=true \
        -o "$STAGE/publish" -nologo -v q >/dev/null
    check_moss "$rid" "$STAGE/publish/frog$exe"
    mkdir -p "$STAGE/frog"
    cp "$STAGE/publish/frog$exe" "$STAGE/frog/frog$exe"
    sh "$REPO/installer/ai/assemble.sh" "$REPO" "$STAGE/frog/ai"
    package frog "$rid" "$STAGE/frog" "frog$exe" ai >/dev/null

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
        files=("froglight$exe")
        while IFS= read -r library; do
            [[ -n "$library" ]] || continue
            echo "    with $(basename "$library") ($library)"
            cp "$library" "$STAGE/froglight/"
            files+=("$(basename "$library")")
        done <<< "${FROGLIGHT_LIBS[$rid]:-}"
        if [[ -n "${PROJECT_WINDOW[$rid]:-}" ]]; then
            echo "    with project-window/ (${PROJECT_WINDOW[$rid]})"
            mkdir -p "$STAGE/froglight/project-window"
            # The site build.ps1 writes holds only what the window loads: the page, its styles, images and page library.
            cp -R "${PROJECT_WINDOW[$rid]}/." "$STAGE/froglight/project-window/"
            files+=("project-window")
        fi
        package froglight "$rid" "$STAGE/froglight" "${files[@]}" >/dev/null
    elif [[ -n "${FROGLIGHT_LIBS[$rid]:-}" || -n "${PROJECT_WINDOW[$rid]:-}" ]]; then
        echo "error: --froglight-lib or --project-window $rid=… without --froglight $rid=…" >&2; exit 64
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
        if [[ -f "$OUT/froglight-win-x64.zip" ]]; then
            cp "$OUT/froglight-win-x64.zip" "$payload/"
            # The libraries beside froglight.exe in its archive: the setup puts them in bin itself, since the frog it
            # carries may be one whose `frog setup` installs FrogLight's executable alone (frog 0.1.0).
            mkdir -p "$payload/froglight-libs"
            (cd "$payload/froglight-libs" && /c/Windows/System32/tar.exe -x -f "$(native_path "$OUT/froglight-win-x64.zip")")
            rm -f "$payload/froglight-libs/froglight.exe"
            # project-window/ stays in froglight-libs: the setup copies that folder into bin as it is.
            rmdir "$payload/froglight-libs" 2>/dev/null || true
        fi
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
