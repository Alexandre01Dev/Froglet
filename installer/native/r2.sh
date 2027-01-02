#!/usr/bin/env bash
# Read from R2 using a scoped S3 credential. Only tag builds can promote an archive.
set -euo pipefail
set +x
umask 077
[[ "${FROG_R2_ACCOUNT:-}" =~ ^[0-9a-f]{32}$ ]]
[[ "${FROG_R2_ACCESS_ID:-}" =~ ^[0-9a-f]{32}$ ]]
[[ "${FROG_R2_SECRET:-}" =~ ^[0-9a-f]{64}$ ]]
base="https://$FROG_R2_ACCOUNT.r2.cloudflarestorage.com/froglet-cli"
auth="$FROG_R2_ACCESS_ID:$FROG_R2_SECRET"
unset FROG_R2_ACCESS_ID FROG_R2_SECRET FROG_R2_ACCOUNT
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
s3() {
    printf 'user = "%s"\n' "$auth" | curl --config - --aws-sigv4 'aws:amz:auto:s3' --proto '=https' \
        --silent --show-error --fail --retry 2 --max-time 180 "$@"
}
put() {
    local file=$1 object=$2 type=$3 caching=$4 digest
    digest=$(sha256sum "$file" | cut -d' ' -f1)
    s3 -H "x-amz-content-sha256: $digest" -H "Content-Type: $type" -H "Cache-Control: $caching" \
        -T "$file" "$base/$object"
    s3 "$base/$object" -o "$scratch/readback"
    cmp "$file" "$scratch/readback"
    echo "Verified $object on R2"
}
if [[ "${1:-}" == verify ]]; then
    s3 "$base/native-linux-x64.txt" -o "$scratch/check"
    grep -Eq '^[0-9a-f]{40} [0-9a-f]{64}$' "$scratch/check"
    echo "Authenticated read of the Linux channel succeeded."
    exit 0
fi
[[ "${1:-}" == publish && "${RELEASE_REF:-}" =~ ^refs/tags/frog-native-v[0-9]+\.[0-9]+\.[0-9]+(-[a-z0-9.-]+)?$ ]]
manifest=native-linux-x64.txt
read -r revision expected <"native-dist/$manifest"
[[ "$revision" == "$(git rev-parse HEAD)" && "$expected" =~ ^[0-9a-f]{64}$ ]]
archive="frog-$revision-linux-x64.tar.gz"
echo "$expected  native-dist/$archive" | sha256sum --check -
version=${RELEASE_REF#refs/tags/frog-native-v}
tar -xOzf "native-dist/$archive" VERSION >"$scratch/version"
printf 'frog %s (native Froglet, zero .NET)\n%s\nlinux-x64\n' "$version" "$revision" >"$scratch/expected"
cmp "$scratch/expected" "$scratch/version"
# Those made elsewhere go with it (archives.txt). Every archive is sent and read back before the first channel changes.
bash installer/native/made-elsewhere.sh check "$version"
# Verify every asset locally before the first upload. The package was built without R2 credentials.
python3 installer/native/npm_release.py native-dist "$version" "$revision" --check >"$scratch/npm-files"
[[ "$(wc -l <"$scratch/npm-files")" -eq 5 ]]
while read -r object; do
    [[ "$object" =~ ^npm-[a-f0-9]{64}\.gz$ ]]
    put "native-dist/$object" "$object" application/gzip 'public,max-age=31536000,immutable'
    curl --proto '=https' -fsS --max-time 180 --retry 3 "https://get.froglet.run/$object" -o "$scratch/public"
    cmp "native-dist/$object" "$scratch/public"
done <"$scratch/npm-files"
for channel in native-dist/native-*.txt; do
    read -r revision expected <"$channel"
    rid=${channel#native-dist/native-}; rid=${rid%.txt}
    archive="frog-$revision-$rid.tar.gz" type=application/gzip
    if [[ "$rid" == win-x64 ]]; then archive="frog-$revision-$rid.zip" type=application/zip; fi
    echo "$expected  native-dist/$archive" | sha256sum --check -
    put "native-dist/$archive" "$archive" "$type" 'public,max-age=31536000,immutable'
    curl --proto '=https' -fsS --max-time 180 --retry 3 "https://get.froglet.run/$archive" -o "$scratch/public"
    cmp "native-dist/$archive" "$scratch/public"
done
# The installer must accept both the previous and new channels during promotion.
put installer/native/install.sh install.sh 'text/x-sh; charset=utf-8' 'no-store'
curl --proto '=https' -fsS --max-time 60 --retry 3 https://get.froglet.run/install.sh -o "$scratch/installer"
cmp installer/native/install.sh "$scratch/installer"
if [[ -f native-dist/native-win-x64.txt ]]; then
    put installer/native/install.ps1 install.ps1 'text/plain; charset=utf-8' 'no-store'
    curl --proto '=https' -fsS --max-time 60 --retry 3 https://get.froglet.run/install.ps1 -o "$scratch/installer"
    cmp installer/native/install.ps1 "$scratch/installer"
fi
for channel in native-dist/native-*.txt; do
    put "$channel" "${channel#native-dist/}" text/plain 'no-store'
done
# Mutable pointers come last. Older npm installations keep using their content-addressed binaries.
put native-dist/froglet.tgz froglet.tgz application/gzip 'no-store'
put native-dist/native.txt native.txt 'text/plain; charset=utf-8' 'no-store'
for file in native-dist/native-*.txt native-dist/froglet.tgz native-dist/native.txt; do
    curl --proto '=https' -fsS --max-time 180 --retry 3 "https://get.froglet.run/${file##*/}" -o "$scratch/public"
    cmp "$file" "$scratch/public"
done
