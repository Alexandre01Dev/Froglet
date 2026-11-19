#!/bin/sh
# Test two genuinely distinct same-version package sets without contacting remote feeds.
set -eu
if [ "$#" -ne 5 ] || [ ! -d "$1" ] || [ ! -d "$2" ]; then
    echo "Usage: $0 FEED_A FEED_B VERSION FULL_COMMIT_A FULL_COMMIT_B" >&2; exit 2
fi
version=$3
commit_a=$4
commit_b=$5
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
python3 "$root/Tests/Froglet.PackageSmoke/package_validation.py" version "$version"
python3 "$root/Tests/Froglet.PackageSmoke/package_validation.py" commit "$commit_a"
python3 "$root/Tests/Froglet.PackageSmoke/package_validation.py" commit "$commit_b"
feed_a=$(CDPATH= cd -- "$1" && pwd -P)
feed_b=$(CDPATH= cd -- "$2" && pwd -P)
[ "$commit_a" != "$commit_b" ] || { echo "Expected two different commits" >&2; exit 2; }
python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$feed_a" "$version" "$root" --expected-commit "$commit_a"
python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$feed_b" "$version" "$root" --expected-commit "$commit_b"
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-two-feeds.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
# Confirm both complete archives differ; this makes source selection testable even for equal versions.
python3 - "$feed_a" "$feed_b" "$version" "$root/Tests/Froglet.PackageSmoke" <<'PY'
import hashlib
import sys
sys.dont_write_bytecode = True
sys.path.insert(0, sys.argv[4])
from package_validation import package_path, validate_version
version = validate_version(sys.argv[3])
for name in ("Froglet", "Froglet.InterfaceModel", "Froglet.Sdk"):
    a = package_path(sys.argv[1], name, version).read_bytes()
    b = package_path(sys.argv[2], name, version).read_bytes()
    if hashlib.sha512(a).digest() == hashlib.sha512(b).digest():
        raise SystemExit(f"Identical archives cannot prove source selection: {name}.{version}.nupkg")
PY
export RestoreSources="$feed_b"
export RestoreAdditionalProjectSources="$feed_b"
export RestoreFallbackFolders="$feed_b"
export RestoreAdditionalProjectFallbackFolders="$feed_b"
export RestoreAuditSources="$feed_b"
export RestoreAdditionalProjectAuditSources="$feed_b"
export NuGetAudit=false
# run.sh checks its actual restore graph and each resolved nupkg hash against A, including its transitive dependency.
"$root/Tests/Froglet.PackageSmoke/run.sh" "$feed_a" "$version" --expected-commit "$commit_a"
# The separate exact audit must currently diagnose the known drift; normal smoke above stays green.
if "$root/Tests/Froglet.PackageSmoke/run.sh" "$feed_a" "$version" --expected-commit "$commit_a" \
    --audit-std >"$tmp/audit.log" 2>&1; then
    echo "std.fleti now matches: review the contract TODO and update this drift regression" >&2; exit 1
fi
for expected in 'std.fleti drift:' 'Library version: 0.1.0' 'Froglet API: V1' 'native type Error {' \
    'native property code: String;' 'native property message: String;' 'native property filePath: String;' \
    'Writable: no.'; do
    grep -F "$expected" "$tmp/audit.log" >/dev/null || { cat "$tmp/audit.log" >&2; exit 1; }
done
echo "Exact standard interface audit diagnosed the known drift."

# Mixing any one of the three archives from the other real feed must fail provenance inspection.
mkdir "$tmp/mixed"
for id in Froglet Froglet.InterfaceModel Froglet.Sdk; do
    cp "$feed_a/$id.$version.nupkg" "$tmp/mixed/$id.$version.nupkg"
done
for id in Froglet Froglet.InterfaceModel Froglet.Sdk; do
    cp "$feed_b/$id.$version.nupkg" "$tmp/mixed/$id.$version.nupkg"
    if python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$tmp/mixed" "$version" "$root" \
        --expected-commit "$commit_a" >"$tmp/mixed.log" 2>&1; then
        echo "Mixed package accepted: $id" >&2; exit 1
    fi
    grep -F "Wrong or missing repository commit" "$tmp/mixed.log" >/dev/null
    grep -F "$id.$version.nupkg" "$tmp/mixed.log" >/dev/null
    cp "$feed_a/$id.$version.nupkg" "$tmp/mixed/$id.$version.nupkg"
done
if python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$feed_a" "$version" "$root" \
    --expected-commit "$commit_b" >"$tmp/wrong-commit.log" 2>&1; then
    echo "Wrong expected commit was accepted" >&2; exit 1
fi
grep -F "Wrong or missing repository commit" "$tmp/wrong-commit.log" >/dev/null

# B alone restores successfully. A missing the transitive dependency must fail, despite the inherited B.
mkdir "$tmp/missing" "$tmp/positive" "$tmp/negative"
cp "$feed_a/Froglet.$version.nupkg" "$tmp/missing/"
cp -R "$root/Tests/Froglet.PackageSmoke/PlainConsumer" "$tmp/plain"
"$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" "$tmp/plain/PlainConsumer.csproj" \
    "$feed_b" "$version" "$tmp/positive"
python3 "$root/Tests/Froglet.PackageSmoke/check-assets.py" "$tmp/plain/obj/project.assets.json" \
    "$feed_b" "$version" "$tmp/positive" plain
if "$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" "$tmp/plain/PlainConsumer.csproj" \
    "$tmp/missing" "$version" "$tmp/negative" >"$tmp/missing.log" 2>&1; then
    echo "Missing dependency was unexpectedly restored from B" >&2; exit 1
fi
grep -F 'NU1101' "$tmp/missing.log" >/dev/null
grep -F 'Froglet.InterfaceModel' "$tmp/missing.log" >/dev/null

# Also test --offline pack with an empty global package cache and a tempting B containing its prerequisites.
# The explicit B probe proves the same dependency really could have been downloaded locally.
cache=${NUGET_PACKAGES:-$HOME/.nuget/packages}
mkdir "$tmp/build-feed" "$tmp/probe" "$tmp/probe-cache" "$tmp/empty-cache" "$tmp/output"
cp "$cache/netstandard.library/2.0.3/netstandard.library.2.0.3.nupkg" "$tmp/build-feed/"
cp "$cache/microsoft.netcore.platforms/1.1.0/microsoft.netcore.platforms.1.1.0.nupkg" "$tmp/build-feed/"
cat > "$tmp/probe/Probe.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup></Project>
EOF
"$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" "$tmp/probe/Probe.csproj" \
    "$tmp/build-feed" "$version" "$tmp/probe-cache"
export RestoreSources="$tmp/build-feed"
export RestoreAdditionalProjectSources="$tmp/build-feed"
export RestoreFallbackFolders="$tmp/build-feed"
export RestoreAdditionalProjectFallbackFolders="$tmp/build-feed"
export NUGET_PACKAGES="$tmp/empty-cache"
if "$root/scripts/pack-local.sh" --output "$tmp/output" --version "$version" --offline >"$tmp/offline.log" 2>&1; then
    echo "Offline pack unexpectedly restored prerequisites from inherited B" >&2; exit 1
fi
grep -F 'NU1101' "$tmp/offline.log" >/dev/null
grep -F 'NETStandard.Library' "$tmp/offline.log" >/dev/null
[ -z "$(ls -A "$tmp/output")" ] || { echo "Offline failure left artifacts" >&2; exit 1; }
echo "Two-feed source isolation, absent dependency, offline pack and mixed-commit rejection verified."
