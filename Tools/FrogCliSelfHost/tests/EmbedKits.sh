#!/usr/bin/env bash
# EmbedKits.sh <frog> <work folder>: `frog embed --for`, with kits this script makes. An extension's kit listed, put in place and offered
# with its line; what is there already; a page embedded with it; the archives of someone who wishes harm: another than the list's, a name
# that leaves the folder, a link, a folder that is not the kit's; manifests that are not as they must be; the network, played by a `curl`
# of this script's. Nothing of a kit ever runs. Needs clang and python3. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: EmbedKits.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "EmbedKits.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$(dirname "$0")/../../.." && pwd) HOME=$work/home PYTHONDONTWRITEBYTECODE=1
unset FROG_HOME FROG_KITS
mkdir -p "$HOME" "$work/kits" "$work/bin"; cd "$work" || exit 1
all=0 bad=0
check() { # check <what> <command…>: said.txt is shown when it fails
    local what=$1; shift; all=$((all + 1))
    if "$@" > /dev/null 2>&1; then echo "ok    $what"; else bad=$((bad + 1)); echo "FAIL  $what"; head -8 said.txt; fi
}
run() { "$frog" "$@" > said.txt 2>&1; code=$?; }
case "$(uname -sm)" in Darwin*arm64) here=macos-arm64;; Darwin*) here=macos-x64;; Linux*aarch64|Linux*arm64) here=linux-arm64;; Linux*) here=linux-x64;; *) here=windows-x64;; esac

# makes <kit> <python that fills `files` (name: text) and may set `folder`>: the archive in kits/, its row in rows/<kit>.json.
mkdir rows
cat > make.py <<'P'
import hashlib, json, os, sys, zipfile
name, system, code = sys.argv[1:4]
folder = f"acme-{name}-1.0"; files = {f"{folder}/README.md": "# Kit\n\n    touch ran\n", f"{folder}/lib/one.txt": "one", f"{folder}/example.py": "print(1)\n"}; more = {}; links = {}
exec(code)
path = f"kits/{folder}.zip"
with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
    for n, t in files.items(): z.writestr(zipfile.ZipInfo(n, (2026, 1, 1, 0, 0, 0)), t)
    for n, t in links.items():
        i = zipfile.ZipInfo(n, (2026, 1, 1, 0, 0, 0)); i.create_system = 3; i.external_attr = 0o120777 << 16; z.writestr(i, t)
data = open(path, "rb").read()
row = {"name": name, "language": "Kotlin", "run": "touch ran", "systems": {system: {"url": f"https://kits.invalid/{folder}.zip", "folder": folder, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}}}
row.update(more); json.dump(row, open(f"rows/{name}.json", "w"))
P
makes() { python3 make.py "$1" "$here" "${2:-pass}"; }
# gives <id> <kit>…: installs an extension that has these kits (again, if it was).
gives() {
    local id=$1; shift; rm -rf "ext-$id" "$id.frogpkg"; mkdir "ext-$id"
    python3 - "$id" "$@" > "ext-$id/frog-extension.json" <<'P'
import json, sys
print(json.dumps({"format": 1, "id": sys.argv[1], "name": "Acme", "publisher": "Acme Ltd", "version": "1.0.0", "kits": [json.load(open(f"rows/{k}.json")) for k in sys.argv[2:]]}))
P
    "$frog" extension remove "$id" > /dev/null 2>&1
    "$frog" extension pack "ext-$id" -o "$id.frogpkg" > said.txt 2>&1 && "$frog" extension install "$id.frogpkg" --yes > said.txt 2>&1; code=$?
}
said() { grep -q -- "$1" said.txt; }
export FROG_KITS=$work/kits

makes kotlin; gives acme kotlin
check "an extension that has a kit is installed" [ $code = 0 ]
run embed --for
check "the list has frog's own kits, then the extension's, by its owner's name" eval '[ $code = 0 ] && said "^  python " && said "^  acme.kotlin .*by Acme Ltd (extension acme)" && said "^  froglet "'
run embed --for --json
check "the list as JSON" python3 -c 'import json; d = json.load(open("said.txt")); assert {"python", "acme.kotlin"} <= {k["name"] for k in d["kits"]} and d["unreadable"] == []'
run embed --for acme.kotlin
check "a kit is put in place, in a folder of its name, with the line that runs it" eval '[ $code = 0 ] && [ "$(cat acme-kotlin/lib/one.txt)" = one ] && said "^    touch ran$"'
check "nothing of it ran" eval '[ ! -e ran ] && [ ! -e acme-kotlin/ran ]'
run embed --for acme.kotlin
check "a second time changes nothing, and is no mistake" [ $code = 0 ]
echo mine > acme-kotlin/example.py; rm acme-kotlin/lib/one.txt; run embed --for acme.kotlin
check "a file someone changed stops it before anything is written" eval '[ $code = 1 ] && said "example.py" && [ "$(cat acme-kotlin/example.py)" = mine ] && [ ! -e acme-kotlin/lib/one.txt ]'
run embed --for acme.kotlin --force
check "--force replaces it" eval '[ $code = 0 ] && grep -q "print(1)" acme-kotlin/example.py && [ -e acme-kotlin/lib/one.txt ]'
run embed --for acme.kotlin -o "else where/kit" --json
check "-o, and what was done as JSON" python3 -c 'import json, os; d = json.load(open("said.txt")); assert d["ok"] and d["kit"] == "acme.kotlin" and d["folder"].endswith("else where/kit") and "lib/one.txt" in d["files"] and os.path.isfile("else where/kit/README.md")'
mkdir outside linked; ln -s "$work/outside" linked/lib; run embed --for acme.kotlin -o linked
check "nothing is written through a link" eval '[ $code = 1 ] && [ -z "$(ls outside)" ] && [ ! -e linked/README.md ]'

# Folders that came from somebody else. (On a disk that tells capitals and accents apart, LIB is another folder than lib: nothing goes out either way.)
out() { [ "$(cat outside/precious.txt)" = precious ] && [ "$(ls outside)" = precious.txt ]; }
echo precious > outside/precious.txt
mkdir near; ln -s "$work/outside/precious.txt" near/example.py.coming; echo mine > near/README.md.coming; run embed --for acme.kotlin -o near
check "a name beside the kit's is nobody's business: its file and its link stay" eval 'out && [ -L near/example.py.coming ] && [ "$(cat near/README.md.coming)" = mine ]'
mkdir capitals; ln -s "$work/outside" capitals/LIB; run embed --for acme.kotlin -o capitals
check "a link in capitals is a link" out
makes accents 'files[folder + "/caf\u00e9/one.txt"] = "x"'; gives accents accents; mkdir accented; python3 -c 'import os, sys; os.symlink(sys.argv[1], "accented/cafe\u0301")' "$work/outside"; run embed --for accents.accents -o accented
check "a link whose accent is written otherwise, too" out
mkdir file; ln -s "$work/outside/precious.txt" file/EXAMPLE.PY; run embed --for acme.kotlin -o file --force
check "a link to a file is not followed, --force or not" out
mkdir -p folder/example.py barred/deep; echo x > barred/lib; run embed --for acme.kotlin -o folder --force; one=$code; run embed --for acme.kotlin -o barred --force
check "a folder for a file, a file for a folder: refused" eval '[ $one = 1 ] && [ $code = 1 ] && [ "$(cat barred/lib)" = x ] && [ ! -e barred/README.md ]'
check "nothing of ours is left on the way" eval '[ -z "$(find . -name ".frog.*" -not -path "./home/*")" ]'
rm outside/precious.txt

run embed --for kotlin; check "an extension's kit has no short name" eval '[ $code = 1 ] && said "no kit named"'
run embed --for nobody.kotlin; check "a kit nobody gives" eval '[ $code = 1 ] && said "frog extension install"'
run embed --for froglet; check "Froglet has a package" eval '[ $code = 0 ] && said "frog add lilyframe.embed"'
"$frog" extension disable acme > /dev/null 2>&1; run embed --for acme.kotlin
check "an extension put aside gives no kit" [ $code = 1 ]
mkdir mine; printf 'include std.dom;\nexport fun App(): Node { return <p>x</p>; }\nextern "app" fun use(item: String);\nexport fun use_(): Void { use("a"); }\n' > mine/hud.fletx; echo hello > mine/photo.txt
makes typed 'more = {"types": "python"}'; gives beta typed; run embed mine/hud.fletx --for beta.typed -o mine/app
check "a page named with it is made ready in the kit, with its bindings" eval '[ $code = 0 ] && [ -s mine/app/page/hud.html ] && [ -s mine/app/hud.py ] && [ -s mine/app/README.md ]'
check "its program is a native library: nothing in a kit runs bytecode" eval 'ls mine/app/page/.lily/froglet/*hud_embed.* | grep -q "\.\(dylib\|so\|dll\)$"'
mkdir -p outside linked1 linked2/page; ln -s "$work/outside" linked1/page; ln -s "$work/outside" linked2/page/.lily; for at in linked1 linked2; do
    run embed mine/hud.fletx --for beta.typed -o $at; check "the page goes through no link either: $at" eval '[ $code = 1 ] && [ -z "$(ls -A outside)" ]'
done
check "the kit is not copied in the page, though it is beside it" eval '[ ! -e mine/app/page/app ] && [ -e mine/app/page/photo.txt ]'

# Archives that are not what they should be.
makes other 'pass'; gives gamma other; printf x >> kits/acme-other-1.0.zip; run embed --for gamma.other
check "an archive that is not the list's is not opened" eval '[ $code = 1 ] && said "SHA-256" && [ ! -e gamma-other ]'
for harm in 'up|files["../out.txt"] = "x"' 'root|files["/tmp/frog-kit-out.txt"] = "x"' 'inner|files[folder + "/../../out.txt"] = "x"' 'back|files[folder + "/..\\\\out.txt"] = "x"' 'nofolder|files = {"README.md": "x"}' \
    'loop|links[folder + "/lib/link"] = "/etc/passwd"' 'git|files[folder + "/.git/config"] = "x"'; do
    kit=${harm%%|*}; makes "$kit" "${harm#*|}"; gives harm "$kit"; run embed --for "harm.$kit" -o "to-$kit"
    check "refused, and nothing outside its folder: $kit" eval '[ ! -e out.txt ] && [ ! -e ../out.txt ] && [ ! -e /tmp/frog-kit-out.txt ] && [ ! -L "to-$kit/lib/link" ] && { [ $code = 1 ] && [ ! -e "to-$kit" ] || [ "$kit" = loop ]; }'
done

# Manifests.
for wrong in 'Upper|more = {"name": "Kotlin"}' 'http|s = {"url": "http://kits.invalid/a.zip", "folder": "a", "bytes": 1, "sha256": "0" * 64}; more = {"systems": {system: s}}' \
    'nosha|s = {"url": "https://kits.invalid/a.zip", "folder": "a", "bytes": 1, "sha256": "x"}; more = {"systems": {system: s}}' 'away|s = {"url": "https://kits.invalid/a.zip", "folder": "../a", "bytes": 1, "sha256": "0" * 64}; more = {"systems": {system: s}}' \
    'big|s = {"url": "https://kits.invalid/a.zip", "folder": "a", "bytes": 10 ** 12, "sha256": "0" * 64}; more = {"systems": {system: s}}' 'escape|more = {"run": "echo \x1b[2J"}' 'norun|more = {"run": ""}' 'cobol|more = {"types": "cobol"}'; do
    kit=$(printf %s "${wrong%%|*}" | tr 'A-Z' 'a-z'); makes "$kit" "${wrong#*|}"; gives wrong "$kit"
    check "an extension with such a kit is not installed: $kit" eval '[ $code != 0 ] && [ ! -e "$HOME/.frog/extensions/wrong" ]'
done
python3 - <<'P'
import json; m = json.load(open("ext-acme/frog-extension.json")); m.update(id="false", publisher="LilyFrame"); json.dump(m, open("false.json", "w"))
P
mkdir -p ext-false && cp false.json ext-false/frog-extension.json && "$frog" extension pack ext-false -o false.frogpkg > said.txt 2>&1 && "$frog" extension install false.frogpkg --yes > said.txt 2>&1; run embed --for
check "one that signs with LilyFrame's name is told by its own" eval 'said "^  false.kotlin .*by LilyFrame (extension false)" && said "^  python .*by LilyFrame$"'
gives lilyframe kotlin
check "nor one that takes LilyFrame's name" [ $code != 0 ]
mkdir -p "$HOME/.frog/extensions/acme"; echo '{' > "$HOME/.frog/extensions/acme/frog-extension.json"; "$frog" extension enable acme > /dev/null 2>&1; run embed --for
check "a manifest spoiled later is said, and the others are listed" eval '[ $code = 0 ] && said "extension acme" && said "beta.typed"'

# The network: a curl of ours says what it was asked, and gives the archive or another.
unset FROG_KITS; makes net; gives net net
cat > bin/curl <<'C'
#!/bin/sh
printf '%s\n' "$@" > "$WORK/asked.txt"
while [ $# -gt 0 ]; do case $1 in --output) to=$2; shift;; https:*) from=$1;; esac; shift; done
[ -n "$SPOILED" ] && { echo "not a zip" > "$to"; exit 0; }
[ -n "$ABSENT" ] && exit 22
cp "$WORK/kits/${from##*/}" "$to"
C
chmod +x bin/curl; export WORK=$work SPOILED= ABSENT= PATH=$work/bin:$PATH
run embed --for net.net --offline; check "--offline does not ask the network" eval '[ $code = 1 ] && [ ! -e asked.txt ] && [ ! -e net-net ]'
SPOILED=1 run embed --for net.net; check "what comes and is another is refused, and not kept" eval '[ $code = 1 ] && said "SHA-256" && [ ! -e net-net ] && [ -z "$(ls "$HOME/.frog/cache/kits")" ]'
ABSENT=1 run embed --for net.net; check "what does not come is said" eval '[ $code = 1 ] && said "could not be downloaded" && [ ! -e net-net ]'
run embed --for net.net; check "it says the host it comes from" said "from kits.invalid"
check "it comes by https alone, even when sent elsewhere" eval '[ $code = 0 ] && [ -e net-net/README.md ] && [ "$(grep -A1 -e "^--proto-redir$" asked.txt | tail -1)" = "=https" ] && [ "$(grep -A1 -e "^--proto$" asked.txt | tail -1)" = "=https" ]'
rm -rf asked.txt net-net; run embed --for net.net --offline; check "then it is on this machine" eval '[ $code = 0 ] && [ ! -e asked.txt ] && [ -e net-net/README.md ]'
for kept in "$HOME"/.frog/cache/kits/*.zip; do printf x >> "$kept"; done; run embed --for net.net --offline -o again; check "one spoiled there is not taken" eval '[ $code = 1 ] && [ ! -e again ]'
check "nothing of any kit ran" eval '[ -z "$(find "$work" -name ran)" ]'
echo "$((all - bad)) of $all"
[ $bad = 0 ]
