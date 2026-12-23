#!/usr/bin/env bash
# `frog doc --json` and `frog api diff` in the frog written in Froglet, against the C# frog's answers (tests/cli/doc.txt): every
# kind of declaration, the comments, api blocks, sub-modules, and what each change to an API needs of the version number.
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
finish
