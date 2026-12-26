#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/DocComments.sh <frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import json, os, pathlib, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(p).resolve() for p in sys.argv[1:])
folder = pathlib.Path(tempfile.mkdtemp(dir=work))
home = folder / "home"
home.mkdir()
env = dict(os.environ, HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / ".frog"),
           FROG_REPO_ROOT=str(root), PWD=str(folder), FROG_CWD=str(folder))

def run(*args):
    p = subprocess.run([frog, *args], cwd=folder, env=env, text=True, capture_output=True, timeout=180)
    assert p.returncode == 0, (args, p.stdout, p.stderr)
    return p.stdout

package = folder / "sample"
package.mkdir()
(package / "project.pad").write_text('project ada.paint {\n    version = "1.0.0"\n    include std\n}\n')
source = """/// Painting tools.

/// A colour.
export enum Color { Red, Mix(Int, Int) }
/// A point.
export record Point { x: Int, y: Int }
export record Size {
    /// Width only.
    width: Int, height: Int
}
export enum Finish {
    /// Shiny.
    Gloss, Matte
}
/// A brush.
export class Brush { var count: Int = 0;
    /// A shared limit.
    static var limit: Int = 10;
    /// The radius.
    @symbol("paint_radius")
    var radius: Int = 1;
    /// Applies paint.
    @symbol("paint_apply")
    fun apply() {}; fun reset() {}
}
/// A tool.
export interface Tool { fun draw(): Int }
/// Two lines
/// of summary.
///
/// ```froglet
/// if true {
///     print(covered());
/// }
/// ```
@target(native)
@platform(linux, /* The other
                    desktop. */ macos)
export fun covered(): Int { return 1; }
/// Older.
@target(web)
/// Closer.
export fun recent() {}
/// Same line.
@target(native) @platform(macos)
export fun inlineTarget() {}
/// Detached.
@target(web)

export fun detached() {}
/// An implementation note follows.
@target(native)
// For maintainers.
export fun interrupted() {}
/// Another declaration follows.
@target(native)
fun hidden() {}
export fun next() {}
"""
for newline in ("\n", "\r\n"):
    (package / "paint.flet").write_bytes(source.replace("\n", newline).encode())
    run("check", "--no-fix", package / "paint.flet")
    api = json.loads(run("doc", package, "--json"))
    assert api["modules"][0]["doc"] == "Painting tools."
    items = {i["qualified_name"].removeprefix("ada.paint."): i for i in api["items"]}
    expected = {"Color": "A colour.", "Point": "A point.", "Size.width": "Width only.",
                "Finish.Gloss": "Shiny.", "Brush": "A brush.", "Brush.limit": "A shared limit.",
                "Brush.radius": "The radius.", "Brush.apply": "Applies paint.", "Tool": "A tool.",
                "covered": "Two lines\nof summary.", "recent": "Closer.", "inlineTarget": "Same line."}
    for name, summary in expected.items():
        assert items[name].get("summary") == summary, items[name]
    for name in ("Color.Red", "Color.Mix", "Point.x", "Point.y", "Size.height", "Finish.Matte",
                 "Brush.count", "Brush.reset", "Tool.draw", "detached", "interrupted", "next"):
        assert "summary" not in items[name] and "doc" not in items[name], items[name]
    covered = items["covered"]
    assert covered["source"]["line"] == source.splitlines().index("export fun covered(): Int { return 1; }") + 1
    assert covered["signature"] == "fun covered(): Int", covered
    assert covered["doc"] == "```froglet\nif true {\n    print(covered());\n}\n```", covered
    print("ok   declaration ownership, annotations, gaps, signature and indentation", repr(newline), flush=True)

(folder / "maths.flet").write_text("""/// Small examples.
///
///     print(twice(3));

/// Doubles a number.
///
/// ```froglet
/// if true {
///     print(twice(3));
/// }
/// ```
@symbol("maths_twice")
export fun twice(n: Int): Int { return n * 2; }
""")
run("build", "--lib", "--shared", "--dev", "maths.flet", "-o", "library")
lib = json.loads((folder / "library/maths.api.json").read_text())
assert lib["doc"] == "Small examples.\n\n    print(twice(3));", lib
assert lib["items"][0]["doc"] == "Doubles a number.\n\n```froglet\nif true {\n    print(twice(3));\n}\n```", lib
print("ok   module and annotated function indentation in the library description")
PY
