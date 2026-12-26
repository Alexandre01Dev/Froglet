#!/usr/bin/env bash
# `frog doc --json`, `frog doc` (the documentation package, .frog/doc) and `frog api diff` in the frog written in Froglet, against
# the C# frog's answers (tests/cli/doc.txt): every kind of declaration, the comments, api blocks, sub-modules, what each change
# to an API needs of the version number; the pages, examples and images of a package, and the frogdoc.json it may write itself.
# Intentional difference in both JSON dumps: only Color owns "Colors."; Red and Mix share its line.
#
#   Tools/FrogCliSelfHost/tests/CliDoc.sh <frog> <work folder> [--write]           (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" doc "$@"

mkdir -p one/knots/ends
cat > one/project.pad <<'P'
project ada.knots {
    version = "1.2.0"
    description = "Knots & \"bends\""
    license = "MIT"
    include std
}
P
cat > one/knots.flet <<'P'
/// Knots for ropes.
/// Two lines.

import ada.knots.ends.{tie};

/// Ties `a` to `b`.
///
/// The longer text, with <tags>.
export fun join(a: String, b: String, times: Int = 1): String {
    return a + b;
}
fun hidden(): Int { return 1; }
/// A rope.
export class Rope : Bend {
    /// Its length.
    var length: Float = 1.0;
    private var secret: Int = 2;
    readonly var name: String;
    init(name: String) { this.name = name; }
    /// Bends it.
    fun bend(by: Float,
             more: List<Map<String, Int>>): Bool { return true; }
    static fun make(): Rope { return Rope("a"); }
}
export interface Bend {
    /// Bends.
    fun bend(by: Float, more: List<Map<String, Int>>): Bool
}
export record Point { x: Float, y: Float }
/// Colors.
export enum Color { Red, Mix(Int, Int) }
export type Meters = Float;
export fun each<T>(items: List<T>, visit: fun(T): Void) {}
export var shared = 3;
P
printf 'export fun tie(): Int? { return null; }\n' > one/knots/ends.flet
printf 'export fun deep() {}\n' > one/knots/ends/deep.flet
printf 'fun testKnots() {}\n' > one/knots_test.flet
printf 'export fun apart() {}\n' > one/apart.flet

f doc one --json
f doc one/knots --json
f doc one --json --output api.json
f doc nowhere --json
f api diff
f api diff one one
f api diff api.json one
f api diff one nowhere
printf '{"a":1}' > bad.json
f api diff bad.json one

cp -R one two
sed -e 's/version = "1.2.0"/version = "1.2.1"/' one/project.pad > two/project.pad
sed -e '/^export type/d' -e 's/, times: Int = 1/, times: Int = 1, tight: Bool = false/' -e 's/^export interface Bend {/export interface Bend {\n    fun undo()/' one/knots.flet > two/knots.flet
printf 'export fun fresh() {}\n' >> two/knots.flet
f api diff one two
f api diff one two --json
f api diff two one
sed -e 's/version = "1.2.0"/version = "2.0.0"/' one/project.pad > two/project.pad
f api diff one two
cp one/knots.flet two/knots.flet; printf 'export fun fresh() {}\n' >> two/knots.flet
sed -e 's/version = "1.2.0"/version = "1.2.5"/' one/project.pad > two/project.pad
f api diff one two
for v in one two; do sed -e 's/version = "1/version = "0/' $v/project.pad > $v/p && cat $v/p > $v/project.pad && rm $v/p; done
f api diff one two
cd two
f api diff ../one
sed -e 's/include std/include std\n    api { ends }/' project.pad > p && cat p > project.pad && rm p
f doc --json
f api diff ../one

cd ..
mkdir empty
f doc empty
f doc one
tree one/.frog/doc
shows one/.frog/doc/frogdoc.json
mkdir -p one/docs/guide one/docs/examples one/docs/.hidden
printf '\xef\xbb\xbf\nSome words\n\n#  Knots for <ropes>  \n' > one/README.md
printf 'No heading here.\n' > one/docs/guide/first-steps.md
printf '# %s\n' "$(printf 'long %.0s' $(seq 1 60))" > one/docs/bends.md
printf '# Hidden\n' > one/docs/.hidden/a.md
printf 'print(1);\n' > one/docs/examples/one.flet
printf '# An example\n' > one/docs/examples/two.md
printf 'GIF89a\001\377' > one/docs/knot.gif
printf 'words\n' > one/docs/words.txt
f doc one
tree one/.frog/doc
shows one/.frog/doc/frogdoc.json one/.frog/doc/index.md
rm one/docs/words.txt
printf '# The front page\n' > one/docs/index.md
f doc one/knots --output pages
tree pages
shows pages/index.md pages/frogdoc.json
f doc one --output pages
own() { # own <text>: the project's own frogdoc.json
    printf '%s\n' "$1" > one/docs/frogdoc.json; f doc one --output pages
}
head='"format": "frogdoc/0", "package": { "name": "ada.knots", "version": "1.0.0" }'
own "{ $head, \"pages\": [ { \"path\": \"bends.md\", \"title\": \"Bends\" } ], \"api\": \"api.json\" }"
shows pages/frogdoc.json
own '[]'
own '{ "format": "frogdoc/9" }'
own '{ "package": 1 }'
own '{ "format": "frogdoc/0", "package": { "name": "Ada", "version": "1" }, "pages": [] }'
own "{ $head }"
own "{ $head, \"pages\": [ 1 ] }"
own "{ $head, \"pages\": [ { \"path\": \"../up.md\", \"title\": \"Up\" } ] }"
own "{ $head, \"pages\": [ { \"path\": \"none.md\", \"title\": \"None\" } ] }"
own "{ $head, \"pages\": [ { \"path\": \"bends.md\", \"title\": \"\" } ] }"
own "{ $head, \"pages\": [ { \"path\": \"bends.md\", \"title\": \"B\" }, { \"path\": \"bends.md\", \"title\": \"B\" } ] }"
own "{ $head, \"pages\": [], \"examples\": [ { \"path\": \"examples/none.flet\" } ] }"
own "{ $head, \"pages\": [], \"api\": \"none.json\" }"
own '{ "format": "frogdoc/0", "package": { "name": "ada.ropes", "version": "1.0.0" }, "pages": [], "api": "api.json" }'
printf '{ "$schema": "frog-docs-model/1", "items": [ { "id": "a", "name": "a", "kind": "function", "children": [ "b" ] } ] }' > one/docs/other.json
own "{ $head, \"pages\": [], \"api\": \"other.json\" }"
rm one/docs/frogdoc.json one/docs/other.json
dd if=/dev/zero bs=1024 count=513 2> /dev/null | tr '\000' 'a' > one/docs/big.md
f doc one
rm one/docs/big.md
if [ "$mode" != "--write" ]; then
    # The C# frog deletes the folder, whatever it holds.
    mkdir notes; printf 'mine\n' > notes/mine.txt
    "$frog" doc one --output notes < /dev/null > "$work/out" 2>&1; code=$?
    if [ $code -eq 1 ] && [ -f notes/mine.txt ] && grep -qF 'holds files that are not a documentation package' "$work/out"; then echo "ok   frog doc --output leaves a folder of other files alone"; else echo "FAIL frog doc --output leaves a folder of other files alone"; cat "$work/out"; fi
fi
finish
