#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/Translate.sh /absolute/path/to/frog [work folder]
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=${2:-$(mktemp -d)}
mkdir -p "$work"
cp "$root"/Examples/modular/translate/* "$work/"
cd "$work"

"$frog" help translate | grep -F 'frog translate <file> --to <target.fgram>' > /dev/null
"$frog" explain FLW1202 | grep -F 'FLW1202:' > /dev/null

refuse() {
    local code=$1 place=$2 status=0
    shift 2
    "$frog" translate "$@" > out 2> err || status=$?
    if [[ $status == 0 || -s out ]] || ! grep -Fq "$code" err || ! grep -Fq "$place" err; then
        echo "Expected $code at $place for $* (exit $status)" >&2
        cat out err >&2
        exit 1
    fi
}

# Different names, token classes, precedences, a named call, an alias and a prefix operator.
"$frog" translate example.sums --to words.fgram > result.words
"$frog" translate example.words --to=sums.fgram > result.sums
for lang in sums words; do
    [[ $(cat "result.$lang") == "$(cat "example.$lang")" ]]
    "$frog" lower "result.$lang" > "$lang.flet.txt"
done
cmp sums.flet.txt words.flet.txt
[[ $(cat sums.flet.txt) == $'print((2 + (5 * 8)));\nprint((((-1) + 3) + 4));' ]]
"$frog" translate result.words --to sums.fgram > back.sums
"$frog" translate result.sums --to words.fgram > back.words
cmp result.sums back.sums
cmp result.words back.words
"$frog" translate example.sums --to words.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
data = json.loads(pathlib.Path("map.json").read_text())
text = pathlib.Path("result.words").read_text()
source = pathlib.Path("example.sums").read_text()
at = 0
for segment in data["segments"]:
    assert segment["generatedStart"] == at
    start = segment["sourceStart"]
    before = source[start:start+segment["sourceLength"]]
    after = text[at:at+segment["generatedLength"]]
    if segment["verbatim"]:
        assert before == after
    if after in ("plus", "times", "minus"):
        assert before == dict(plus="+", times="*", minus="-")[after]
    at += segment["generatedLength"]
assert at == len(text) and any(s["verbatim"] for s in data["segments"])
PY

# No output, even for the first line that the target could translate.
printf 'show 7\nshow 2 + 5 * 8\n' > second.sums
sed '/left "times"/d' words.fgram > missing.fgram
refuse 'core.multiply' 'second.sums:2:12' second.sums --to missing.fgram
sed 's/Item = Integer \/ Together/Item = Integer/' words.fgram > flat.fgram
refuse FLW1202 'second.sums:2:12' second.sums --to flat.fgram
sed 's/\[0-9\]/[0-7]/' words.fgram > octal.fgram
refuse FLW1001 'second.sums:2:14' second.sums --to octal.fgram
printf 'show 1\nshow @\n' > invalid.sums
refuse FLW1001 'invalid.sums:2:6' invalid.sums --to words.fgram
refuse usage 'target.fgram' example.sums
refuse FLW1000 'absent.fgram' example.sums --to absent.fgram
sed 's/core.negate(value)/core.noSuchCall(value)/' words.fgram > broken.fgram
refuse FLW1000 'broken.fgram:18:' example.sums --to broken.fgram

# An earlier PEG branch changes the core tree even though it produces identical Froglet text.
sed -e 's/entries:Answer+/entries:Entry+/' -e '/^rules {/a\
    Entry = Other / Answer\
    Other = "answer" "is" total:Calculation
' -e '/^lower {/a\
    Other = core.statements(core.print(total))
' words.fgram > shadow.fgram
refuse FLW1202 'changes the core operations at core.print' example.sums --to shadow.fgram

# Emitting identical Froglet text is insufficient evidence for the meaning of a quoted template.
sed 's/Show = core.print(value)/Show = "print({value});"/' sums.fgram > opaque.fgram
sed 's/sums = "sums.fgram"/sums = "opaque.fgram"/' project.pad > changed.pad
cp changed.pad project.pad
refuse 'no identifiable core operation' 'example.sums:1:1' example.sums --to words.fgram
sed 's/core.multiply(left, right)/"({left} * {right})"/' sums.fgram > opaque.fgram
refuse FLW1202 'second.sums:2:12' second.sums --to words.fgram

# Nested core calls, a reversed surface order and an alphabet without spaces.
cat > sums.fgram <<'GRAM'
language subtract { start = File }
tokens {
    token N = /[0-9]+/
    keywords "-"
}
rules { File = a:N "-" b:N EOF }
lower { File = core.module(core.print(core.subtract(a, b))) }
GRAM
cat > words.fgram <<'GRAM'
language take { start = Page }
tokens {
    token NUMBER = /[0-9]+/
    keywords "<"
}
rules { Page = less:NUMBER "<" from:NUMBER EOF }
lower { Page = core.module(core.print(core.subtract(from, less))) }
GRAM
cp "$root/Examples/modular/translate/project.pad" project.pad
printf '19-4' > diff.sums
"$frog" translate diff.sums --to words.fgram > diff.words
[[ $(cat diff.words) == '4<19' ]]
"$frog" translate diff.words --to sums.fgram > back.sums
cmp diff.sums back.sums
echo 'translate: both round trips, core calls, operators, maps and refusals passed'
