#!/usr/bin/env bash
# The archives of installer/native/archives.txt, for one version:
#   made-elsewhere.sh fetch <version> <repository>   takes each from its branch into native-dist/, and checks it
#   made-elsewhere.sh check <version>                checks those in native-dist/, and writes their channels
# Needs bash, git, sha256sum, tar and python3. Nothing is sent from here (r2.sh).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
list=${ARCHIVES:-$here/archives.txt}
fail() { echo "made-elsewhere: $*" >&2; exit 1; }
todo=${1:-} version=${2:-} repository=${3:-}
[[ "$todo" == fetch || "$todo" == check ]] || fail 'fetch or check'
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[a-z0-9.-]+)?$ ]] || fail 'which version?'
mkdir -p native-dist
seen=' '
while read -r of rid revision expected more; do
    [[ -z "$of" || "$of" == \#* ]] && continue
    [[ "$rid" =~ ^(osx-arm64|osx-x64|linux-arm64|win-x64)$ && "$revision" =~ ^[0-9a-f]{40}$ && "$expected" =~ ^[0-9a-f]{64}$ && -z "$more" ]] \
        || fail "this line is not version, system, commit, SHA-256: $of $rid $revision $expected $more"
    [[ "$of" == "$version" ]] || continue
    [[ "$seen" != *" $rid "* ]] || fail "$rid is there twice for $version"
    seen="$seen$rid "
    end=tar.gz; [[ "$rid" == win-x64 ]] && end=zip
    archive="frog-$revision-$rid.$end"
    if [[ "$todo" == fetch ]]; then
        git fetch -q --depth=1 --no-tags "$repository" "refs/heads/archives/frog-$version-$rid"
        git cat-file blob "FETCH_HEAD:$archive" >"native-dist/$archive"
        # It was built from this tag's sources: what differs since is how it is given out.
        git fetch -q --depth=1 --no-tags "$repository" "$revision"
        git diff --quiet "$revision" HEAD -- . ':!installer/native' ':!.forgejo' \
            || fail "$rid was built from $revision, whose sources are not this tag's"
    fi
    echo "$expected  native-dist/$archive" | sha256sum --check --quiet - || fail "$archive is not the one that was tried"
    python3 -I - "native-dist/$archive" "$version" "$revision" "$rid" <<'P' || fail "$archive does not say what it is"
import sys, tarfile, zipfile
path, version, revision, rid = sys.argv[1:]
if path.endswith('.zip'):
    with zipfile.ZipFile(path) as z: names, said = z.namelist(), z.read('VERSION')
else:
    with tarfile.open(path) as t: names, said = t.getnames(), t.extractfile('VERSION').read()
assert said.decode().replace('\r\n', '\n') == f'frog {version} (native Froglet, zero .NET)\n{revision}\n{rid}\n', said
assert ('bin/frog.exe' if rid == 'win-x64' else 'bin/frog') in names
assert not [n for n in names if n.startswith('/') or '..' in n.split('/') or ':' in n or '\\' in n]
P
    printf '%s %s\n' "$revision" "$expected" >"native-dist/native-$rid.txt"
    echo "$archive is the one that was tried"
done <"$list"
for rid in osx-arm64 osx-x64 linux-arm64 win-x64; do
    [[ "$seen" == *" $rid "* ]] || { rm -f "native-dist/native-$rid.txt"; echo "$rid has no archive for $version: it keeps the version it has"; }
done
