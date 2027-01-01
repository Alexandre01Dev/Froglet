"""What Embed.sh asks of the programs of embed/pages, once made: drive.py <page folder> <script folder> [runner]."""
import json
import random
import struct
import sys

import host

pages, runner = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None
bad = 0


def check(what, got, want):
    global bad
    if got == want:
        print("ok    " + what)
    else:
        bad += 1
        print("FAIL  %s\n      got  %r\n      want %r" % (what, got, want))


def told(program, channel, payload):
    errors = program.post(channel, payload)
    return program.take() + [("error", e) for e in errors]


ranks = {"low": "bronze", "high": "gold"}
p = host.open_program(pages, "all", runner, {"half": lambda n: n / 2, "rankName": lambda r: ranks[r]})
first = {"count": 9007199254740993, "ratio": 0.5, "lit": False, "title": "a \"quoted\" \\ text\n\u00e9\U0001F438", "maybe": None, "marks": [1, 2],
         "scores": {"a": 1}, "place": None, "ranks": [], "grid": [], "plain": 5}
check("the values, once, when it is ready", p.take(), [("lf:ready", {"values": first})])
check("App is in the page", p.find("#more").words(), "9007199254740993")

for name, value in [("count", -9223372036854775807), ("count", 73), ("ratio", 1), ("ratio", -2.25e-3), ("lit", True), ("title", "\u2028\t\"x\"\\"), ("maybe", 4),
                    ("maybe", None), ("marks", []), ("marks", [9007199254740993, 2]), ("scores", {"b c": 2, "\u00e9": 3}), ("place", {"x": 1.5, "y": 2, "note": None}),
                    ("place", {"x": 1.5, "y": 2}), ("ranks", ["high", "low"]), ("grid", [[{"label": "a", "rank": "low", "next": "high"}], []]), ("plain", 6)]:
    check("set %s to %r: not told again" % (name, value), told(p, "lf:set", [name, value]), [])
    want = dict(value, note=None) if name == "place" else value
    check("  and it is that", told(p, "lf:get", [1, name]), [("lf:return", [1, want])])
check("a whole Float is an Int", (told(p, "lf:set", ["count", 73.0]), told(p, "lf:get", [2, "count"])), ([], [("lf:return", [2, 73])]))
check("the page shows it", p.find("#more").words(), "73")

for payload, name, why in [
        (["count", "x"], "count", 'an Int was expected, not "x"'), (["count", 1.5], "count", "an Int was expected, not 1.5"), (["count", None], "count", "an Int was expected, not null"),
        (["count", 9223372036854775808], "count", "9223372036854775808 is past what an Int holds"), (["count", 1e300], "count", "an Int was expected, not 1e+300"),
        (["lit", 1], "lit", "a Bool was expected, not 1"), (["title", {}], "title", "a String was expected, not an object"),
        (["marks", [1, "x"]], "marks", '[1]: an Int was expected, not "x"'), (["marks", 3], "marks", "a list was expected, not 3"),
        (["scores", {"a": [], "b": 1}], "scores", "a: an Int was expected, not a list"), (["place", {"x": 1}], "place", "y: missing, and a Float was expected"),
        (["place", {"x": 1, "y": 2, "z": 3}], "place", 'the record Place has no field "z"'), (["ranks", ["mid"]], "ranks", '[0]: a Rank (low, high) was expected, not "mid"'),
        (["grid", [[{"label": 1, "rank": "low"}]]], "grid", "[0][0].label: a String was expected, not 1"), (["nope", 1], "nope", "there is no value of this name"),
        (["hidden", 1], "hidden", "there is no value of this name"), (["count"], "count", "missing, and a value was expected")]:
    check("refused: set %r" % (payload,), told(p, "lf:set", payload), [("lf:fault", ["set", name, why])])
check("and nothing changed", told(p, "lf:get", [3, "count"]), [("lf:return", [3, 73])])
for channel, payload, want in [
        ("lf:set", "not json", ["set", "", "the message is not a JSON list"]), ("lf:set", "", ["set", "", "the message is not a JSON list"]), ("lf:set", {"a": 1}, ["set", "", "the message is not a JSON list"]),
        ("lf:set", [], ["set", "", "missing, and a String was expected"]), ("lf:set", [4, 4], ["set", "", "a String was expected, not 4"]),
        ("lf:wat", [1], ["wat", "", "a message of this name is not known"]), ("lf:", [1], ["", "", "a message of this name is not known"]), ("lf:call", ["x", "twice", [1]], ["call", "", 'an Int was expected, not "x"']),
        ("lf:answer", [99, 1], ["answer", "99", "this question was not asked, or was answered"]), ("lf:style", [1], ["style", "", "a String was expected, not 1"])]:
    check("a bad message is a fault: %s %r" % (channel, payload), told(p, channel, payload), [("lf:fault", want)])

chance = random.Random(1)


def crosses(name, value):
    """What comes back of a value written the ways JSON may be: whether it is the same."""
    text = json.dumps([name, value], ensure_ascii=chance.random() < 0.5, separators=chance.choice([None, (" , ", " :\n"), (",", ":")]))
    return told(p, "lf:set", text) == [] and told(p, "lf:get", [1, name]) == [("lf:return", [1, value])]


hard = ["\\", '"', "n", "u", "/", "\n", "\t", "\r", "\b", "\f", "\0", "\1", "\2", "\x1f", "\u00e9", "\u20ac", "\U0001F438", "a", " ", ",", "]", "}"]
texts = ["".join(chance.choice(hard) for _ in range(chance.choice([5, 20, 2047, 2048, 2049, 6000]))) for _ in range(30)]
check("texts of hard characters, short and long", [t for t in texts if not crosses("title", t)], [])
floats = [0.1, 1e300, 5e-324, 1.7976931348623157e308, 2.2250738585072014e-308, 1e23, -0.5] + [f for f in (struct.unpack("d", struct.pack("Q", chance.getrandbits(64)))[0] for _ in range(60)) if abs(f) < 1e309]
pairs = ["x" * at + "\U0001F438\u00e9\\\U0001F438" * 400 for at in range(12)]
check("a long text is read by pieces, no character cut", [at for at in range(12) if told(p, "lf:set", json.dumps(["title", pairs[at]])) or told(p, "lf:get", [1, "title"]) != [("lf:return", [1, pairs[at]])]], [])
check("each Float is the one sent", [f for f in floats if not crosses("ratio", f)], [])
check("one too large is refused", told(p, "lf:set", '["ratio",1e309]'), [("lf:fault", ["set", "ratio", "a Float was expected, not 1e309"])])
broken = 0
for _ in range(200):
    message = list(chance.choice(['["grid",[[{"label":"a\\\"\\u00e9","rank":"low"}],[]]]', '["ratio",-1.25e-3]', '[1,"twice",[1]]']))
    for _ in range(chance.randrange(1, 4)):
        at = chance.randrange(len(message))
        message[at:at + chance.randrange(2)] = chance.choice(["", *'[]{}",:\\u0e-+.1 '])
    broken += len(p.post(chance.choice(["lf:set", "lf:call", "lf:get", "lf:answer", "lf:style"]), "".join(message)))
p.take()
check("a message cut or changed anywhere never fails the program", (broken, crosses("ratio", 0.5), crosses("grid", [])), (0, True, True))
told(p, "lf:set", ["count", 73])

check("a call", told(p, "lf:call", [7, "twice", [21]]), [("lf:return", [7, 42])])
check("a call that gives nothing", told(p, "lf:call", [8, "left", [21]]), [("lf:throw", [8, "FLET1884", 'there is no function "left" in this program', "", 0])])
place = {"x": 1.0, "y": 2.0, "note": "n"}
check("records and tables cross", told(p, "lf:call", [9, "echo", [place, ["low"], {"t": [1, 2.5]}]]), [("lf:return", [9, place])])
check("the last parameters may be left out", [told(p, "lf:call", [1, "optional", given])[0][1][1] for given in ([1], [1, 2], [1, 2, "z"])], ["1 10 x", "1 2 x", "1 2 z"])
check("too many", told(p, "lf:call", [1, "optional", [1, 2, "z", 4]]), [("lf:throw", [1, "FLET1884", "optional takes 1 to 3 values, not 4", "", 0])])
check("too few", told(p, "lf:call", [1, "twice", []]), [("lf:throw", [1, "FLET1884", "twice takes 1 value, not 0", "", 0])])
check("a wrong one", told(p, "lf:call", [1, "echo", [{"x": "a"}, [], {}]]), [("lf:throw", [1, "FLET1884", 'place.x: a Float was expected, not "a"', "", 0])])
check("not a list", told(p, "lf:call", [1, "twice", 4]), [("lf:throw", [1, "FLET1884", "a list was expected, not 4", "", 0])])
check("what it changed is told, and its error", told(p, "lf:call", [2, "fails", [1]]), [("lf:value", ["count", 1]), ("lf:throw", [2, "MINE", 'it "failed"', *(["all.fletx", 43] if runner else ["", 0])])])
thrown = told(p, "lf:call", [2, "fails", [0]])
check("an error of the language", [(c, v[0], v[1][:4], v[3:]) for c, v in thrown], [("lf:throw", 2, "FLET", ["all.fletx", 42] if runner else ["", 0])])
check("several changes are told once, before the answer", told(p, "lf:call", [3, "many", []]), [("lf:value", ["count", 3]), ("lf:value", ["plain", 50]), ("lf:return", [3, None])])

check("the page asks and is answered at once", told(p, "lf:call", [4, "asks", []]), [("lf:return", [4, 3.5])])
check("so does a file it includes", told(p, "lf:call", [4, "badge", ["high"]]), [("lf:return", [4, {"label": "gold", "rank": "high", "next": None}])])
check("the questions asked", p.asked[-2:], [("half", [7]), ("rankName", ["high"])])
p.answers["half"] = lambda n: "x"
check("a wrong answer", told(p, "lf:call", [4, "asksSoftly", []]), [("lf:return", [4, 'FLET1884 the answer of half: a Float was expected, not "x"'])])
p.answers["half"] = lambda n: 1 / 0
check("an application that failed", told(p, "lf:call", [4, "asksSoftly", []]), [("lf:return", [4, "FLET1885 division by zero"])])
del p.answers["half"]
check("no such function", told(p, "lf:call", [4, "asksSoftly", []]), [("lf:return", [4, "FLET1885 the application does not give 'half'"])])
check("uncaught, it is the call's", told(p, "lf:call", [4, "asks", []]), [("lf:throw", [4, "FLET1885", "the application does not give 'half'", "", 0])])

check("the page calls the application", told(p, "lf:call", [5, "talk", []]), [("lf:app", ["shout", ["hey", 2]]), ("lf:app", ["nothing", []]), ("lf:app", ["lookup", ["gold"], 1]), ("lf:return", [5, None])])
check("its answer comes later", told(p, "lf:answer", [1, {"label": "Au", "rank": "high"}]), [("lf:value", ["title", "Au"])])
check("and once", told(p, "lf:answer", [1, None]), [("lf:fault", ["answer", "1", "this question was not asked, or was answered"])])
told(p, "lf:call", [5, "talk", []])
check("a wrong answer is a fault", told(p, "lf:answer", [2, 5]), [("lf:fault", ["answer", "lookup", "a record Badge was expected, not 5"])])
told(p, "lf:call", [5, "talk", []])
check("a failed one is in the console", (told(p, "lf:answer", [3, None, "no gold"]), p.logged[-1:]), ([], [("error", "the application's function lookup failed: no gold")]))

p.fire(p.find("#more"), "click")
check("a click", sorted(p.take(), key=str), [("lf:app", ["shout", ["clicked", 1]]), ("lf:value", ["count", 4])])
check("the page's own messages still work", told(p, "own", "hey"), [("own", "hey!"), ("lf:value", ["plain", 7])])

check("a style", (told(p, "lf:style", ["--lf-color-accent", "#0f0"]), p.root.style), ([], {"--lf-color-accent": "#0f0"}))
check("and back", (told(p, "lf:style", ["--lf-color-accent", ""]), p.root.style), ([], {}))
check("a property of the page's own", (told(p, "lf:style", ["--mine", "1px"]), p.root.style), ([], {"--mine": "1px"}))
check("no such token", told(p, "lf:style", ["--lf-color-acent", "red"]), [("lf:fault", ["style", "--lf-color-acent", "no style sheet of this page has this token"])])
check("not a property of one's own", told(p, "lf:style", ["color", "red"])[0][1][:2], ["style", "color"])
p.close()

q = host.open_program(pages, "names", runner, {"now": lambda rank: "high" if rank == "one" else "low"})
check("a page that shows itself, and names that are the bridge's too", (q.take(), q.settle(), q.body.words().strip()), ([("lf:ready", {"values": {"n": 2, "j": "j", "a": [], "tree": None, "empty": {}}})], [], "2"))
check("a record in itself", (told(q, "lf:set", ["tree", {"name": "a", "under": [{"name": "b", "under": [], "first": None}]}]), told(q, "lf:get", [1, "tree"])),
      ([], [("lf:return", [1, {"name": "a", "under": [{"name": "b", "under": [], "first": None}], "first": None}])]))
check("where it is wrong in it", told(q, "lf:set", ["tree", {"name": "a", "under": [{"name": "b", "under": [{}]}]}]), [("lf:fault", ["set", "tree", "under[0].under[0].name: missing, and a String was expected"])])
check("its functions", [told(q, "lf:call", [1, *call])[0][1][1] for call in (["str", [1]], ["c", [7]], ["c", [8, "low"]], ["o", [[]]], ["x", []])], ["mine", 7, 8, "two", "high"])
q.close()

f = host.open_program(pages, "follows", runner, {})
f.take()
styles = lambda: {i: f.find("#" + i).style for i in ("same", "looks", "given", "row-a", "row-b", "fades", "fixed")}
at = lambda share, whole, fades: {"same": {"width": share, "height": "2px"}, "looks": {"width": share, "--share": whole}, "given": {"width": share}, "row-a": {"left": share}, "row-b": {"left": share}, "fades": fades, "fixed": {"color": "red"}}
check("the styles of a page as it opens", styles(), at("25.0%", "0.25", {"opacity": "0.5"}))
told(f, "lf:set", ["n", 0.5])
check("a style follows a state, as the attribute beside it", (styles(), f.find("#same").attributes.get("title")), (at("50.0%", "0.50", {"opacity": "0.5"}), "50.0%"))
told(f, "lf:set", ["bold", True])
check("a property a style gives no more is taken away", styles()["fades"], {"font-weight": "700"})
f.close()

s = host.open_program(pages, "script", runner, {"random": lambda most: 1 if most > 0 else 1 / 0})
check("a script is ready", s.take(), [("lf:ready", {"values": {"turns": 0, "side": "left"}})])
check("a script's call", told(s, "lf:call", [1, "turn", []]), [("lf:value", ["turns", 1]), ("lf:value", ["side", "right"]), ("lf:return", [1, "right"])])
check("an application that failed", told(s, "lf:call", [2, "safe", []]), [("lf:return", [2, "division by zero"])])
check("a question", told(s, "lf:call", [3, "wait", []]), [("lf:app", ["later", ["bell"], 1]), ("lf:return", [3, None])])
check("its answer", told(s, "lf:answer", [1, 9]), [("lf:value", ["turns", 9])])
check("no style", told(s, "lf:style", ["--x", "1"]), [("lf:fault", ["style", "--x", "a script has no style"])])
check("set", (told(s, "lf:set", ["side", "right"]), told(s, "lf:set", ["side", "up"])), ([], [("lf:fault", ["set", "side", 'a Side (left, right) was expected, not "up"'])]))
s.close()

sys.exit(1 if bad else 0)
