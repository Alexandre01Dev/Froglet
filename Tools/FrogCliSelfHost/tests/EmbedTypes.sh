#!/usr/bin/env bash
# EmbedTypes.sh <frog> <work folder> [<bindings>]: the typed bindings of `frog embed --types` (Docs/froglet/embed.md, "Typed
# bindings"). Makes those of the pages and the scripts of tests/embed/pages and of the examples, and says what the command does
# with the files it finds. Then, over the bases in <bindings>, LilyFrame's `bindings` folder or one of its layout, compiles
# them with the warnings as errors, checks that a wrong name and a wrong type are refused, and runs one program a language: all
# do the same with embed/pages/typed.fletx, and say the same. With <bindings>/lib there, over the page itself.
# A language whose tools are not there is told as skipped: rustc, clang++ (or $CXX), python3 with pyright or mypy (or
# $PYTHON_CHECKER), and a .NET SDK with the netstandard.library package. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: EmbedTypes.sh <frog> <work folder> [<bindings>]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
bases=${3:-}
[ -z "$bases" ] || bases=$(cd "$bases" && pwd) || exit 2
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "EmbedTypes.sh: $work is not empty" >&2; exit 2; }
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
export FROG_REPO_ROOT=$root HOME=$work/home PYTHONDONTWRITEBYTECODE=1 DOTNET_CLI_HOME=$work/home
mkdir -p "$HOME" "$work/bin"
cp -R "$here/embed/pages" "$work/pages"
cp "$root"/Examples/Froglet/embed/*/*.* "$work/pages/"
rm -rf "$work"/pages/.lily "$work"/pages/*.html
cd "$work" || exit 1

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -20 "$2"; }
check() { # check <what> <file shown when it fails> <command...>
    what=$1 shown=$2; shift 2
    if "$@" > /dev/null 2>&1; then pass "$what"; else fail "$what" "$shown"; fi
}
has() { # has <file> <text>...: each is in the file, as it is
    local file=$1 text; shift
    for text in "$@"; do grep -qF -- "$text" "$file" || { echo "$file has no: $text" >&2; return 1; }; done
}
stamp() { python3 -c 'import os, sys; print([os.stat(p).st_mtime_ns for p in sys.argv[1:]])' "$@"; }

# What is written.
for page in typed.fletx 2048.fletx all.fletx names.fletx script.flet hud.fletx rules.flet; do
    "$frog" embed "pages/$page" --types csharp,rust,cpp,python --types-out "types/${page%.*}" > "$page.txt" 2>&1 || fail "the bindings of $page" "$page.txt"
done
check "one file a language, named as the language names files" /dev/null eval '[ "$(ls types/hud | LC_ALL=C sort | tr "\n" " ")" = "Hud.cs hud.hpp hud.py hud.rs " ]'
for file in csharp:Hud.cs rust:hud.rs cpp:hud.hpp python:hud.py; do
    check "the first line of ${file#*:} says what wrote it" "types/hud/${file#*:}" eval 'head -1 "types/hud/${file#*:}" | grep -qF "enerated from hud.fletx by: frog embed hud.fletx --types ${file%%:*}"'
done
check "the words of the program cross" types/hud/hud.py eval 'for file in types/hud/*; do has "$file" "The player'"'"'s health, from 0 to 100." "What the item is worth, in coins." || exit 1; done'
check "none of them ends a comment, a text or a line" types/typed/typed.py has types/typed/typed.py 'How many: "all" of \"\"\"them\"\"\", <b>&amp;</b> */ C:\\'
check "a word of the language's, or a name that is taken, is followed by _" types/typed/typed.py eval 'has types/typed/typed.py "def text_(self)" "def style_(self)" "def describe_(" "def max_health(self)" "def max_health_(self)" &&
    has types/typed/typed.rs "pub type_: Option<String>" "fn update(&self, def: i64, fn_: i64, namespace: i64" "pub fn open_(&self, mut_: i64)" "pub struct Page_" &&
    has types/typed/typed.hpp "std::int64_t fn, std::int64_t namespace_" "Page page_() const" "open_(std::int64_t mut)" && has types/typed/Typed.cs "long namespace_" "public sealed class Page_" "long Open_(long mut)"'
check "a name that starts with a digit has a _ before it" types/2048/_2048.py eval 'has types/2048/_2048.py "class _2048(lilyframe.Page):" && has types/2048/_2048.cs "public sealed class _2048 : IDisposable"'
check "a function past what a language takes is told" types/2048/_2048.rs eval 'has types/2048/_2048.rs "// \`tooLate(a1, a2, a3, a4, a5, a6, a7)\` answers later and has more than six parameters" && has types/2048/_2048.cs "// many(a1, " "has more than the sixteen parameters of a Func"'
# (But for lines no one writes: seventeen parameters.)
[ -z "$(command -v rustfmt)" ] || check "Rust's is as rustfmt writes it" rustfmt.txt eval 'rustfmt --edition 2024 --check types/[a-z]*/*.rs > rustfmt.txt 2>&1'
check "no line ends with a space" /dev/null eval '! grep -rn " $" types'

# A second time.
mkdir again && cp pages/hud.* again/
embed() { "$frog" embed again/hud.fletx --types "$1" > again.txt 2>&1; }
embed rust,python
check "beside the program when no folder is given" again.txt eval '[ -s again/hud.rs ] && [ -s again/hud.py ] && [ ! -e again/hud.hpp ]'
before=$(stamp again/hud.rs again/hud.py)
sleep 1
sed 's/clamp(health() + amount, 0, 100)/clamp(health() + amount, 0, 99)/' pages/hud.fletx > again/hud.fletx
embed rust,python
check "a page that shares the same leaves the files their date" again.txt eval '[ "$before" = "$(stamp again/hud.rs again/hud.py)" ]'
rm again/hud.rs
embed rust,python
check "one that is gone is written again" again.txt [ -s again/hud.rs ]
sed 's/^    health: Int = 100/    health: Float = 100.0/; s/setHealth(clamp.*/setHealth(1.0);/; s/return health();/return amount;/; s/"width": "${value}%"/"width": "1%"/; s/fun Bar(value: Int)/fun Bar(value: Float)/; s/value < 30/value < 30.0/' pages/hud.fletx > again/hud.fletx
embed rust,python
check "a page that shares something else is written again" again.txt has again/hud.rs "pub fn health(&self) -> Result<f64, Error>"
cp pages/hud.fletx again/
echo "mine = 1" > again/hud.py
embed rust,python
check "a file someone wrote is left, with an error" again.txt eval 'has again.txt "FLET1883" "hud.py'"'"' is there already, and is no binding frog wrote for hud.fletx" "--types-out" && [ "$(cat again/hud.py)" = "mine = 1" ] && [ -z "$(find again -name ".new-*")" ]'
embed rust,cobol
check "a language without bindings: those there are" again.txt has again.txt "FLET1883: frog embed --types has no bindings for 'cobol'" "It has: csharp, rust, cpp, python."

if [ -z "$bases" ]; then
    echo "skip  no <bindings>: nothing is compiled"
    echo "$((all - bad)) of $all"
    [ "$bad" = 0 ]
    exit
fi

# The program of each language: it says these lines, over the page of LilyFrame or over a stand-in.
cat > said.txt <<'END'
numbers: 9007199254740993 500 false
text: a "quoted" \ text
empty: null common 0 null 0 null
map: 1 2 500
escaped: 1 2 1 1 2
numbers: -9223372036854775808 250 true true
bag: 2 Sword 1 none 2 steel 9007199254740993 null
tree: a b c d null
grid: 2 true null 0
map: 2 500 0
escaped: n 3 4 10 20
nulls: null null null
on count: 7
on maybe: 8
on maybe: null
on tree: t
null: null
right: 500 null 1 2 1 null
items: Bow
table: 2 null Bow 0
others: true true 1
left out: a 2 - a 5 - a 5 super a 5 -
words: 1 5
price: refused
price: 200
rank of: none none common
note: hello 3
half: 2500
wide: 17
nothing: 
on bag: 1 later
a function that fails: refused
a function taken back: refused
END

# With LilyFrame's library there, the page runs; a stand-in logs what it is given.
library=$(ls "$bases"/lib/liblilyframe_embed.* "$bases"/lib/lilyframe_embed.dll 2> /dev/null | head -1)
[ -z "$library" ] || export LILYFRAME_EMBED=$library LILYFRAME_FROG=$frog
include=$(cd "$bases/../native/lilyframe-embed/include" 2> /dev/null && pwd)

runs() { # runs <language> <command...>: the program, and what it says
    local language=$1; shift
    STANDIN_LOG=$work/$language.log "$@" pages/typed.fletx > "$language.said" 2> "$language.err"
    diff said.txt "$language.said" > "$language.diff"
    check "$language: every type crosses, both ways" "$language.diff" [ ! -s "$language.diff" ]
}
refused() { # refused <language> <what> <words of the compiler's> <command...>: the line in wrong.txt is not compiled
    local language=$1 what=$2 words=$3; shift 3
    if "$@" > wrong.out 2>&1; then fail "$language refuses $what: $(cat wrong.txt)"; return; fi
    check "$language refuses $what: $(cat wrong.txt)" wrong.out grep -qE "$words" wrong.out
}

# Python.
cat > check.py <<'END'
import sys
import threading
import time
from concurrent.futures import Future

from typed import Empty, Item, Left, Page, Rank, Right, Tree, Typed


def say(what: str, *values: object) -> None:
    said = ["true" if value is True else "false" if value is False else "null" if value is None else str(value) for value in values]
    print(f"{what}: {' '.join(said)}")


def tried(what: str, act: object) -> None:
    try:
        act()  # type: ignore
        say(what, "done")
    except Exception:
        say(what, "refused")


typed = Typed.open(sys.argv[1])

# What the page starts with.
say("numbers", typed.count, round(typed.ratio * 1000), typed.is_lit)
say("text", typed.text_)
say("empty", typed.maybe, typed.rank.value, len(typed.bag), typed.tree, len(typed.grid), typed.names)
say("map", len(typed.scores), len(typed.scores["a"]), round(typed.scores["a"][1] * 1000))
say("escaped", typed.page.count, typed.page.page, typed.style_, typed.max_health, typed.max_health_)

# There and back.
typed.count = -9223372036854775808
typed.ratio = 0.25
typed.is_lit = True
typed.text_ = 'é "\\ \n\t \U0001f438'
say("numbers", typed.count, round(typed.ratio * 1000), typed.is_lit, typed.text_ == 'é "\\ \n\t \U0001f438')
typed.maybe = 5
typed.rank = Rank.SUPER_RARE
typed.bag = [Item("Sword", 1, Rank.NONE, ["sharp", ""], "steel"), Item("", 9007199254740993, Rank.COMMON, [], None)]
bag = typed.bag
say("bag", len(bag), bag[0].name, bag[0].max_count, bag[0].rank.value, len(bag[0].notes), bag[0].type, bag[1].max_count, bag[1].type)
typed.tree = Tree("a", [Tree("b", [], None)], Tree("c", [], Tree("d", [], None)))
tree = typed.tree
assert tree and tree.first and tree.first.first
say("tree", tree.name, tree.under[0].name, tree.first.name, tree.first.first.name, tree.first.first.first)
typed.grid = [[Rank.SUPER_RARE, None], []]
say("grid", len(typed.grid), typed.grid[0][0] == Rank.SUPER_RARE, typed.grid[0][1], len(typed.grid[1]))
typed.scores = {"x y": [0.5], "": []}
say("map", len(typed.scores), round(typed.scores["x y"][0] * 1000), len(typed.scores[""]))
typed.names = ["n"]
typed.page = Page(3, 4)
typed.max_health, typed.max_health_ = 10, 20
say("escaped", typed.names, typed.page.count, typed.page.page, typed.max_health, typed.max_health_) if typed.names is None else say("escaped", typed.names[0], typed.page.count, typed.page.page, typed.max_health, typed.max_health_)
typed.maybe = typed.names = typed.tree = None
say("nulls", typed.maybe, typed.names, typed.tree)
typed.style.color_accent = "#00ff00"
typed.style.page_ = typed.style.base = "2px"

# What the page changes.
typed.on_count(lambda value: say("on count", value))
typed.on_maybe(lambda value: say("on maybe", value))
typed.on_tree(lambda value: say("on tree", value and value.name))
typed.on_bag(lambda value: say("on bag", len(value), value[0].name))
typed.tell_count(7)
typed.update()
typed.tell_maybe(8)
typed.update()
typed.tell_maybe(None)
typed.update()
typed.tell_tree(Tree("t", [], None))
typed.update()

# The page's functions.
say("null", typed.echo_tree(None))
right = typed.echo_right(Right(Left(None, 0.5), [Left(Right(None, [], {}), 2)], {"k": Right(None, [], {})}))
assert right.left and right.hands[0].right
say("right", round(right.left.size * 1000), right.left.right, len(right.hands), round(right.hands[0].size), len(right.by_name), right.by_name["k"].left)
item = Item("Bow", 2, Rank.COMMON, ["n"], None)
say("items", typed.echo_items([item, item], {"k": {}})[1].name)
table = typed.echo_table({"a": {"b": None, "c": item}, "d": {}})
say("table", len(table), table["a"]["b"], (table["a"]["c"] or item).name, len(table["d"]))
say("others", typed.echo_empty(Empty()) == Empty(), typed.echo_text("") == "", typed.echo_wide(1, 2, 3, 4, 5, 6, 7))
say("left out", typed.describe_("a"), typed.describe_("a", 5), typed.describe_("a", 5, Rank.SUPER_RARE), typed.describe_("a", 5, None))
say("words", typed.update_(1, 2, 3, 4), typed.open_(5))

# The program's functions.
tried("price", lambda: typed.ask_price(item))
typed.price = lambda item: item.max_count * 100
say("price", typed.ask_price(item))
typed.rank_of = lambda scores, rank: [rank or Rank.NONE] * scores["a"]
say("rank of", " ".join(rank.value for rank in typed.ask_rank_of({"a": 2}, None)), typed.ask_rank_of({"a": 1}, Rank.COMMON)[0].value)
typed.note = lambda words, times: say("note", words, times)
typed.ask_note("hello", 3)
typed.half = lambda value: value / 2
say("half", round(typed.ask_half(5) * 1000))
typed.wide = lambda a, b, c, d, e, f, g: a * 10 + g
say("wide", typed.ask_wide(1, 2, 3, 4, 5, 6, 7))
typed.nothing = lambda: say("nothing")
typed.ask_nothing()


def search(text: str) -> Future[list[Item]]:
    found: Future[list[Item]] = Future()
    threading.Timer(0.05, lambda: found.set_result([Item(text, 1, Rank.COMMON, [], None)])).start()
    return found


typed.search = search
typed.ask_search("later")
for _ in range(500):
    typed.update()
    if typed.bag[0].name == "later":
        break
    time.sleep(0.01)


def fails(item: Item) -> int:
    raise ValueError("no such item")


sys.stderr = open("/dev/null", "w")  # (the module prints what a function raised)
typed.price = fails
tried("a function that fails", lambda: typed.ask_price(item))
typed.price = None
tried("a function taken back", lambda: typed.ask_price(item))
typed.close()
END
runs python env PYTHONPATH="$bases/python:types/typed" python3 -W error check.py
checker=${PYTHON_CHECKER:-$(command -v pyright || command -v mypy)}
if [ -z "$checker" ]; then
    echo "skip  no pyright, no mypy: the annotations of Python are not checked"
else
    # python_checks <file...>: strictly, the wrong lines in a file of their own.
    python_checks() {
        case $checker in
            *mypy) MYPYPATH="$bases/python" $checker --strict "$@";;
            *) $checker "$@";;
        esac
    }
    for one in types/*/; do
        name=$(basename "$one")
        printf '{"typeCheckingMode": "strict", "pythonVersion": "3.9", "reportUnusedClass": false, "extraPaths": ["%s/python"]}' "$bases" > "$one/pyrightconfig.json"
        check "python: the binding of $name, strictly" python.out eval '(cd "$one" && python_checks *.py) > python.out 2>&1'
    done
    python_wrong() {
        printf 'from typed import *\n\ntyped = Typed.open("typed.fletx")\n%s\n' "$(cat wrong.txt)" > types/typed/wrong.py
        (cd types/typed && python_checks wrong.py); local code=$?
        rm types/typed/wrong.py
        return $code
    }
    echo 'typed.countt = 1' > wrong.txt && refused python "a wrong name" 'countt' python_wrong
    echo 'typed.count = "a"' > wrong.txt && refused python "a wrong type" 'int' python_wrong
    echo 'typed.bag = [Item("a", 1, "common", [], None)]' > wrong.txt && refused python "a text for an enum" 'Rank' python_wrong
    echo 'typed.price = lambda item: item.nam' > wrong.txt && refused python "a wrong field" 'nam' python_wrong
    echo 'print(typed.maybe + 1)' > wrong.txt && refused python "a value that may be None" 'None' python_wrong
fi

# C++.
cat > check.cpp <<'END'
#include "typed.hpp"

#include <chrono>
#include <iostream>
#include <thread>

using Rank = Typed::Rank;
using Item = Typed::Item;
using Tree = Typed::Tree;
using Left = Typed::Left;
using Right = Typed::Right;

template <class T> static void one(const T &value) {
    if constexpr (std::is_same_v<T, Rank>) std::cout << ' ' << (value == Rank::common ? "common" : value == Rank::super_rare ? "superRare" : "none");
    else std::cout << ' ' << value;
}
static void one(std::nullptr_t) { std::cout << " null"; }
template <class T> static void one(const std::optional<T> &value) { value ? one(*value) : one(nullptr); }
template <class T> static void one(const std::shared_ptr<T> &value) { std::cout << (value ? " there" : " null"); }
template <class... A> static void say(const char *what, const A &...values) {
    std::cout << what << ':';
    if constexpr (sizeof...(values) == 0) std::cout << ' ';
    (one(values), ...);
    std::cout << '\n';
}
template <class F> static void tried(const char *what, F act) {
    try {
        act();
        say(what, "done");
    } catch (const lilyframe::Error &) {
        say(what, "refused");
    }
}
static long long thousand(double value) { return std::llround(value * 1000); }

int main(int, char **argv) {
    std::cout << std::boolalpha;
    Typed typed = Typed::open(argv[1]);

    // What the page starts with.
    say("numbers", typed.count(), thousand(typed.ratio()), typed.is_lit());
    say("text", typed.text());
    say("empty", typed.maybe(), typed.rank(), typed.bag().size(), typed.tree() ? "there" : "null", typed.grid().size(), typed.names() ? "there" : "null");
    say("map", typed.scores().size(), typed.scores()["a"].size(), thousand(typed.scores()["a"][1]));
    say("escaped", typed.page_().count, typed.page_().page, typed.style_(), typed.max_health(), typed.max_health_());

    // There and back.
    const std::string text = "é \"\\ \n\t 🐸";
    typed.set_count(std::numeric_limits<std::int64_t>::min());
    typed.set_ratio(0.25);
    typed.set_is_lit(true);
    typed.set_text(text);
    say("numbers", typed.count(), thousand(typed.ratio()), typed.is_lit(), typed.text() == text);
    typed.set_maybe(5);
    typed.set_rank(Rank::super_rare);
    typed.set_bag({{"Sword", 1, Rank::none, {"sharp", ""}, "steel"}, {"", 9007199254740993, Rank::common, {}, std::nullopt}});
    const std::vector<Item> bag = typed.bag();
    say("bag", bag.size(), bag[0].name, bag[0].max_count, bag[0].rank, bag[0].notes.size(), bag[0].type, bag[1].max_count, bag[1].type);
    const auto leaf = [](const char *name, std::shared_ptr<Tree> first = nullptr) { return Tree{name, {}, std::move(first)}; };
    typed.set_tree(Tree{"a", {leaf("b")}, std::make_shared<Tree>(leaf("c", std::make_shared<Tree>(leaf("d"))))});
    const Tree tree = typed.tree().value();
    say("tree", tree.name, tree.under[0].name, tree.first->name, tree.first->first->name, tree.first->first->first);
    typed.set_grid({{Rank::super_rare, std::nullopt}, {}});
    const auto grid = typed.grid();
    say("grid", grid.size(), grid[0][0] == Rank::super_rare, grid[0][1], grid[1].size());
    typed.set_scores({{"x y", {0.5}}, {"", {}}});
    say("map", typed.scores().size(), thousand(typed.scores()["x y"][0]), typed.scores()[""].size());
    typed.set_names(std::vector<std::string>{"n"});
    typed.set_page({3, 4});
    typed.set_max_health(10);
    typed.set_max_health_(20);
    say("escaped", typed.names()->at(0), typed.page_().count, typed.page_().page, typed.max_health(), typed.max_health_());
    typed.set_maybe(std::nullopt);
    typed.set_names(std::nullopt);
    typed.set_tree(std::nullopt);
    say("nulls", typed.maybe(), typed.names() ? "there" : "null", typed.tree() ? "there" : "null");
    typed.style().color_accent("#00ff00");
    typed.style().page_("2px");
    typed.style().base("2px");

    // What the page changes.
    typed.on_count([](std::int64_t value) { say("on count", value); });
    typed.on_maybe([](std::optional<std::int64_t> value) { say("on maybe", value); });
    typed.on_tree([](const std::optional<Tree> &value) { say("on tree", value ? value->name : "null"); });
    typed.on_bag([](const std::vector<Item> &value) { say("on bag", value.size(), value[0].name); });
    typed.tell_count(7);
    typed.page().update();
    typed.tell_maybe(8);
    typed.page().update();
    typed.tell_maybe(std::nullopt);
    typed.page().update();
    typed.tell_tree(leaf("t"));
    typed.page().update();

    // The page's functions.
    say("null", typed.echo_tree(std::nullopt) ? "there" : "null");
    Left inside{std::make_shared<Right>(), 2};
    const Right right = typed.echo_right({std::make_shared<Left>(Left{nullptr, 0.5}), {inside}, {{"k", Right{}}}});
    say("right", thousand(right.left->size), right.left->right, right.hands.size(), std::llround(right.hands[0].size), right.by_name.size(), right.by_name.at("k").left);
    const Item item{"Bow", 2, Rank::common, {"n"}, std::nullopt};
    say("items", typed.echo_items({item, item}, {{"k", {}}})[1].name);
    const auto table = typed.echo_table({{"a", {{"b", std::nullopt}, {"c", item}}}, {"d", {}}});
    say("table", table.size(), table.at("a").at("b") ? "there" : "null", table.at("a").at("c")->name, table.at("d").size());
    typed.echo_empty(Typed::Empty{});
    say("others", true, typed.echo_text("").empty(), typed.echo_wide(1, 2, 3, 4, 5, 6, 7));
    say("left out", typed.describe("a"), typed.describe("a", 5), typed.describe("a", 5, Rank::super_rare), typed.describe("a", 5, std::nullopt));
    say("words", typed.update(1, 2, 3, 4), typed.open_(5));

    // The program's functions.
    tried("price", [&] { typed.ask_price(item); });
    typed.define_price([](const Item &given) { return given.max_count * 100; });
    say("price", typed.ask_price(item));
    typed.define_rank_of([](const std::map<std::string, std::int64_t> &scores, std::optional<Rank> rank) {
        return std::vector<Rank>(static_cast<std::size_t>(scores.at("a")), rank.value_or(Rank::none));
    });
    const std::vector<Rank> ranks = typed.ask_rank_of({{"a", 2}}, std::nullopt);
    say("rank of", ranks.at(0), ranks.at(1), typed.ask_rank_of({{"a", 1}}, Rank::common)[0]);
    typed.define_note([](const std::string &words, std::int64_t times) { say("note", words, times); });
    typed.ask_note("hello", 3);
    typed.define_half([](double value) { return value / 2; });
    say("half", thousand(typed.ask_half(5)));
    typed.define_wide([](auto a, auto, auto, auto, auto, auto, auto g) { return a * 10 + g; });
    say("wide", typed.ask_wide(1, 2, 3, 4, 5, 6, 7));
    typed.define_nothing([] { say("nothing"); });
    typed.ask_nothing();
    std::thread searching;
    typed.define_search([&](const std::string &words, lilyframe::Answer<std::vector<Item>> answer) {
        searching = std::thread([words, answer] {
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
            answer({Item{words, 1, Rank::common, {}, std::nullopt}});
        });
    });
    typed.ask_search("later");
    for (int i = 0; i < 500 && typed.bag()[0].name != "later"; ++i) {
        typed.page().update();
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    searching.join();
    typed.page().update();
    typed.define_price([](const Item &) -> std::int64_t { throw std::runtime_error("no such item"); });
    tried("a function that fails", [&] { typed.ask_price(item); });
    typed.define_price(nullptr);
    tried("a function taken back", [&] { typed.ask_price(item); });
}
END
cpp() { "${CXX:-clang++}" -std=c++17 -Wall -Wextra -Werror -I "$bases/c" ${include:+-I "$include"} "$@"; }
if [ -z "$(command -v "${CXX:-clang++}")" ]; then
    echo "skip  no ${CXX:-clang++}: nothing is compiled in C++"
else
    # Twice in one file: all of them, two with an Item of their own.
    for one in types/*/*.hpp types/*/*.hpp; do echo "#include \"$one\""; done > all.cpp
    echo 'int main() {}' >> all.cpp
    check "C++: all of them in one program" cpp.out eval 'cpp -Wshadow -I . -fsyntax-only all.cpp > cpp.out 2>&1'
    check "C++: the program is compiled" cpp.out eval 'cpp -fsanitize=address,undefined -I types/typed check.cpp -o bin/cpp ${library:+"$library" -Wl,-rpath,"$bases/lib"} > cpp.out 2>&1'
    runs C++ bin/cpp
    cpp_wrong() {
        printf '#include "typed.hpp"\nusing Rank = Typed::Rank;\nusing Item = Typed::Item;\nint wrong(Typed &typed) {\n%s\nreturn 0;\n}\n' "$(cat wrong.txt)" > wrong.cpp
        cpp -I types/typed -fsyntax-only wrong.cpp
    }
    echo 'typed.set_countt(1);' > wrong.txt && refused C++ "a wrong name" 'set_countt' cpp_wrong
    echo 'typed.set_count("a");' > wrong.txt && refused C++ "a wrong type" 'set_count' cpp_wrong
    echo 'typed.set_rank("common");' > wrong.txt && refused C++ "a text for an enum" 'Rank' cpp_wrong
    echo 'typed.define_price([](const Item &item) { return item.nam; });' > wrong.txt && refused C++ "a wrong field" 'nam' cpp_wrong
    echo 'std::int64_t n = typed.maybe(); return n > 0;' > wrong.txt && refused C++ "a value that may be null" 'optional' cpp_wrong
fi

# Rust.
cat > check.rs <<'END'
use std::cell::RefCell;
use std::collections::BTreeMap;
use std::fmt::Display;
use std::rc::Rc;
use std::time::Duration;

use lilyframe_embed::{Error, ViewOptions};
use typed::{Empty, Item, Left, Page_, Rank, Right, Tree, Typed};

mod typed;

fn say(what: &str, values: &[&dyn Display]) {
    let values: Vec<String> = values.iter().map(ToString::to_string).collect();
    println!("{what}: {}", values.join(" "));
}

fn or_null<T: ToString>(value: Option<T>) -> String {
    value.map_or("null".to_owned(), |value| value.to_string())
}

fn there<T>(value: &Option<T>) -> &'static str {
    if value.is_some() { "there" } else { "null" }
}

fn name(rank: Rank) -> &'static str {
    match rank {
        Rank::Common => "common",
        Rank::SuperRare => "superRare",
        Rank::None => "none",
    }
}

fn thousand(value: f64) -> i64 {
    (value * 1000.0).round() as i64
}

fn tried<T>(what: &str, answer: Result<T, Error>) {
    say(what, &[&if answer.is_ok() { "done" } else { "refused" }]);
}

fn leaf(name: &str, first: Option<Tree>) -> Tree {
    Tree { name: name.to_owned(), under: vec![], first: first.map(Box::new) }
}

fn main() -> Result<(), Error> {
    let path = std::env::args().nth(1).expect("the page");
    let typed = Typed::open(path, ViewOptions::default())?;
    let turn = || typed.page().update().map(drop);

    // What the page starts with.
    say("numbers", &[&typed.count()?, &thousand(typed.ratio()?), &typed.is_lit()?]);
    say("text", &[&typed.text()?]);
    say("empty", &[&or_null(typed.maybe()?), &name(typed.rank()?), &typed.bag()?.len(), &there(&typed.tree()?), &typed.grid()?.len(), &there(&typed.names()?)]);
    say("map", &[&typed.scores()?.len(), &typed.scores()?["a"].len(), &thousand(typed.scores()?["a"][1])]);
    say("escaped", &[&typed.page_()?.count, &typed.page_()?.page, &typed.style_()?, &typed.max_health()?, &typed.max_health_()?]);

    // There and back.
    let text = "é \"\\ \n\t 🐸";
    typed.set_count(i64::MIN)?;
    typed.set_ratio(0.25)?;
    typed.set_is_lit(true)?;
    typed.set_text(text)?;
    say("numbers", &[&typed.count()?, &thousand(typed.ratio()?), &typed.is_lit()?, &(typed.text()? == text)]);
    typed.set_maybe(Some(5))?;
    typed.set_rank(Rank::SuperRare)?;
    typed.set_bag(&[
        Item { name: "Sword".into(), max_count: 1, rank: Rank::None, notes: vec!["sharp".into(), "".into()], type_: Some("steel".into()) },
        Item { name: "".into(), max_count: 9007199254740993, rank: Rank::Common, notes: vec![], type_: None },
    ])?;
    let bag = typed.bag()?;
    say("bag", &[&bag.len(), &bag[0].name, &bag[0].max_count, &name(bag[0].rank), &bag[0].notes.len(), &or_null(bag[0].type_.as_ref()), &bag[1].max_count, &or_null(bag[1].type_.as_ref())]);
    let given = Tree { name: "a".into(), under: vec![leaf("b", None)], first: Some(Box::new(leaf("c", Some(leaf("d", None))))) };
    typed.set_tree(Some(&given))?;
    let tree = typed.tree()?.expect("a tree");
    assert_eq!(tree, given);
    let first = tree.first.as_ref().expect("c");
    let last = first.first.as_ref().expect("d");
    say("tree", &[&tree.name, &tree.under[0].name, &first.name, &last.name, &there(&last.first)]);
    typed.set_grid(&[vec![Some(Rank::SuperRare), None], vec![]])?;
    let grid = typed.grid()?;
    say("grid", &[&grid.len(), &(grid[0][0] == Some(Rank::SuperRare)), &or_null(grid[0][1].map(name)), &grid[1].len()]);
    typed.set_scores(&BTreeMap::from([("x y".to_owned(), vec![0.5]), (String::new(), vec![])]))?;
    let scores = typed.scores()?;
    say("map", &[&scores.len(), &thousand(scores["x y"][0]), &scores[""].len()]);
    typed.set_names(Some(&["n".to_owned()]))?;
    typed.set_page(&Page_ { count: 3, page: 4 })?;
    typed.set_max_health(10)?;
    typed.set_max_health_(20)?;
    say("escaped", &[&typed.names()?.expect("names")[0], &typed.page_()?.count, &typed.page_()?.page, &typed.max_health()?, &typed.max_health_()?]);
    typed.set_maybe(None)?;
    typed.set_names(None)?;
    typed.set_tree(None)?;
    say("nulls", &[&or_null(typed.maybe()?), &there(&typed.names()?), &there(&typed.tree()?)]);
    typed.style().color_accent("#00ff00")?;
    typed.style().page_("2px")?;
    typed.style().base("2px")?;

    // What the page changes.
    typed.on_count(|value| say("on count", &[&value]));
    typed.on_maybe(|value| say("on maybe", &[&or_null(value)]));
    typed.on_tree(|value| say("on tree", &[&or_null(value.map(|tree| tree.name))]));
    typed.on_bag(|value| say("on bag", &[&value.len(), &value[0].name]));
    typed.tell_count(7)?;
    turn()?;
    typed.tell_maybe(Some(8))?;
    turn()?;
    typed.tell_maybe(None)?;
    turn()?;
    typed.tell_tree(Some(&leaf("t", None)))?;
    turn()?;

    // The page's functions.
    say("null", &[&there(&typed.echo_tree(None)?)]);
    let nobody = || Right { left: None, hands: vec![], by_name: BTreeMap::new() };
    let given = Right {
        left: Some(Box::new(Left { right: None, size: 0.5 })),
        hands: vec![Left { right: Some(Box::new(nobody())), size: 2.0 }],
        by_name: BTreeMap::from([("k".to_owned(), nobody())]),
    };
    let right = typed.echo_right(&given)?;
    assert_eq!(right, given);
    let left = right.left.as_ref().expect("a left");
    say("right", &[&thousand(left.size), &there(&left.right), &right.hands.len(), &right.hands[0].size.round(), &right.by_name.len(), &there(&right.by_name["k"].left)]);
    let item = Item { name: "Bow".into(), max_count: 2, rank: Rank::Common, notes: vec!["n".into()], type_: None };
    let by = BTreeMap::from([("k".to_owned(), BTreeMap::new())]);
    say("items", &[&typed.echo_items(&[item.clone(), item.clone()], &by)?[1].name]);
    let inner = BTreeMap::from([("b".to_owned(), None), ("c".to_owned(), Some(item.clone()))]);
    let table = typed.echo_table(&BTreeMap::from([("a".to_owned(), inner), ("d".to_owned(), BTreeMap::new())]))?;
    say("table", &[&table.len(), &there(&table["a"]["b"]), &table["a"]["c"].as_ref().expect("c").name, &table["d"].len()]);
    let others = (typed.echo_empty(&Empty {})? == Empty {}, typed.echo_text("")?.is_empty());
    say("others", &[&others.0, &others.1, &typed.echo_wide(1, 2, 3, 4, 5, 6, 7)?]);
    say("left out", &[&typed.describe("a", None, None)?, &typed.describe("a", Some(5), None)?, &typed.describe("a", Some(5), Some(Some(Rank::SuperRare)))?, &typed.describe("a", Some(5), Some(None))?]);
    say("words", &[&typed.update(1, 2, 3, 4)?, &typed.open_(5)?]);

    // The program's functions.
    tried("price", typed.ask_price(&item));
    typed.define_price(|item| item.max_count * 100)?;
    say("price", &[&typed.ask_price(&item)?]);
    typed.define_rank_of(|scores, rank| vec![rank.unwrap_or(Rank::None); scores["a"] as usize])?;
    let ranks = typed.ask_rank_of(&BTreeMap::from([("a".to_owned(), 2)]), None)?;
    let one = typed.ask_rank_of(&BTreeMap::from([("a".to_owned(), 1)]), Some(Rank::Common))?;
    say("rank of", &[&name(ranks[0]), &name(ranks[1]), &name(one[0])]);
    let noted = Rc::new(RefCell::new(String::new()));
    let notes = noted.clone();
    typed.define_note(move |words, times| *notes.borrow_mut() = format!("{words} {times}"))?;
    typed.ask_note("hello", 3)?;
    say("note", &[&noted.borrow()]);
    typed.define_half(|value| value / 2.0)?;
    say("half", &[&thousand(typed.ask_half(5.0)?)]);
    typed.define_wide(|a, _, _, _, _, _, g| a * 10 + g)?;
    say("wide", &[&typed.ask_wide(1, 2, 3, 4, 5, 6, 7)?]);
    typed.define_nothing(|| say("nothing", &[]))?;
    typed.ask_nothing()?;
    typed.define_search(|text, answer| {
        std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(50));
            answer.send(vec![Item { name: text, max_count: 1, rank: Rank::Common, notes: vec![], type_: None }]);
        });
    })?;
    typed.ask_search("later")?;
    for _ in 0..500 {
        turn()?;
        if typed.bag()?[0].name == "later" {
            break;
        }
        std::thread::sleep(Duration::from_millis(10));
    }
    turn()?;
    std::panic::set_hook(Box::new(|_| {}));
    typed.define_price(|_| panic!("no such item"))?;
    tried("a function that fails", typed.ask_price(&item));
    typed.page().undefine("price")?;
    tried("a function taken back", typed.ask_price(&item));
    Ok(())
}
END
if [ -z "$(command -v rustc)" ]; then
    echo "skip  no rustc: nothing is compiled in Rust"
else
    rust() { rustc --edition 2021 -D warnings --extern lilyframe_embed=bin/liblilyframe_embed.rlib "$@"; }
    check "Rust: the crate" rust.out eval 'CARGO_MANIFEST_DIR="$bases/rust" CARGO_PKG_VERSION=0 rustc --edition 2024 --crate-type rlib --crate-name lilyframe_embed --cap-lints warn -o bin/liblilyframe_embed.rlib "$bases/rust/src/lib.rs" > rust.out 2>&1'
    for one in types/*/*.rs; do printf '#[path = "%s"]\npub mod %s_;\n' "$work/$one" "$(basename "$one" .rs)"; done > all.rs
    check "Rust: all of them in one program" rust.out eval 'rust --crate-type rlib --emit metadata -o bin/all.rmeta all.rs > rust.out 2>&1'
    cp types/typed/typed.rs .
    check "Rust: the program is compiled" rust.out eval 'rust -o bin/rust check.rs > rust.out 2>&1'
    runs Rust bin/rust
    rust_wrong() {
        printf 'mod typed;\nuse typed::*;\npub fn wrong(typed: &Typed) {\n%s\n}\n' "$(cat wrong.txt)" > wrong.rs
        rust -A warnings --crate-type rlib --emit metadata -o bin/wrong.rmeta wrong.rs
    }
    echo 'let _ = typed.set_countt(1);' > wrong.txt && refused Rust "a wrong name" 'no method named `set_countt`' rust_wrong
    echo 'let _ = typed.set_count("a");' > wrong.txt && refused Rust "a wrong type" 'expected `i64`' rust_wrong
    echo 'let _ = typed.set_rank("common");' > wrong.txt && refused Rust "a text for an enum" 'expected `Rank`' rust_wrong
    echo 'let _ = typed.define_price(|item| item.nam);' > wrong.txt && refused Rust "a wrong field" 'no field `nam`' rust_wrong
    echo 'let _: i64 = typed.maybe().unwrap();' > wrong.txt && refused Rust "a value that may be None" 'found .*Option<i64>' rust_wrong
fi

# C#: version 9 of the language, over netstandard2.0, as Unity has them.
cat > check.cs.txt <<'END'
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TypedPage;

internal static class Check
{
    private static void Say(string what, params object?[] values) => Console.WriteLine(what + ": " + string.Join(" ", values.Select(value => value switch
    {
        null => "null",
        bool yes => yes ? "true" : "false",
        Rank rank => rank == Rank.Common ? "common" : rank == Rank.SuperRare ? "superRare" : "none",
        _ => value.ToString(),
    })));

    private static void Tried(string what, Action act)
    {
        try
        {
            act();
            Say(what, "done");
        }
        catch (Exception)
        {
            Say(what, "refused");
        }
    }

    private static object? There(object? value) => value == null ? null : "there";

    private static long Thousand(double value) => (long)Math.Round(value * 1000);

    private static Tree Leaf(string name, Tree? first = null) => new Tree(name, new Tree[0], first);

    private static void Main(string[] arguments)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        using Typed typed = Typed.Open(arguments[0]);

        // What the page starts with.
        Say("numbers", typed.Count, Thousand(typed.Ratio), typed.IsLit);
        Say("text", typed.Text);
        Say("empty", typed.Maybe, typed.Rank, typed.Bag.Count, There(typed.Tree), typed.Grid.Count, There(typed.Names));
        Say("map", typed.Scores.Count, typed.Scores["a"].Count, Thousand(typed.Scores["a"][1]));
        Say("escaped", typed.Page_.Count, typed.Page_.Page, typed.Style_, typed.MaxHealth, typed.MaxHealth_);

        // There and back.
        const string text = "é \"\\ \n\t 🐸";
        typed.Count = long.MinValue;
        typed.Ratio = 0.25;
        typed.IsLit = true;
        typed.Text = text;
        Say("numbers", typed.Count, Thousand(typed.Ratio), typed.IsLit, typed.Text == text);
        typed.Maybe = 5;
        typed.Rank = Rank.SuperRare;
        typed.Bag = new[] { new Item("Sword", 1, Rank.None, new[] { "sharp", "" }, "steel"), new Item("", 9007199254740993, Rank.Common, new string[0], null) };
        IReadOnlyList<Item> bag = typed.Bag;
        Say("bag", bag.Count, bag[0].Name, bag[0].MaxCount, bag[0].Rank, bag[0].Notes.Count, bag[0].Type, bag[1].MaxCount, bag[1].Type);
        typed.Tree = new Tree("a", new[] { Leaf("b") }, Leaf("c", Leaf("d")));
        Tree tree = typed.Tree;
        Say("tree", tree.Name, tree.Under[0].Name, tree.First!.Name, tree.First.First!.Name, tree.First.First.First);
        typed.Grid = new[] { new Rank?[] { Rank.SuperRare, null }, new Rank?[0] };
        Say("grid", typed.Grid.Count, typed.Grid[0][0] == Rank.SuperRare, typed.Grid[0][1], typed.Grid[1].Count);
        typed.Scores = new Dictionary<string, IReadOnlyList<double>> { ["x y"] = new[] { 0.5 }, [""] = new double[0] };
        Say("map", typed.Scores.Count, Thousand(typed.Scores["x y"][0]), typed.Scores[""].Count);
        typed.Names = new[] { "n" };
        typed.Page_ = new Page_(3, 4);
        (typed.MaxHealth, typed.MaxHealth_) = (10, 20);
        Say("escaped", typed.Names[0], typed.Page_.Count, typed.Page_.Page, typed.MaxHealth, typed.MaxHealth_);
        typed.Maybe = null;
        typed.Names = null;
        typed.Tree = null;
        Say("nulls", typed.Maybe, typed.Names, typed.Tree);
        typed.Style.ColorAccent = "#00ff00";
        typed.Style.Page = "2px";
        typed.Style.Base = "2px";

        // What the page changes.
        typed.CountChanged += value => Say("on count", value);
        typed.MaybeChanged += value => Say("on maybe", value);
        typed.TreeChanged += value => Say("on tree", value?.Name);
        typed.BagChanged += value => Say("on bag", value.Count, value[0].Name);
        typed.TellCount(7);
        typed.Page.Update(out _);
        typed.TellMaybe(8);
        typed.Page.Update(out _);
        typed.TellMaybe(null);
        typed.Page.Update(out _);
        typed.TellTree(Leaf("t"));
        typed.Page.Update(out _);

        // The page's functions.
        Say("null", typed.EchoTree(null));
        Right nobody = new Right(null, new Left[0], new Dictionary<string, Right>());
        Right right = typed.EchoRight(new Right(new Left(null, 0.5), new[] { new Left(nobody, 2) }, new Dictionary<string, Right> { ["k"] = nobody }));
        Say("right", Thousand(right.Left!.Size), right.Left.Right, right.Hands.Count, right.Hands[0].Size, right.ByName.Count, right.ByName["k"].Left);
        Item item = new Item("Bow", 2, Rank.Common, new[] { "n" }, null);
        var none = new Dictionary<string, Item?>();
        Say("items", typed.EchoItems(new[] { item, item }, new Dictionary<string, IReadOnlyDictionary<string, Item?>> { ["k"] = none })[1].Name);
        var table = typed.EchoTable(new Dictionary<string, IReadOnlyDictionary<string, Item?>>
        {
            ["a"] = new Dictionary<string, Item?> { ["b"] = null, ["c"] = item },
            ["d"] = none,
        });
        Say("table", table.Count, table["a"]["b"], table["a"]["c"]!.Name, table["d"].Count);
        Say("others", typed.EchoEmpty(new Empty()) != null, typed.EchoText("") == "", typed.EchoWide(1, 2, 3, 4, 5, 6, 7));
        Say("left out", typed.Describe("a"), typed.Describe("a", 5), typed.Describe("a", 5, Rank.SuperRare), typed.Describe("a", 5, null));
        Say("words", typed.Update(1, 2, 3, 4), typed.Open_(5));

        // The program's functions.
        Tried("price", () => typed.AskPrice(item));
        typed.Price = given => given.MaxCount * 100;
        Say("price", typed.AskPrice(item));
        typed.RankOf = (scores, rank) => Enumerable.Repeat(rank ?? Rank.None, (int)scores["a"]).ToList();
        IReadOnlyList<Rank> ranks = typed.AskRankOf(new Dictionary<string, long> { ["a"] = 2 }, null);
        Say("rank of", ranks[0], ranks[1], typed.AskRankOf(new Dictionary<string, long> { ["a"] = 1 }, Rank.Common)[0]);
        typed.Note = (words, times) => Say("note", words, times);
        typed.AskNote("hello", 3);
        typed.Half = value => value / 2;
        Say("half", Thousand(typed.AskHalf(5)));
        typed.Wide = (a, b, c, d, e, f, g) => a * 10 + g;
        Say("wide", typed.AskWide(1, 2, 3, 4, 5, 6, 7));
        typed.Nothing = () => Say("nothing");
        typed.AskNothing();
        typed.Search = async words =>
        {
            await Task.Delay(50);
            return new[] { new Item(words, 1, Rank.Common, new string[0], null) };
        };
        typed.AskSearch("later");
        for (int i = 0; i < 500 && typed.Bag[0].Name != "later"; i++)
        {
            typed.Page.Update(out _);
            Thread.Sleep(10);
        }
        typed.Page.Update(out _);
        typed.Price = _ => throw new InvalidOperationException("no such item");
        Tried("a function that fails", () => typed.AskPrice(item));
        typed.Price = null;
        Tried("a function taken back", () => typed.AskPrice(item));
    }
}
END
dotnet=$(command -v dotnet)
compiler=$([ -z "$dotnet" ] || "$dotnet" --list-sdks 2> /dev/null | sed -n 's/^\([^ ]*\) \[\(.*\)\]$/\2\/\1\/Roslyn\/bincore\/csc.dll/p' | tail -1)
standard=$(ls -d "$packages"/netstandard.library/*/build/netstandard2.0/ref 2> /dev/null | tail -1)
if [ ! -f "$compiler" ] || [ -z "$standard" ]; then
    echo "skip  no .NET SDK, or no netstandard.library package: nothing is compiled in C#"
else
    csharp() {
        local references=() one
        for one in "$standard"/*.dll; do references+=("-r:$one"); done
        "$dotnet" "$compiler" -nologo -langversion:9 -nostdlib -noconfig -warnaserror+ -nowarn:CS1701,CS1702 -unsafe "${references[@]}" "$bases"/csharp/*.cs types/typed/Typed.cs "$@"
    }
    check "C#: all of them in one program" csharp.out eval 'csharp -t:library -out:bin/all.dll $(ls types/*/*.cs | grep -v Typed.cs) > csharp.out 2>&1'
    mv check.cs.txt check.cs
    check "C#: the program is compiled" csharp.out eval 'csharp -t:exe -out:bin/csharp.dll check.cs > csharp.out 2>&1'
    version=$("$dotnet" --list-runtimes | sed -n 's/^Microsoft.NETCore.App \([^ ]*\) .*/\1/p' | tail -1)
    printf '{"runtimeOptions": {"framework": {"name": "Microsoft.NETCore.App", "version": "%s"}}}' "$version" > bin/csharp.runtimeconfig.json
    runs "C#" "$dotnet" bin/csharp.dll
    csharp_wrong() {
        printf 'using TypedPage;\ninternal static class Wrong\n{\n    public static void Do(Typed typed)\n    {\n%s\n    }\n}\n' "$(cat wrong.txt)" > wrong.cs
        csharp -t:library -out:bin/wrong.dll wrong.cs
    }
    echo 'typed.Countt = 1;' > wrong.txt && refused "C#" "a wrong name" "CS1061.*Countt" csharp_wrong
    echo 'typed.Count = "a";' > wrong.txt && refused "C#" "a wrong type" "CS0029" csharp_wrong
    echo 'typed.Rank = "common";' > wrong.txt && refused "C#" "a text for an enum" "CS0029.*Rank" csharp_wrong
    echo 'typed.Price = item => item.Nam;' > wrong.txt && refused "C#" "a wrong field" "CS1061.*Nam" csharp_wrong
    echo 'long n = typed.Maybe;' > wrong.txt && refused "C#" "a value that may be null" "CS0266" csharp_wrong
fi

# What each language gave its stand-in, as values: the spaces, the order of members and 5 for 5.0 are its own.
if [ -s python.log ]; then
    cat > logs.py <<'END'
import json
import sys


def read(path):
    with open(path, encoding="utf-8") as file:
        lines = [line.rstrip("\n").split(" ", 2) for line in file]
    return [(what, name, json.loads(value)) for what, name, value in lines]


first, *others = [read(path) for path in sys.argv[1:]]
for path, other in zip(sys.argv[2:], others):
    for wanted, given in zip(first, other):
        if wanted != given:
            print(path, given, "not", wanted)
sys.exit(len(first) < 50 or any(other != first for other in others))
END
    check "all languages give the page the same JSON" logs.txt eval 'python3 logs.py *.log > logs.txt 2>&1'
fi

echo "$((all - bad)) of $all"
[ "$bad" = 0 ]
