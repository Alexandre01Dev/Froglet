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

# The real countdown, including a two-command loop, a nested alternative and a
# final branch with no alternative. Only the canonical spelling needs to be stable.
mkdir -p countdown
cp "$root"/Examples/modular/countdown/* countdown/
cd countdown
"$frog" translate example.count --to march.fgram > result.march
[[ $(cat result.march) == "$(cat example.march)" ]]
"$frog" translate result.march --to count.fgram > back.count
"$frog" translate back.count --to march.fgram > again.march
cmp result.march again.march
"$frog" translate example.march --to count.fgram > result.count
cmp back.count result.count
"$frog" lower example.count > original.flet.txt
for file in result.march back.count example.march; do
    "$frog" lower "$file" > translated.flet.txt
    cmp original.flet.txt translated.flet.txt
done

# The two "do" markers belong to different statements. Indentation has mapped
# segments too, and changing precedence must keep the original operator spans.
"$frog" translate example.count --to march.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
text = pathlib.Path("result.march").read_text()
source = pathlib.Path("example.count").read_text()
at, markers, operators = 0, [], []
for segment in json.loads(pathlib.Path("map.json").read_text())["segments"]:
    assert segment["generatedStart"] == at
    start, size = segment["sourceStart"], segment["sourceLength"]
    assert 0 <= start <= start + size <= len(source)
    before = source[start:start+size]
    after = text[at:at+segment["generatedLength"]]
    if segment["verbatim"]:
        assert before == after
    if after == "do":
        markers.append(before.split()[0])
    if after in ("mod", "equals", "minus"):
        operators.append((after, before))
    at += segment["generatedLength"]
assert at == len(text) and markers == ["if", "set"]
assert operators == [("mod", "%"), ("equals", "=="), ("minus", "-")]
PY

# Comments precede the entire repeated group, including "do". Read them back
# through both grammars and compare the actual lowering in both directions.
"$frog" translate notes.count --to march.fgram > annotated.march
[[ $(cat annotated.march) == "$(cat notes.march)" ]]
"$frog" translate annotated.march --to count.fgram > annotated.count
[[ $(cat annotated.count) == "$(sed 's/;/ ;/' notes.count)" ]]
"$frog" translate annotated.count --to march.fgram > again.march
cmp annotated.march again.march
"$frog" lower notes.count > notes.txt
for source in example notes; do
    "$frog" translate "$source.count" --to steps.fgram > "$source.steps"
    sed -e 's/;$//' -e 's/ {$//' -e 's/} else$/else/' -e '/^[ ]*}$/d' "$source.count" > expected.steps
    [[ $(cat "$source.steps") == "$(cat expected.steps)" ]]
    "$frog" translate "$source.steps" --to count.fgram > restored.count
    "$frog" translate restored.count --to steps.fgram > restored.steps
    cmp "$source.steps" restored.steps
    "$frog" lower "$source.count" > before.txt
    "$frog" lower "$source.steps" > after.txt
    cmp before.txt after.txt
done
sed 's/body:Step+ DEDENT/body:Step+/' steps.fgram > open.fgram
refuse FLW1202 'example.count:4:1' example.count --to open.fgram
# Two consecutive dedents, a non-BMP character and a comment after both blocks.
cat > deep.count <<'COUNT'
let n = 1;
if n > 0 {
    if n > 0 {
        # Inside 🐸
        show n;
    }
}
# Outside
show 42;
COUNT
"$frog" translate deep.count --to steps.fgram > deep.steps
"$frog" translate deep.count --to steps.fgram --map > deep.json
"$frog" translate deep.steps --to count.fgram > deep-back.count
"$frog" translate deep-back.count --to steps.fgram > deep-back.steps
cmp deep.steps deep-back.steps
python3 - <<'PY'
import json, pathlib
text = pathlib.Path("deep.steps").read_text()
assert "        # Inside 🐸\n        show n\n# Outside\nshow 42" in text, text
src = pathlib.Path("deep.count").read_text().encode("utf-16-le")
dst = text.encode("utf-16-le")
at = 0
seen = []
for seg in json.loads(pathlib.Path("deep.json").read_text())["segments"]:
    assert 2 * seg["generatedStart"] == at
    start = 2 * seg["sourceStart"]
    end = start + 2 * seg["sourceLength"]
    assert 0 <= start <= end <= len(src)
    stop = at + 2 * seg["generatedLength"]
    if seg["verbatim"]:
        assert src[start:end] == dst[at:stop]
        seen.append(dst[at:stop].decode("utf-16-le"))
    at = stop
assert at == len(dst) and "42" in seen, seen
PY
cp steps.fgram explicit.fgram
echo 'lower { INDENT = "{" }' >> explicit.fgram
refuse FLW1202 'example.count:4:1' example.count --to explicit.fgram
for file in annotated.march annotated.count; do
    "$frog" lower "$file" > translated.txt
    cmp notes.txt translated.txt
done

# Leading and final comments share the same marker and UTF-16 mapping rules.
# Include empty bodies, CRLF, trailing spaces and a last line without a newline.
printf 'show 1;\r\n  #\r\n  #  frog 🐸 // #  \r\nshow 2;\r\n  # end 🐸  \r\n\r\n#' > unicode.count
"$frog" translate unicode.count --to march.fgram > unicode.march
"$frog" translate unicode.count --to march.fgram --map > changed.json
"$frog" translate unicode.count --to count.fgram > same.count
"$frog" translate unicode.count --to count.fgram --map > same.json
python3 - <<'PY'
import json, pathlib
def units(path):
    return pathlib.Path(path).read_bytes().decode().encode('utf-16-le')
def part(text, start, length):
    assert 0 <= 2 * start < 2 * (start + length) <= len(text)
    return text[2*start:2*(start+length)].decode('utf-16-le')
source = units("unicode.count")
body = "  frog 🐸 // #  "
tail = " end 🐸  "
for file, name, marker in [("unicode.march", "changed", "//"), ("same.count", "same", "#")]:
    text = units(file)
    lines = text.decode("utf-16-le").split("\n")
    assert lines[1:3] == [marker, marker + body]
    assert lines[4:] == [marker + tail, marker]
    at, notes, gaps = 0, [], []
    for s in json.loads(pathlib.Path(name + ".json").read_text())["segments"]:
        assert s["generatedStart"] == at
        before = part(source, s["sourceStart"], s["sourceLength"])
        after = part(text, at, s["generatedLength"])
        if s["verbatim"]:
            assert before == after
        if after in (marker, marker + body, body, marker + tail, tail):
            notes.append((before, after, s["verbatim"]))
        if after == "\n":
            assert not s["verbatim"]
            gaps.append(before)
        if at + s["generatedLength"] == len(text) // 2:
            assert s["sourceStart"] == len(source) // 2 - 1
        at += s["generatedLength"]
    assert 2 * at == len(text)
    assert gaps[-2:] == ["#" + tail, "#"]
    if marker == "//":
        changed = ("#", "//", False)
        assert notes == [changed, changed, (body, body, True), changed, (tail, tail, True), changed]
    else:
        assert notes == [("#", "#", True), ("#" + body, "#" + body, True),
                         ("#" + tail, "#" + tail, True), ("#", "#", True)]
PY

# The file ends with two implicit dedents. Write the footer outside both
# blocks and keep the leading comment on the nested statement.
sed '/^# Outside/,$d' deep.count > footer.count
printf '# first\n# last\n' >> footer.count
"$frog" translate footer.count --to steps.fgram > footer.steps
"$frog" translate footer.steps --to march.fgram > footer.march
[[ $(tail -n 4 footer.march) == $'    end\nend\n// first\n// last' ]]
"$frog" translate footer.march --to steps.fgram > back.steps
cmp footer.steps back.steps
"$frog" lower footer.count > original.txt
for file in footer.steps footer.march; do
    "$frog" lower "$file" > translated.txt
    cmp original.txt translated.txt
done

# Do not silently drop unsupported trivia. An earlier untyped skip can win
# even though the target declares a matching comment and still lowers identically.
sed '/skip COMMENT/d' march.fgram > plain.fgram
refuse FLW1202 'unicode.count:2:3' unicode.count --to plain.fgram
refuse 'cannot represent this comment' 'unicode.count:2:3' unicode.count --to plain.fgram --map
sed '/skip COMMENT/{h;s/COMMENT/IGNORED/;s/ as comment//;p;g;}' march.fgram > hidden.fgram
refuse FLW1202 'unicode.count:2:3' unicode.count --to hidden.fgram --map
sed '/skip COMMENT/{h;s/COMMENT/LONG/;s|\*/ as|*\\n/ as|;p;g;}' march.fgram > longer.fgram
refuse 'changes a leading comment' 'unicode.count:2:3' unicode.count --to longer.fgram
sed '/skip SPACE/s/\\r\\n//' march.fgram > single-line.fgram
refuse 'cannot represent this comment' 'unicode.count:2:3' unicode.count --to single-line.fgram
printf 'show 1; # trailing\nshow 2;\n' > stray.count
refuse FLW1202 'stray.count:1:9' stray.count --to march.fgram
printf 'show 1; # inline at EOF' > stray.count
refuse FLW1202 'stray.count:1:9' stray.count --to march.fgram --map
printf 'if 1 > 0 {\n    show 1;\n    # before the closing brace\n}\n' > stray.count
refuse FLW1202 'stray.count:3:5' stray.count --to march.fgram
printf 'if 1 > 0\n    show 1\n    # inside or outside?' > stray.steps
refuse FLW1202 'stray.steps:3:5' stray.steps --to count.fgram --map
printf 'show 1;\n# first\n# last\n' > tail.count
for target in plain single-line hidden; do
    refuse FLW1202 'tail.count:2:1' tail.count --to "$target.fgram"
    refuse FLW1202 'tail.count:2:1' tail.count --to "$target.fgram" --map
done
refuse 'changes a trailing comment' 'tail.count:2:1' tail.count --to longer.fgram
refuse FLW1202 'tail.count:2:1' tail.count --to longer.fgram --map
printf 'show 1 +\n  # inside an expression\n  2;\n' > stray.count
refuse FLW1202 'stray.count:2:3' stray.count --to march.fgram
sed '/skip NOTE/s/ as comment//' count.fgram > untyped.fgram
sed 's/"count.fgram"/"untyped.fgram"/' project.pad > changed.pad
cp changed.pad project.pad
refuse 'cannot discard skipped text' 'unicode.count:2:3' unicode.count --to march.fgram
refuse 'cannot discard skipped text' 'tail.count:2:1' tail.count --to march.fgram --map
cp "$root/Examples/modular/countdown/project.pad" project.pad

# Copy a literal comment unchanged. If only the last comment has no spelling,
# neither the translated program nor the preceding comment may leak out.
sed -e 's/steps:Step+/steps:Step*/' -e '/^tokens {/a\
    skip EXTRA = "(*done*)" as comment
' count.fgram > flexible.fgram
sed '/languages {/a\
        flexible = "flexible.fgram"
' project.pad > changed.pad
cp changed.pad project.pad
printf 'show 42;\n# first\n(*done*)' > last.flexible
"$frog" translate last.flexible --to flexible.fgram > copied.flexible
[[ $(cat copied.flexible) == $'show 42 ;\n# first\n(*done*)' ]]
refuse 'cannot represent this comment' 'last.flexible:3:1' last.flexible --to march.fgram
refuse FLW1202 'last.flexible:3:1' last.flexible --to march.fgram --map
printf '# no program\n' > alone.flexible
refuse FLW1202 'alone.flexible:1:1' alone.flexible --to flexible.fgram
cp "$root/Examples/modular/countdown/project.pad" project.pad

# An optional group wraps the entire argument, once. A repeated group wraps
# each element separately. Both preserve order and support an empty slot.
printf 'if n > 1 { show 1; show 2; } else { show n; show 0; }\n' > many.count
"$frog" translate many.count --to march.fgram > many.march
[[ $(cat many.march) == $'when n above 1 then\n    say 1\n    say 2\notherwise\n    say n\n    say 0\nend' ]]
"$frog" translate many.march --to count.fgram > many-back.count
"$frog" lower many.count > many.flet.txt
"$frog" lower many-back.count > back.flet.txt
cmp many.flet.txt back.flet.txt
sed 's/action:Command)+/action:Command)*/' march.fgram > empty.fgram
sed '/languages {/a\
        empty = "empty.fgram"\
        kept = "kept.fgram"
' project.pad > changed.pad
cp changed.pad project.pad
printf 'repeat while 0 above 1 done' > zero.empty
"$frog" translate zero.empty --to empty.fgram > back.empty
cmp zero.empty back.empty

refuse "missing required group 'action'" 'zero.empty:1:1' zero.empty --to march.fgram
sed 's/negative:Command+/negative:Command/' march.fgram > one.fgram
refuse "'negative' needs one value, got 2" 'many.count:1:1' many.count --to one.fgram
sed 's/("otherwise" negative:Command+)?/"otherwise" negative:Command+/' march.fgram > required.fgram
refuse "'negative' needs at least one value" 'example.count:14:1' example.count --to required.fgram
sed 's/action:Command/action:Command+/' march.fgram > split.fgram
refuse "cannot split 'action'" 'example.count:4:1' example.count --to split.fgram
sed 's/action:Command)+ "done"/action:Command)+ "done"?/' march.fgram > uncounted.fgram
refuse 'needs labelled positions' 'example.count:4:1' example.count --to uncounted.fgram
sed 's/action:Command)+/action:Command extra:Command)+/' march.fgram > ambiguous.fgram
refuse "no argument for group label 'extra'" 'example.count:4:1' example.count --to ambiguous.fgram
sed 's/ \/ Group//' march.fgram > flat.fgram
refuse 'core.remainder' 'example.count:5:10' example.count --to flat.fgram

# An earlier alternative in the loop changes the tree without changing the emitted Froglet.
sed -e 's/Put \/ Increase/Put \/ Shadow \/ Increase/' -e '/^rules {/a\
    Shadow = "increase" counter:NAME "by" amount:Formula
' -e '/^lower {/a\
    Shadow = core.statements(core.addTo(counter, amount))
' march.fgram > shadow.fgram
refuse 'changes the core operations at core.addTo' 'example.count:6:9' example.count --to shadow.fgram --map

# Pair the two branches by index. The prefix and its comment belong to the first
# statement of each pair, while the numbers retain their own source positions.
"$frog" translate choices.count --to pairs.fgram > result.pairs
[[ $(cat result.pairs) == "$(cat choices.pairs)" ]]
"$frog" translate result.pairs --to count.fgram > back.count
"$frog" translate back.count --to pairs.fgram > again.pairs
cmp result.pairs again.pairs
"$frog" lower choices.count > choices.txt
for file in result.pairs back.count; do
    "$frog" lower "$file" > translated.txt
    cmp choices.txt translated.txt
done
"$frog" translate choices.count --to pairs.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
source = pathlib.Path("choices.count").read_text()
text = pathlib.Path("result.pairs").read_text()
prefixes, numbers = [], []
for s in json.loads(pathlib.Path("map.json").read_text())["segments"]:
    start, at = s["sourceStart"], s["generatedStart"]
    before = source[start:start+s["sourceLength"]]
    after = text[at:at+s["generatedLength"]]
    if after == "pair":
        prefixes.append(before)
    if after.isdigit():
        assert s["verbatim"] and before == after
        numbers.append(before)
assert prefixes == ["show 11;", "show 12;"]
assert numbers == ["2", "1", "11", "21", "12", "22"]
PY

# No truncation or padding, even if one of the two lists is empty.
sed '/show 22;/d' choices.count > short.count
refuse 'different lengths (2 and 1)' 'short.count:4:5' short.count --to pairs.fgram
sed '/show 12;/d' choices.count > long.count
refuse 'different lengths (1 and 2)' 'long.count:6:5' long.count --to pairs.fgram --map
printf 'if 2 > 1 { show 1; }\n' > single.count
refuse 'different lengths (1 and 0)' 'single.count:1:12' single.count --to pairs.fgram
sed 's/no:Command/no:Command+/' pairs.fgram > split.fgram
"$frog" translate choices.count --to split.fgram > split.pairs
cmp result.pairs split.pairs
"$frog" translate long.count --to split.fgram > split.txt
[[ $(cat split.txt) == $'when 2 above 1\n    // First choice\n    pair say 11 or\n        say 21\n        say 22\nend' ]]
sed '/show 22;/a\
    show 23;
' choices.count > many.count
refuse "cannot split 'no'" 'many.count:1:1' many.count --to split.fgram
refuse "cannot split 'no'" 'short.count:1:1' short.count --to split.fgram --map
sed 's/no:Command/no:Command?/' pairs.fgram > maybe.fgram
"$frog" translate choices.count --to maybe.fgram > maybe.pairs
cmp result.pairs maybe.pairs
"$frog" translate single.count --to maybe.fgram > maybe.txt
grep -q 'pair say 1 or' maybe.txt
refuse "cannot split 'no'" 'short.count:1:1' short.count --to maybe.fgram
sed 's/no:Command/no:Command*/' pairs.fgram > any.fgram
refuse "cannot split 'no'" 'choices.count:1:1' choices.count --to any.fgram
printf 'if 2 > 1 { show 11; show 12; }\n' > none.count
"$frog" translate none.count --to any.fgram > none.txt
[[ $(grep -c 'pair say .* or' none.txt) == 2 ]]
sed 's/no:Command/no:Command no:Command/' pairs.fgram > duplicate.fgram
refuse "duplicate group label 'no'" 'choices.count:1:1' choices.count --to duplicate.fgram

# The target reads a different operation at the second position, even though
# both lowerings print the very same Froglet.
sed -e 's/no:Command/no:Other/' -e '/^rules {/a\
    Other = Shadow / Say\
    Shadow = "say" value:NUMBER
' -e '/^lower {/a\
    Shadow = core.statements(core.print(value))
' pairs.fgram > shadow.fgram
refuse 'changes the core operations at core.print' 'choices.count:6:5' choices.count --to shadow.fgram --map

# A single optional group can hold different numbers of statements per label.
# Its absence consumes all its empty slots; a present group must satisfy each +.
sed 's/yes:Command "or" no:Command)+/yes:Command+ "or" no:Command+)?/' pairs.fgram > optional.fgram
"$frog" translate short.count --to optional.fgram > optional.txt
[[ $(cat optional.txt) == $'when 2 above 1 pair\n    // First choice\n    say 11\n    say 12\nor\n    say 21\nend' ]]
refuse "'no' needs at least one value" 'single.count:1:1' single.count --to optional.fgram
# The first slot alone cannot decide whether this group is present.
sed 's/yes:Command+ "or" no:Command+/no:Command* "or" yes:Command+/' optional.fgram > reversed.fgram
"$frog" translate single.count --to reversed.fgram > reversed.txt
[[ $(cat reversed.txt) == $'when 2 above 1 pair or\n    say 1\nend' ]]
sed 's/no:Command)+/no:Command)*/' pairs.fgram > empty.fgram
printf 'when 2 above 1 end' > neither.empty
for target in empty optional; do
    "$frog" translate neither.empty --to "$target.fgram" > neither.txt
    cmp neither.empty neither.txt
done
refuse "missing required group 'yes'" 'neither.empty:1:1' neither.empty --to pairs.fgram

# An inner choice uses the same slot on both arms. The core operation selects
# the spelling on each iteration; the optional prefix vanishes with its value.
sed -e 's/keywords "when"/keywords "otherwise" "when"/' \
    -e 's/"or" no:Command/("or" no:Say \/ "otherwise" no:When)?/' pairs.fgram > nested.fgram
sed '/languages {/a\
        nested = "nested.fgram"
' project.pad > changed.pad
cp changed.pad project.pad
cat > nested.count <<'COUNT'
if 2 > 1 {
    # First 🐸
    show 11;
    show 12;
} else {
    show 21;
    # Nested 🐸
    if 4 > 3 { show 22; }
}
# End
COUNT
"$frog" translate nested.count --to nested.fgram > result.nested
[[ $(cat result.nested) == $'when 2 above 1\n    // First 🐸\n    pair say 11 or say 21\n    pair say 12 otherwise\n    // Nested 🐸\n    when 4 above 3\n        pair say 22\n    end\nend\n// End' ]]
"$frog" translate result.nested --to count.fgram > restored.count
"$frog" translate restored.count --to nested.fgram > again.nested
cmp result.nested again.nested
"$frog" lower nested.count > nested.txt
for file in result.nested restored.count; do
    "$frog" lower "$file" > translated.txt
    cmp nested.txt translated.txt
done
"$frog" translate nested.count --to nested.fgram --map > nested.json
python3 - <<'PY'
import json, pathlib
source = pathlib.Path("nested.count").read_text().encode("utf-16-le")
text = pathlib.Path("result.nested").read_text().encode("utf-16-le")
at, prefixes, copied = 0, [], []
for seg in json.loads(pathlib.Path("nested.json").read_text())["segments"]:
    assert 2 * seg["generatedStart"] == at
    start = 2 * seg["sourceStart"]
    end = start + 2 * seg["sourceLength"]
    assert 0 <= start < end <= len(source)
    stop = at + 2 * seg["generatedLength"]
    before = source[start:end].decode("utf-16-le")
    after = text[at:stop].decode("utf-16-le")
    if seg["verbatim"]:
        assert before == after
        copied.append(after)
    if after in ("pair", "or", "otherwise"):
        prefixes.append((after, before))
    at = stop
assert at == len(text)
assert prefixes == [("pair", "show 11;"), ("or", "show 21;"), ("pair", "show 12;"),
                    ("otherwise", "if 4 > 3 { show 22; }"), ("pair", "show 22;")]
assert copied == ["2", "1", " First 🐸", "11", "21", "12", " Nested 🐸", "4", "3", "22", " End"]
PY
"$frog" translate none.count --to nested.fgram > none.txt
[[ $(cat none.txt) == $'when 2 above 1\n    pair say 11\n    pair say 12\nend' ]]
refuse "cannot split 'no'" 'short.count:1:1' short.count --to nested.fgram --map
refuse "cannot split 'no'" 'long.count:1:1' long.count --to nested.fgram
sed 's/no:When/no:Say/' nested.fgram > overlap.fgram
refuse "ambiguous 'no'" 'choices.count:6:5' choices.count --to overlap.fgram --map
sed 's/no:Say/no:When/' nested.fgram > unmatched.fgram
refuse "no section of 'no'" 'choices.count:6:5' choices.count --to unmatched.fgram
sed 's/no:When/no:Command/' nested.fgram > unknown.fgram
refuse FLW1202 'choices.count:1:1' choices.count --to unknown.fgram

# The earlier PEG arm can still shadow a unique structural match on re-reading.
sed -e 's/"or" no:Say/"or" no:Shadow \/ "or" no:Say/' -e '/^rules {/a\
    Shadow = "say" value:NUMBER
' -e '/^lower {/a\
    Shadow = core.statements(core.print(value))
' nested.fgram > nested-shadow.fgram
refuse 'changes the core operations at core.print' 'nested.count:6:5' nested.count --to nested-shadow.fgram --map

# A nested + or separated list can consume all values for a single pair.
# Across multiple pairs, each must take exactly its minimum.
sed 's/"or" no:Command/("or" no:Command)+/' pairs.fgram > inner.fgram
sed 's/keywords "when"/keywords "," "when"/;s/no:Command/no:Command % ","/' pairs.fgram > list.fgram
for target in inner list; do
    "$frog" translate choices.count --to "$target.fgram" > both.txt
    cmp result.pairs both.txt
    "$frog" translate long.count --to "$target.fgram" > "$target.txt"
    refuse "cannot split 'no'" 'many.count:1:1' many.count --to "$target.fgram" --map
    refuse "cannot split 'no'" 'short.count:1:1' short.count --to "$target.fgram"
done
[[ $(cat inner.txt) == $'when 2 above 1\n    // First choice\n    pair say 11 or say 21\n    or say 22\nend' ]]
[[ $(cat list.txt) == $'when 2 above 1\n    // First choice\n    pair say 11 or say 21 , say 22\nend' ]]
sed '/show 22;/i\
    # Second false statement
' choices.count > commented.count
"$frog" translate commented.count --to inner.fgram > commented.txt
[[ $(tail -n 4 commented.txt) == $'    pair say 12 or\n    // Second false statement\n    say 22\nend' ]]
sed 's/("or" no:Command)+/("or" no:Command)*/' inner.fgram > inner-star.fgram
refuse "cannot split 'no'" 'choices.count:1:1' choices.count --to inner-star.fgram
"$frog" translate none.count --to inner-star.fgram > empty.txt
cmp none.txt empty.txt

# Conversely, the tree matches but the source grammar preserves extra whitespace.
cat > kept.fgram <<'GRAM'
language kept { start = File layout = source }
tokens {
    skip SPACE = /[ \t\n]+/
    keywords "fixed"
}
rules {
    File = Program EOF
    Program = "fixed"
}
lower { Program = core.module(core.print(1)) }
GRAM
printf '  fixed\n' > spaces.kept
refuse 'changes the Froglet lowering' 'spaces.kept:1:3' spaces.kept --to march.fgram

# Scale keeps definitions and calls in the same slot, in two ordered sections.
# Formula exposes the parameter and body, and puts the arguments before the callee.
mkdir -p ../functions/formula
cd ../functions
functions="$root/Examples/modular/functions"
cp "$functions"/{project.pad,scale.fgram,example.scale} .
cp "$functions"/formula/{project.pad,formula.fgram,commas.fgram,example.formula,sum.formula} formula/
"$frog" translate example.scale --to formula/formula.fgram > formula/result.formula
[[ $(cat formula/result.formula) == "$(cat formula/example.formula)" ]]
"$frog" translate formula/result.formula --to scale.fgram > back.scale
[[ $(cat back.scale) == "$(cat example.scale)" ]]
"$frog" translate back.scale --to formula/formula.fgram > formula/again.formula
cmp formula/result.formula formula/again.formula
"$frog" lower example.scale > original.txt
for file in formula/result.formula back.scale; do
    "$frog" lower "$file" > translated.txt
    cmp original.txt translated.txt
done

# The implicit n belongs to the definition. Only copied names and numbers are verbatim.
"$frog" translate example.scale --to formula/formula.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
source = pathlib.Path("example.scale").read_text()
text = pathlib.Path("formula/result.formula").read_text()
at, implicit, copied = 0, [], []
for segment in json.loads(pathlib.Path("map.json").read_text())["segments"]:
    assert segment["generatedStart"] == at
    start = segment["sourceStart"]
    before = source[start:start+segment["sourceLength"]]
    after = text[at:at+segment["generatedLength"]]
    if segment["verbatim"]:
        assert before == after
        copied.append(after)
    if after == "n":
        implicit.append(before)
    at += segment["generatedLength"]
assert at == len(text)
assert implicit == ["scale triple by 3"] * 2 + ["scale twice by 2"] * 2
assert copied == ["triple", "3", "twice", "2", "14", "triple", "9", "twice"]
PY

# Distinguish two core.function patterns by their return expressions. If the
# patterns overlap, the writer must refuse even when a greedy split looks plausible.
sed -e 's/steps:Show+/steps:Offset* steps:Show+/' \
    -e 's/keywords "scale"/keywords "offset" "scale"/' \
    -e '/^    Define = /{p;s/Define = /Offset = /;s/"scale"/"offset"/;s/core.multiply/core.add/;}' \
    scale.fgram > mixed.fgram
printf 'define triple ( n ) = n * 3\ndefine next ( n ) = n + 1\napply 2 to next\n' > formula/mixed.formula
"$frog" translate formula/mixed.formula --to mixed.fgram > mixed.txt
[[ $(cat mixed.txt) == $'scale triple by 3\noffset next by 1\nshow next of 2' ]]
"$frog" translate formula/example.formula --to mixed.fgram > skipped.txt
cmp back.scale skipped.txt
sed 's/core.add/core.multiply/' mixed.fgram > ambiguous.fgram
refuse "ambiguous 'steps'" 'example.formula:1:1' formula/example.formula --to ambiguous.fgram --map

printf 'define triple ( n ) = n * 3\napply 1 to triple\ndefine twice ( n ) = n * 2\n' > formula/late.formula
refuse "'Define' is out of order" 'late.formula:3:1' formula/late.formula --to scale.fgram
printf 'define triple ( n ) = n * 3\n' > formula/only.formula
refuse "missing required section 'Show'" 'only.formula:1:1' formula/only.formula --to scale.fgram
printf 'apply 14 to triple\n' > formula/only.formula
refuse "missing required section 'Define'" 'only.formula:1:1' formula/only.formula --to scale.fgram
for definition in 'triple ( x ) = x * 3' 'triple ( n ) = n + 3' 'triple ( n k ) = n * k'; do
    printf 'define %s\napply 14 to triple\n' "$definition" > formula/changed.formula
    refuse 'no matching form for core.function' 'changed.formula:1:1' formula/changed.formula --to scale.fgram
done
printf 'define triple ( n ) = n * 3\napply 14 2 to triple\n' > formula/extra.formula
refuse "'input' needs one value, got 2" 'extra.formula:2:1' formula/extra.formula --to scale.fgram

# Each % consumes a single slot. Test both rule and token elements, including
# a change of argument order on the surface and an optional list inside a call.
"$frog" translate formula/sum.formula --to formula/commas.fgram > formula/sum.commas
[[ $(cat formula/sum.commas) == $'define sum ( a , b , c ) = a + b + c\nsum ( 10 , 12 , 20 )' ]]
"$frog" translate formula/sum.commas --to formula/formula.fgram > formula/back.formula
"$frog" translate formula/back.formula --to formula/commas.fgram > formula/back.commas
cmp formula/sum.commas formula/back.commas
"$frog" lower formula/sum.formula > sum.txt
for file in formula/sum.commas formula/back.formula; do
    "$frog" lower "$file" > translated.txt
    cmp sum.txt translated.txt
done
"$frog" translate formula/sum.formula --to formula/commas.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
source = pathlib.Path("formula/sum.formula").read_text()
text = pathlib.Path("formula/sum.commas").read_text()
at, separators, copied = 0, [], []
for s in json.loads(pathlib.Path("map.json").read_text())["segments"]:
    assert s["generatedStart"] == at
    before = source[s["sourceStart"]:][:s["sourceLength"]]
    after = text[at:at+s["generatedLength"]]
    if after == ",":
        assert not s["verbatim"]
        separators.append(before)
    if s["verbatim"]:
        assert before == after
        copied.append(after)
    at += s["generatedLength"]
assert at == len(text) and separators == ["b", "c", "12", "20"]
assert copied == ["sum", "a", "b", "c", "a", "b", "c", "sum", "10", "12", "20"]
PY
printf 'zero ( )\none ( 42 )' > formula/small.commas
"$frog" translate formula/small.commas --to formula/commas.fgram > small.txt
cmp formula/small.commas small.txt
sed 's/(arguments:NUMBER % ",")?/arguments:NUMBER % ","/' formula/commas.fgram > formula/required.fgram
refuse "'arguments' needs at least one value" 'small.commas:1:1' formula/small.commas --to formula/required.fgram
sed 's/keywords ","/token COMMA = ","/;s/% ","/% COMMA/g' formula/commas.fgram > formula/named.fgram
"$frog" translate formula/sum.formula --to formula/named.fgram > named.txt
cmp formula/sum.commas named.txt
sed 's/COMMA = ","/COMMA = \/[,:]\//' formula/named.fgram > formula/variable.fgram
refuse FLW1202 'sum.formula:1:1' formula/sum.formula --to formula/variable.fgram --map
sed 's/(arguments:NUMBER % ",")?/(arguments:NUMBER % ",")+/' formula/commas.fgram > formula/nested.fgram
refuse FLW1202 'sum.formula:2:1' formula/sum.formula --to formula/nested.fgram

# The two operation declarations resolve fraction.flet from different folders.
# The input and result also live in different folders, so even the generated aliases differ.
mkdir -p ../division
cp -R "$root"/Examples/modular/division/* ../division/
cd ../division
"$frog" translate symbolic/example.calc --to parts.fgram > result.parts
[[ $(cat result.parts) == 'out of 2 take 5' ]]
"$frog" translate result.parts --to symbolic.fgram > symbolic/back.calc
[[ $(cat symbolic/back.calc) == '5 / 2' ]]
"$frog" lower symbolic/example.calc > original.txt
"$frog" lower symbolic/back.calc > back.txt
cmp original.txt back.txt
"$frog" lower result.parts > parts.txt
[[ $(cat original.txt) == $'print(__from____fraction.divide(5, 2));\ninclude "../fraction.flet" as __from____fraction;' ]]
[[ $(cat parts.txt) == $'print(__from_fraction.divide(5, 2));\ninclude "fraction.flet" as __from_fraction;' ]]
"$frog" translate symbolic/example.calc --to parts.fgram --map > map.json
python3 - <<'PY'
import json, pathlib
source = pathlib.Path("symbolic/example.calc").read_text()
text = pathlib.Path("result.parts").read_text()
copied = []
for s in json.loads(pathlib.Path("map.json").read_text())["segments"]:
    if s["verbatim"]:
        before = source[s["sourceStart"]:][:s["sourceLength"]]
        after = text[s["generatedStart"]:][:s["generatedLength"]]
        assert before == after
        copied.append(after)
assert copied == ["2", "5"]
PY

# Same function name and identical file contents do not identify a module.
mkdir -p other
cp fraction.flet other/
sed 's|from "fraction.flet"|from "other/fraction.flet"|' symbolic.fgram > other.fgram
refuse 'no matching form for math.divide' 'result.parts:1:1' result.parts --to other.fgram --map
refuse 'no matching form for math.divide' 'result.parts:1:1' result.parts --to integer.fgram
# Changing a parameter kind can leave the generated call byte-for-byte identical.
sed 's/a: Expression/a: Name/' symbolic.fgram > changed.fgram
refuse 'no matching form for math.divide' 'result.parts:1:1' result.parts --to changed.fgram

# The writer finds Share, but the first alternative reads a call to another module.
sed -e 's/value:Share/value:Choice/' -e '/^rules {/a\
    Choice = Wrong / Share\
    Wrong = "out" "of" total:NUMBER "take" amount:NUMBER
' -e '/^lower {/a\
    Wrong = other.divide(amount, total)
' parts.fgram > shadow.fgram
echo 'operations other { divide(a: Expression, b: Expression): Expression = from "other/fraction.flet" }' >> shadow.fgram
refuse 'changes the core operations at math.divide' 'symbolic/example.calc:1:1' symbolic/example.calc --to shadow.fgram --map

# Matching the exact same module and tree still requires the whole lowering to agree.
sed -e 's/start = Page/start = Wrapper layout = source/' -e '/^rules {/a\
    Wrapper = Page EOF
' -e 's/Page = value:Share EOF/Page = value:Share/' parts.fgram > padded.fgram
sed '/parts = /a\
        padded = "padded.fgram"
' project.pad > new.pad
cp new.pad project.pad
printf '  out of 2 take 5\n' > leading.padded
refuse 'changes the Froglet lowering' 'leading.padded:1:3' leading.padded --to symbolic.fgram

# The grant in this project is for lowering. Neither side of translate gets it.
mkdir -p ../kernel
cp "$root"/Examples/modular/kernel-extension/* ../kernel/
cd ../kernel
sed '/kernel = /d;s/language calc/language plain/;s/calc.combine/core.multiply/' calc.fgram > plain.fgram
sed 's/languages { calc/languages {\
        plain = "plain.fgram"\
        calc/' project.pad > new.pad
cp new.pad project.pad
cp totals.calc totals.plain
refuse FLET1750 'calc.kernel' totals.calc --to plain.fgram
refuse FLET1750 'calc.kernel' totals.plain --to calc.fgram --map
echo 'translate: round trips, comments, functions, lists, blocks, grouped labels, core calls, local modules, operators, maps and refusals passed'
