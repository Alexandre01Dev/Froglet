#!/usr/bin/env bash
# PublicAssets.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "$2/assets.XXXXXX")
work=$(cd "$work" && pwd -P)
export HOME="$work" USERPROFILE="$work" FROG_REPO_ROOT="$root"
cd "$work"
mkdir -p app/public/icons app/dist
python3 -B - <<'PY'
from pathlib import Path
root = Path("app/public")
for name, length in [("small", 262143), ("edge", 262144), ("empty", 0), ("icons/larger", 1048577),
                     ("é🐸 $x '; touch injected; #", 262145), ("line\nbreak", 262145)]:
    (root/name).write_bytes((bytes(range(256))*(length//256+1))[:length])
PY
case "$(uname -s)" in
    Linux|Darwin) ;;
    *) echo 'skip  direct asset comparisons need POSIX utilities'; exit 0 ;;
esac
ln -s ../../outside app/public/link
echo hidden > outside
echo hidden > app/public/.hidden
cp "$root/Tools/FrogCliSelfHost/tests/page_library/site/project.pad" app/
cp -R "$root/Tools/FrogCliSelfHost/tests/page_library/site/ui" app/
run() { (cd app && "$frog" build --lib ui/app.fletx --shared) > site.log; }
verify() {
    python3 -B - <<'PY'
from pathlib import Path
src = Path("app/public")
dest = Path("app/dist")
for path in src.rglob("*"):
    target = dest/path.relative_to(src)
    if path.is_symlink() or path.name.startswith("."):
        assert not target.exists(), target
    elif path.is_file():
        assert target.read_bytes() == path.read_bytes(), target
assert not list(Path(".").rglob("injected"))
PY
}
run
verify
touch -t 200001010000 app/dist/edge app/dist/icons/larger app/dist/small
touch -t 200001010001 stamp
run
verify
for f in edge icons/larger small; do test "app/dist/$f" -ot stamp; done
printf '\077' | dd of=app/public/edge bs=1 seek=262143 conv=notrunc 2>/dev/null
printf '\000' >> app/public/icons/larger
run
verify
for f in edge icons/larger; do test "app/dist/$f" -nt stamp; done
test app/dist/small -ot stamp
echo 'ok   public assets, boundaries, timestamps, binary changes, links and literal filenames'
