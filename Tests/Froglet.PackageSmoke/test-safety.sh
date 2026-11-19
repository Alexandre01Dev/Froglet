#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-package-safety.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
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
chmod +x "$tmp/bin/dotnet"
export TEST_DOTNET_MARKER="$tmp/unexpected-dotnet"
export PATH="$tmp/bin:$PATH"
export TMPDIR="$tmp"
sha_a=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
sha_b=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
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
echo "All entry points rejected unsafe versions and commits without writes or MSBuild."
