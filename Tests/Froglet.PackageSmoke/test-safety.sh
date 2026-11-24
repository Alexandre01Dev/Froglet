#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-package-safety.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
# pack-local.sh resolves its output to the physical path; on macOS $TMPDIR is under /var -> /private/var.
tmp=$(CDPATH= cd -- "$tmp" && pwd -P)
trap 'exit 1' HUP INT TERM
version=0.2.0-preview.1
sentinel="$tmp/Froglet.$version.nupkg"
printf 'existing package\n' > "$sentinel"
if "$root/scripts/pack-local.sh" --output "$tmp" --version "$version" --offline; then
    echo "Existing package was not rejected" >&2; exit 1
fi
[ "$(cat "$sentinel")" = 'existing package' ] || { echo "Existing package was changed" >&2; exit 1; }
for invalid in '../escape' '0.2.0' '0.2.0-preview.01' '0.2.0-preview.1/../../escape' "0.2.0-preview.1
../escape"; do
    if "$root/scripts/pack-local.sh" --output "$tmp" --version "$invalid" --offline; then
        echo "Invalid version accepted: $invalid" >&2; exit 1
    fi
done
[ "$(find "$tmp" -type f | wc -l | tr -d ' ')" = 1 ] || { echo "Unexpected files created" >&2; exit 1; }
echo "No-clobber and version validation verified."

# Every public/internal entry point must reject unsafe input before touching paths or invoking MSBuild.
mkdir "$tmp/feed-a" "$tmp/feed-b" "$tmp/scratch" "$tmp/bin"
printf 'existing user data\n' > "$tmp/feed-a/user-file"
printf '<Project />\n' > "$tmp/project.csproj"
cat > "$tmp/bin/dotnet" <<'EOF'
#!/bin/sh
printf 'unexpected invocation\n' > "$TEST_DOTNET_MARKER"
exit 97
EOF
cat > "$tmp/bin/mktemp" <<'EOF'
#!/bin/sh
if [ "${TEST_ALLOW_STAGING:-false}" = true ]; then
    exec "$TEST_REAL_MKTEMP" "$@"
fi
printf 'unexpected staging\n' > "$TEST_MKTEMP_MARKER"
exit 97
EOF
chmod +x "$tmp/bin/dotnet" "$tmp/bin/mktemp"
TEST_REAL_MKTEMP=$(command -v mktemp)
export TEST_REAL_MKTEMP
export TEST_DOTNET_MARKER="$tmp/unexpected-dotnet"
export TEST_MKTEMP_MARKER="$tmp/unexpected-staging"
export PATH="$tmp/bin:$PATH"
export TMPDIR="$tmp"
sha_a=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
sha_b=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
cr=$(printf '\r')
tab=$(printf '\t')
unicode_line=$(printf '\342\200\250')
for unsafe in "$tmp/out;PackageId=Injected" "$tmp/out,Injected" "$tmp/out%3bInjected" \
    "$tmp/out\$meta" "$tmp/out@meta" "$tmp/out'quote" "$tmp/out\"quote" \
    "$tmp/out(parens)" "$tmp/out*wild" "$tmp/out?wild" "$tmp/out\backslash" \
    "$tmp/out${cr}return" "$tmp/out${tab}tab" "$tmp/out${unicode_line}line" "$tmp/out
newline" "$tmp/trailing-newline
"; do
    mkdir "$unsafe"
    printf 'untouched\n' > "$unsafe/user-file"
done
ln -s "$tmp/out;PackageId=Injected" "$tmp/safe-link-to-unsafe"
ln -s "$tmp/trailing-newline
" "$tmp/safe-link-to-trailing-newline"
tree_before=$(find "$tmp" -print | sort)
expect_invalid() {
    label=$1
    shift
    if result=$("$@" 2>&1); then
        echo "Accepted invalid $label: $*" >&2; exit 1
    fi
    case "$result" in
        *"Invalid $label"*) ;;
        *) echo "Failed for the wrong reason ($label): $result" >&2; exit 1 ;;
    esac
}
validator="$root/Tests/Froglet.PackageSmoke/package_validation.py"
for invalid in '' '../escape' '0.2.0' '0.2.0-preview.01' '00.2.0-preview.1' \
    '0.2.0-preview.1/../../escape' '-p:NuGetAudit=false' \
    '0.2.0-preview.1;RestoreSources=elsewhere' '0.2.0-preview.1,NuGetAudit=false' \
    '0.2.0-preview.1%3bRestoreSources=elsewhere' "0.2.0-preview.1
-p:RestoreSources=elsewhere"; do
    expect_invalid 'preview version' python3 "$validator" version "$invalid"
    expect_invalid 'preview version' "$root/scripts/pack-local.sh" --output "$tmp/feed-a" --version "$invalid" --offline
    expect_invalid 'preview version' "$root/Tests/Froglet.PackageSmoke/run.sh" "$tmp/feed-a" "$invalid" \
        --expected-commit "$sha_a"
    expect_invalid 'preview version' "$root/Tests/Froglet.PackageSmoke/test-feeds.sh" \
        "$tmp/feed-a" "$tmp/feed-b" "$invalid" "$sha_a" "$sha_b"
    expect_invalid 'preview version' "$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" \
        "$tmp/project.csproj" "$tmp/feed-a" "$invalid" "$tmp/scratch"
    expect_invalid 'preview version' python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" \
        "$tmp/feed-a" "$invalid" "$root" --expected-commit "$sha_a"
    expect_invalid 'preview version' python3 "$root/Tests/Froglet.PackageSmoke/check-assets.py" \
        "$tmp/missing-assets.json" "$tmp/feed-a" "$invalid" "$tmp/scratch" plain
done
for invalid_sha in '' 'abcd' "$sha_a;RestoreSources=elsewhere" "$sha_a/../escape" "$sha_a
-p:NuGetAudit=false"; do
    expect_invalid 'expected commit' python3 "$validator" commit "$invalid_sha"
    expect_invalid 'expected commit' python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" \
        "$tmp/feed-a" "$version" "$root" --expected-commit "$invalid_sha"
    expect_invalid 'expected commit' "$root/Tests/Froglet.PackageSmoke/run.sh" "$tmp/feed-a" "$version" \
        --expected-commit "$invalid_sha"
    expect_invalid 'expected commit' "$root/Tests/Froglet.PackageSmoke/test-feeds.sh" \
        "$tmp/feed-a" "$tmp/feed-b" "$version" "$invalid_sha" "$sha_b"
done
# Reject unsafe original and resolved output paths in both modes before staging or dotnet.
for unsafe in "$tmp/out;PackageId=Injected" "$tmp/out,Injected" "$tmp/out%3bInjected" \
    "$tmp/out\$meta" "$tmp/out@meta" "$tmp/out'quote" "$tmp/out\"quote" \
    "$tmp/out(parens)" "$tmp/out*wild" "$tmp/out?wild" "$tmp/out\backslash" \
    "$tmp/out${cr}return" "$tmp/out${tab}tab" "$tmp/out${unicode_line}line" "$tmp/out
newline" "$tmp/trailing-newline
" "$tmp/safe-link-to-unsafe" "$tmp/safe-link-to-trailing-newline"; do
    for mode in normal offline; do
        if [ "$mode" = normal ]; then
            if result=$("$root/scripts/pack-local.sh" --output "$unsafe" --version "$version" 2>&1); then
                echo "Accepted unsafe $mode output: $unsafe" >&2; exit 1
            fi
        else
            if result=$("$root/scripts/pack-local.sh" --output "$unsafe" --version "$version" --offline 2>&1); then
                echo "Accepted unsafe $mode output: $unsafe" >&2; exit 1
            fi
        fi
        case "$result" in
            *'Unsafe MSBuild directory path:'*) ;;
            *) echo "Failed for the wrong reason ($mode): $result" >&2; exit 1 ;;
        esac
    done
    if [ ! -L "$unsafe" ] && [ "$(cat "$unsafe/user-file")" != 'untouched' ]; then
        echo "User data changed in $unsafe" >&2; exit 1
    fi
done
python3 "$validator" version '1.2.3-preview.4'
python3 "$validator" commit "$sha_a"
python3 - "$root/Tests/Froglet.PackageSmoke" "$tmp/feed-a" <<'PY'
import sys
sys.dont_write_bytecode = True
sys.path.insert(0, sys.argv[1])
from package_validation import package_path
for name, version in (("../Froglet", "0.2.0-preview.1"), ("Froglet", "0.2.0-preview.1/../escape")):
    try:
        package_path(sys.argv[2], name, version)
    except ValueError:
        continue
    raise SystemExit("Unsafe package archive path accepted")
PY
[ "$(find "$tmp" -print | sort)" = "$tree_before" ] || { echo "Unexpected files created" >&2; exit 1; }
[ "$(cat "$tmp/feed-a/user-file")" = 'existing user data' ] || { echo "User data changed" >&2; exit 1; }
[ "$(cat "$sentinel")" = 'existing package' ] || { echo "Existing package changed" >&2; exit 1; }
echo "All entry points rejected unsafe versions, commits and output paths without staging or MSBuild."

# Positive normal-mode path test with a mock dotnet: no network or cached packages required.
# The real --offline workflow is separately exercised by package smoke tests.
mkdir "$tmp/feed space café"
cat > "$tmp/bin/dotnet" <<'EOF'
#!/bin/sh
set -eu
printf '%s\n' "$1" >> "$TEST_CALL_LOG"
case "$1" in
    restore) exit 0 ;;
    pack)
        project=$2
        shift 2
        output=
        version=
        while [ "$#" -gt 0 ]; do
            case "$1" in
                -o) output=$2; shift 2 ;;
                -p:Version=*) version=${1#-p:Version=}; shift ;;
                *) shift ;;
            esac
        done
        case "$project" in
            */Froglet.InterfaceModel/Froglet.InterfaceModel.csproj) id=Froglet.InterfaceModel ;;
            */Froglet/Froglet.csproj) id=Froglet ;;
            */Froglet.Generators/Froglet.Generators.csproj) id=Froglet.Sdk ;;
            *) exit 98 ;;
        esac
        case "$output" in "$TEST_ALLOWED_OUTPUT"/.froglet-pack.*) ;; *) exit 98 ;; esac
        [ -d "$output" ] && [ "$version" = '0.2.0-preview.1' ] || exit 98
        printf 'mock package %s\n' "$id" > "$output/$id.$version.nupkg"
        ;;
    *) exit 98 ;;
esac
EOF
export TEST_CALL_LOG="$tmp/dotnet-calls"
export TEST_ALLOWED_OUTPUT="$tmp/feed space café"
export TEST_ALLOW_STAGING=true
"$root/scripts/pack-local.sh" --output "$TEST_ALLOWED_OUTPUT" --version "$version"
[ "$(wc -l < "$TEST_CALL_LOG" | tr -d ' ')" = 6 ] || { echo "Unexpected mock calls" >&2; exit 1; }
for id in Froglet.InterfaceModel Froglet Froglet.Sdk; do
    [ "$(cat "$TEST_ALLOWED_OUTPUT/$id.$version.nupkg")" = "mock package $id" ] || {
        echo "Mock package missing: $id" >&2; exit 1;
    }
done
[ -z "$(find "$TEST_ALLOWED_OUTPUT" -name '.froglet-pack.*' -print)" ] || {
    echo "Staging directory not cleaned up" >&2; exit 1;
}
echo "Space and Unicode output succeeded using the mock dotnet."
