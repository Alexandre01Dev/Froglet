#!/usr/bin/env bash
# `frog facts` in the frog written in Froglet, against the C# frog's answers (tests/cli/facts.txt): the declarations, the
# includes and the uses of a project with a folder dependency, an installed package, C functions, a component file and files
# that do not compile; its options, and what it refuses. The JSON is shown with one declaration, include or use a line.
#
#   Tools/FrogCliSelfHost/tests/CliFacts.sh <frog> <work folder> [--write]         (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" facts "$@"

only() { # only <arguments...>: as f, the standard output alone, a JSON answer cut into lines
    note "\$ frog $* (standard output)"
    "$frog" "$@" < /dev/null > "$work/out" 2> "$work/err"
    local code=$?
    awk '{ gsub(/\{"(path|id|module|from)":/, "\n&"); print }' "$work/out" | sed -e "s#$work#@work#g" >> "$said"
    note "= exit $code"
}

mkdir -p rope/rope shop/{shop,native,.hidden,build,src} alone
cat > rope/project.pad <<'P'
project ada.rope {
    version = "1.0.0"
    description = "Ropes"
    license = "MIT"
    include std
}
P
printf '/// A rope of n turns.\nexport fun turns(n: Int): Int { return n * 2; }\n' > rope/rope.flet
printf 'export fun tie(): String { return "tied"; }\n' > rope/rope/ends.flet
cat > alone/one.flet <<'P'
fun one(): Int { return 1; }
one();
P

f facts
f facts alone/one.flet
f facts alone/one.flet --json --syntax-only
f facts alone
f facts nowhere.flet
printf 'x\n' > notes.txt
f facts notes.txt
f facts alone/one.flet rope/rope.flet

cd shop
cat > project.pad <<'P'
project ada.shop {
    version = "0.1.0"
    include std
    native clock
    dependencies {
        ada.rope { path = "../rope" }
        ada.knots = "^1.0"
    }
}
P
cat > shop/price.flet <<'P'
/// Prices of the shop.

/// The price of n units, with the bulk discount.
/// Two "quoted" <lines> & more: é.
export fun price(units: Int): Int {
    if (units >= 100) {
        return discounted(units);
    }
    return units * 3;
}

fun discounted(units: Int): Int {
    return units * 2;
}

///tight
///  indented
export record Point { x: Int, y: Int }

export enum Color { Red, Mix(Int, Int) }
type Meters = Int;

export interface Priced {
    /// What it costs.
    fun cost(): Int
}

export class Cart : Priced {
    var total: Int = 0;
    init() { this.total = 0; }
    fun add(units: Int) {
        this.total = this.total + price(units);
    }
    fun cost(): Int { return this.total; }
    static fun empty(): Cart { return Cart(); }
}

fun  spread(first:   Int,  second: Int):   Int   { return first + second; }
fun twice(visit: fun(Int): Int): Int { return visit(1) + visit(2); }
export fun all(): Int { return twice(price) + twice(fun(n: Int): Int => spread(n, 1)); }
P
cat > native/clock.flet <<'P'
extern "clock" fun clock_now(): Int
extern "clock" {
    fun ticks(from: Int, name: String): Int32
    fun tock(a: Float): Float as "clock_tock"
}
export fun nowPlus(n: Int): Int { return clock_now() + n; }
P
cat > main.flet <<'P'
include shop.price as shop;
include std.math as math;
include ada.rope as rope;
include ada.rope.ends as ends;
include ada.knots.bends as bends;
include ada.knots;
include "native/clock.flet" as clock;
import shop.price.{Cart, Point};

fun run(): Int {
    var cart = Cart();
    cart.add(3);
    print(shop.price(120), math.sqrt(4.0), bends.bend());
    List<Int> many = [1, 2];
    many.add(rope.turns(3));
    return cart.total + many.length;
}

print(run());
print(ends.tie());
P
printf 'fun ok(): Int {\n    return 1;\n}\nfun bad(): Int {\n    return missing();\n}\n' > broken.flet
printf 'fun half( {\nclass {\n' > syntax.flet
printf '///tight\n///  indented\nfun  wide(first:   Int,\n    second: Int):   Int   { return first; }\n' > wide.flet
printf 'include nothing.here as gone;\ninclude std.json;\nprint(1);\n' > lost.flet
printf 'print("hidden");\n' > .hidden/no.flet
printf 'print("built");\n' > build/no.flet
printf '\xef\xbb\xbffun one(): Int {\n    return 1;\n}\nprint(one());\n' > bom.flet
printf '/// The badge.\nexport fun label(n: Int): String {\n    return str(n);\n}\n' > shop/badge.fletx
printf '///Tight file doc.\n/// Second line.' > only.flet
ln -s ../../rope/rope.flet shop/linked.flet
ln -s ../rope linked

f facts --syntax-only
f facts main.flet --target linus
mkdir -p .frog/packages/ada.knots/src/knots
printf 'project ada.knots {\n    version = "1.0.0"\n    description = "A fixture"\n    license = "MIT"\n    sources = "src"\n    include std\n}\n' > .frog/packages/ada.knots/project.pad
printf 'export fun one(): Int { return 1; }\n' > .frog/packages/ada.knots/src/knots.flet
printf '/// Bends.\nexport fun bend(): Int { return 2; }\nfun missing() { nowhere(); }\n' > .frog/packages/ada.knots/src/knots/bends.flet
cat > frog.lock <<'P'
{
  "formatVersion": 2,
  "requires": {
    "ada.knots": "^1.0",
    "ada.rope": "path:../rope"
  },
  "packages": {
    "ada.knots": {
      "version": "1.0.0",
      "integrity": "sha256:1111111111111111111111111111111111111111111111111111111111111111",
      "froglet": "0.1",
      "dependencies": {}
    },
    "ada.rope": {
      "version": "1.0.0",
      "dependencies": {},
      "path": "../rope"
    }
  }
}
P
only facts
only facts --syntax-only --json
only facts --no-packages
printf 'export fun bend(): Int { return 2; }\n' > .frog/packages/ada.knots/src/knots/bends.flet
only facts --json
only facts main.flet native/clock.flet main.flet
only facts shop/price.flet --json
only facts main.flet --target web
only facts .frog/packages/ada.knots/src/knots.flet --json
if [ "$mode" != "--write" ]; then
    # The C# frog says that a folder dependency is not installed, which it always is.
    "$frog" facts main.flet < /dev/null > "$work/out" 2> "$work/err"
    if [ -s "$work/err" ]; then echo "FAIL frog facts says nothing beside its answer when the packages are there"; cat "$work/err"; else echo "ok   frog facts says nothing beside its answer when the packages are there"; fi
fi

printf '{ "formatVersion": 9, "packages": {} }' > frog.lock
f facts bom.flet
printf '{ "formatVersion": 2, "requires": {} }' > frog.lock
f facts bom.flet
printf 'project ada.shop {\n    version = 1\n    colour = "red"\n' > project.pad
f facts bom.flet
cat > project.pad <<'P'
project ada.shop {
    version = "0.1.0"
    include std
    sources = "src"
}
P
rm frog.lock
mkdir -p src/shop/model tests
printf 'export fun leaf(): Int { return 1; }\n' > src/shop/model/tree.flet
printf 'include shop.model.tree as tree;\ninclude ada.shop.model.tree as own;\nprint(tree.leaf(), own.leaf());\n' > src/main.flet
printf 'include shop.model.tree as tree;\nfun testLeaf() { assert(tree.leaf() == 1, "leaf"); }\n' > tests/tree_test.flet
only facts src/main.flet src/shop/model/tree.flet tests/tree_test.flet --json
finish
