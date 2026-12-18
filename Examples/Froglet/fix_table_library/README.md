# A library's table of foreign forms

`geometry/` is a small library (a `Vec2` class and a `distance` function) that ships its own table of foreign forms,
`geometry/foreign-forms.tsv`, beside its `project.pad`: the names other vector libraries (Unity, three.js, libgdx,
Godot) give to what `Vec2` calls `length()`, `plus()`, `scaled()`, and `distance(a, b)`. `frog fix` reads it because
the project depends on the library (`dependencies { geometry { path = "geometry" } }`), and files its rules under the
category `geometry` with the sub-categories of the table's `category` column (`geometry.vectors`, `geometry.points`).

- `main.flet` imports the library and is written with those habits: `frog fix` repairs it.
- `meter.flet` calls `magnitude()` on a class of its own: the same spelling, another type, left to the compiler's
  message.
- Line 10 of the table aims at a `List` (`xs.shuffle()`): a library's row may only reach the library's own types and
  functions, so `frog fix --list` prints it as refused and no file is rewritten by it.

The table has the columns of Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv (see its README), plus `category`.
It is data: nothing of it runs.

## Commands

Run from this folder with the frog written in Froglet (`frog` below). The output is the real one, produced on Linux
(bash) by the native frog that `Tools/FrogCliSelfHost/selfcompile.sh` builds, from a copy of this folder in
`/tmp/fixt/ex3`; `Tools/FrogCliSelfHost/tests/frog-hosted.sh` prints the same lines. `frog fix --dry-run main.flet`
took 0.26 s with the native frog.

```
$ frog fix --list .
frog fix categories for /tmp/fixt/ex3:
  strings: 102 rules, and hints, core table, on
  lists: 120 rules, and hints, core table, on
  maps: 52 rules, and hints, core table, on
  sets: 23 rules, and hints, core table, on
  numbers: 40 rules, and hints, core table, on
  optionals: 4 rules, and hints, core table, on
  syntax: 60 rules, and hints, core table, on
  types: 24 rules, and hints, core table, on
  names: 0 rules, and hints, core table, on
  shortcuts: 0 rules, and hints, core table, on
  markup: 27 rules, and hints, core table, on
  moss: 17 rules, and hints, core table, on
  std.http.responses: 5 rules, bundled library std.http, on
  std.http.requests: 3 rules, bundled library std.http, on
  std.http.servers: 1 rule, bundled library std.http, on
  geometry.vectors: 6 rules, library geometry (geometry/foreign-forms.tsv), on
  geometry.points: 2 rules, library geometry (geometry/foreign-forms.tsv), on
  refused in geometry (geometry/foreign-forms.tsv): line 10: 'List' is not a type of library geometry; its row may not rewrite 'xs.shuffle()'.
```

Without the library's rules, nothing is repaired:

```
$ frog fix --skip geometry --dry-run main.flet
main.flet:6:9 FLET1403 Class 'Vec2' has no method 'magnitude'.
main.flet:7:9 FLET1403 Class 'Vec2' has no method 'add'.
main.flet:7:16 FLET1213 Undefined native method 'toString'.
main.flet:8:9 FLET1403 Class 'Vec2' has no method 'multiplyScalar'.
main.flet:8:29 FLET1213 Undefined native method 'toString'.
main.flet:9:9 FLET1403 Class 'Vec2' has no method 'distanceTo'.
main.flet:10:7 FLET1202 Undefined name 'Vector2'.
main.flet:10:15 FLET1213 Undefined native method 'Distance'.
main.flet still fails after 0 repairs: 8 errors left.
```

With them:

```
$ frog fix --dry-run main.flet
fixed main.flet:6 FLET1403 geometry.vectors vec2.magnitude()
  - print(a.magnitude())
  + print(a.length())
fixed main.flet:7 FLET1403 geometry.vectors vec2.add()
  - print(a.add(b).toString())
  + print(a.plus(b).toString())
fixed main.flet:8 FLET1403 geometry.vectors vec2.multiplyScalar()
  - print(a.multiplyScalar(2.0).toString())
  + print(a.scaled(2.0).toString())
fixed main.flet:9 FLET1403 geometry.points vec2.distanceTo()
  - print(a.distanceTo(b))
  + print(distance(a, b))
fixed main.flet:10 FLET1202 geometry.points Vector2.Distance()
  - print(Vector2.Distance(a, b))
  + print(distance(a, b))
main.flet compiles after 5 repairs (dry run: nothing written).
```

The whole project, with a JSON report of what was done (`meter.flet`'s `magnitude()` is on its own class `Meter`,
so no rule of the library touches it), then the repaired program run:

```
$ frog fix --report fix-report.json .
fixed main.flet:6 FLET1403 geometry.vectors vec2.magnitude()
  - print(a.magnitude())
  + print(a.length())
fixed main.flet:7 FLET1403 geometry.vectors vec2.add()
  - print(a.add(b).toString())
  + print(a.plus(b).toString())
fixed main.flet:8 FLET1403 geometry.vectors vec2.multiplyScalar()
  - print(a.multiplyScalar(2.0).toString())
  + print(a.scaled(2.0).toString())
fixed main.flet:9 FLET1403 geometry.points vec2.distanceTo()
  - print(a.distanceTo(b))
  + print(distance(a, b))
fixed main.flet:10 FLET1202 geometry.points Vector2.Distance()
  - print(Vector2.Distance(a, b))
  + print(distance(a, b))
main.flet compiles after 5 repairs.
meter.flet:11:9 FLET1403 Class 'Meter' has no method 'magnitude'.
meter.flet still fails after 0 repairs: 1 error left.
$ cat fix-report.json
[
  {"status": "applied", "file": "main.flet", "line": 6, "code": "FLET1403", "rule": "vec2.magnitude()", "category": "geometry.vectors", "library": "geometry", "source": "table", "before": "print(a.magnitude())", "after": "print(a.length())"},
  {"status": "applied", "file": "main.flet", "line": 7, "code": "FLET1403", "rule": "vec2.add()", "category": "geometry.vectors", "library": "geometry", "source": "table", "before": "print(a.add(b).toString())", "after": "print(a.plus(b).toString())"},
  {"status": "applied", "file": "main.flet", "line": 8, "code": "FLET1403", "rule": "vec2.multiplyScalar()", "category": "geometry.vectors", "library": "geometry", "source": "table", "before": "print(a.multiplyScalar(2.0).toString())", "after": "print(a.scaled(2.0).toString())"},
  {"status": "applied", "file": "main.flet", "line": 9, "code": "FLET1403", "rule": "vec2.distanceTo()", "category": "geometry.points", "library": "geometry", "source": "table", "before": "print(a.distanceTo(b))", "after": "print(distance(a, b))"},
  {"status": "applied", "file": "main.flet", "line": 10, "code": "FLET1202", "rule": "Vector2.Distance()", "category": "geometry.points", "library": "geometry", "source": "table", "before": "print(Vector2.Distance(a, b))", "after": "print(distance(a, b))"}
]
$ frog run main.flet
5
(4, 5)
(6, 8)
3.605551275463989
3.605551275463989
```

`frog run` used the frog's runtime from the checkout (`FROG_REPO_ROOT` set to it). Each `frog fix` above exits 0 when
every file compiles at the end and 1 otherwise.

The same commands in PowerShell on Windows (not run):

```powershell
frog fix --list .
frog fix --skip geometry --dry-run main.flet
frog fix --dry-run main.flet
frog fix --report fix-report.json .
Get-Content fix-report.json
frog run main.flet
```
