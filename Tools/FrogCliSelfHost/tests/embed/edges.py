"""edges.py <folder> <runner or -> <author | host | native>: the pages of tests/embed/edges, for EmbedEdges.sh. `author`:
what an ordinary page or script may have, all of it crossing both ways. `host`: an application that sends anything; each
message is answered or refused with words, and the program still answers the next one. `native`: a script that calls a
native library. Prints one line a check, as drive.py."""
import sys

import host

folder, runner, what = sys.argv[1], None if sys.argv[2] == "-" else sys.argv[2], sys.argv[3]


def check(name, got, want):
    if got == want:
        print("ok    " + name)
    else:
        print(f"FAIL  {name}\n      got  {str(got)[:900]}\n      want {str(want)[:900]}")


def told(program, channel, payload):
    failed = program.post(channel, payload)
    return program.take() + [("error", one) for one in failed]


def place(line, file="wrong.fletx"):
    """The end of an lf:throw: a native library does not know where."""
    return [file, line] if runner else ["", 0]


def author():
    sword = {"name": "Sword", "count": 1, "rank": "epic", "tags": ["sharp"], "price": 2.5}
    bread = {"name": "Bread", "count": 3, "rank": "common", "tags": [], "price": None}
    box = {"items": {"a b": [sword, bread], "": []}, "best": None, "locked": False}
    p = host.open_program(folder + "/ui/screens", "everything", runner, {"open": lambda chest, how: chest if chest["best"] else None})
    ready = p.take()
    check("ready is said once", [c for c, _ in ready], ["lf:ready"])
    check("a record of another file, from the start", ready[0][1]["values"]["item"], sword)
    values = {"lit": False, "count": -5, "ratio": 2.25, "title": "\u00e9\U0001f438\"\\", "maybeBool": True, "maybeInt": 0, "maybeFloat": 1.5, "maybeText": "",
              "rank": "epic", "maybeRank": "rare", "item": bread, "chest": box, "chests": {"x": [box, box], "y": []},
              "pairs": [None, {"left": 1, "right": None}, {"left": 2, "right": "epic"}], "maps": [{}, {"a": {"b": None, "c": 4}}], "maybeList": [1, 2, 3],
              "chain": {"value": 1, "next": {"value": 2, "next": None}}, "empty": ["x", ""]}
    for name, value in values.items():
        check(f"{name} crosses", (told(p, "lf:set", [name, value]), told(p, "lf:get", [1, name])), ([], [("lf:return", [1, value])]))
        if name.startswith("maybe"):
            check(f"{name} may be null", (told(p, "lf:set", [name, None]), told(p, "lf:get", [1, name])), ([], [("lf:return", [1, None])]))
    check("a record given and returned", told(p, "lf:call", [1, "swap", [{"left": 4, "right": None}]]), [("lf:return", [1, {"left": 5, "right": "rare"}])])
    check("a list of records becomes a value", told(p, "lf:call", [1, "put", ["w", [sword]]]), [("lf:value", ["chest", {"items": {"w": [sword]}, "best": sword, "locked": False}]), ("lf:return", [1, 1])])
    check("a record goes to the application and comes back", told(p, "lf:call", [1, "opened", []]), [("lf:return", [1, True])])
    check("a list goes, and is answered later", (told(p, "lf:call", [1, "sorted", []]), told(p, "lf:answer", [1, [bread, sword]])), ([("lf:app", ["sort", [[bread]], 1]), ("lf:return", [1, None])], [("lf:value", ["count", 2])]))
    check("a table of tables of records", told(p, "lf:call", [1, "table", []]), [("lf:return", [1, {"a": {"b": bread, "c": None}}])])
    p.fire(p.find("#b"), "click")
    check("a click", (p.take(), p.find("#count").words()), ([("lf:value", ["count", 3])], "3"))
    check("a token of a sheet above, for the dark theme alone", (told(p, "lf:style", ["--lf-ink--dark", "#fff"]), p.root.style), ([], {"--lf-ink--dark": "#fff"}))
    p.close()

    p = host.open_program(folder + "/ui", "keywords", runner, {"close": lambda a, b: a + len(b)})
    p.take()
    for name, value in {"type": "u", "value": 9, "name": "m", "text": "y", "key": 1, "set": 4, "get": 5, "size": 6, "style": "s", "data": [], "mode": "end"}.items():
        check(f"a value named {name}", (told(p, "lf:set", [name, value]), told(p, "lf:get", [1, name])), ([], [("lf:return", [1, value])]))
    check("a function named delete", told(p, "lf:call", [1, "delete", [3, "x"]]), [("lf:return", [1, 3])])
    check("parameters left out", [told(p, "lf:call", [1, "print2", given])[0][1][1] for given in ([], [5], [5, 6])], [3, 7, 11])
    p.close()

    p = host.open_program(folder, "twosheets", runner)
    p.take()
    check("a token two sheets have, each by its own name", ([told(p, "lf:style", [name, "red"]) for name in ("--lf-ink", "--lf-ink--in-look")], p.root.style), ([[], []], {"--lf-ink": "red", "--lf-ink--in-look": "red"}))
    p.close()

    for at, name in ((folder + "/ui", "nostore"), (folder + "/ui", "untyped"), (folder + "/ui", "emptystore"), (folder + "/ui", "list"), (folder, "bare"), (folder, "nothing"), (folder, "hello"), (folder, "mainy")):
        p = host.open_program(at, name, runner)
        first = p.take()
        check(f"{name}: a program with little to give opens, and refuses what it does not have", (first[0][0], told(p, "lf:call", [1, "x", []])), ("lf:ready", [("lf:throw", [1, "FLET1884", 'there is no function "x" in this program', "", 0])]))
        if name == "untyped":
            check("an App with no type written is shown", p.find("#shown").words(), "shown")
        if name == "mainy":
            check("a script's own main is a function as another, and prints to the console", (told(p, "lf:call", [2, "main", []]), p.logged), ([("lf:return", [2, None])], [("log", "main ran")]))
        p.close()


def hostile():
    p = host.open_program(folder, "wrong", runner, {"price": lambda item: 5})
    p.take()

    def alive(after):
        got = told(p, "lf:call", [1, "echo", ["ok"]])
        if got != [("lf:return", [1, "ok"])]:
            check("the program answers after " + str(after)[:60], got, "ok")

    def each(name, channel, payloads, expected):
        wrong = []
        for one in payloads:
            got = told(p, channel, one)
            if not expected(got):
                wrong.append((str(one)[:60], got))
            alive(one)
        check(name, wrong, [])

    nine = "9" * 400
    tree = lambda deep: '["tree",' + '{"name":"a","under":[' * deep + "]}" * deep + "]"
    fault = lambda got: len(got) == 1 and got[0][0] == "lf:fault" and got[0][1][0] in ("set", "call", "answer", "style") and got[0][1][2]
    each("odd values that are what was asked", "lf:set", ['["count",-0]', '["count",1e2]', '["count",9223372036854775807]', '["count",-9223372036854775808]', '["ratio",-0.0]', '["ratio",1e-999999]',
                                                          '["title","\\u0000"]', '["title","\\ud83d"]', '["table",{"a":1,"a":2}]', '["table",{"__proto__":1}]', tree(90)], lambda got: got == [])
    each("numbers that do not fit", "lf:set", [f'["count",{n}]' for n in ("1e999999", nine, "9" * 5000, "1.", ".5", "+1", "NaN", "0x10", "--1", "1-1", "9223372036854775808", "-9223372036854775809", "true", '"1"', "null", "1.5")] +
         [f'["ratio",{n}]' for n in ("1e999999", '"1"', "Infinity", nine, "true", "null")], fault)
    each("values of another type", "lf:set", ['["items",[{"name":"a"}]]', '["items",[{"count":1,"name":"a","x":1}]]', '["items",{}]', '["items",[null]]', '["table",[]]', '["table",{"a":"1"}]', '["rank","mid"]', '["rank",0]', '["rank",null]', '["title",5]',
                                              '["title",' + "[" * 199 + "]" * 199 + "]"], fault)
    each("names it does not have", "lf:set", ['["",1]', '["App",1]', '["setCount",1]', '["__lf_read",1]', '["count\\u0000",1]', '[["count"],1]', "[null,1]", "[]"], fault)
    each("what is no JSON", "lf:set", ["", " ", "null", "{", '"', '["', "\\", '["count",1] x', '["count",1]]', '["count" 1]', '["count",]', '["title","\\q"]', '["title","\\u12"]', "[\"title\",'a']", '["title","a" "b"]', '["table",{1:1}]', '["table",{"a":1,}]'], fault)
    each("too deep", "lf:set", ["[" * 100000, tree(110), tree(5000), "{" * 5000, '["title",' * 5000], fault)
    check("nothing refused was kept", (told(p, "lf:get", [1, "count"]), told(p, "lf:get", [1, "rank"])), ([("lf:return", [1, -9223372036854775808])], [("lf:return", [1, "low"])]))
    told(p, "lf:set", ["count", 1])

    each("calls of what is not there", "lf:call", [[1, "App", []], [1, "setCount", [4]], [1, "start", []], [1, "__lf_start", []], [1, "", []], [1, "half"], [1], [1, 2, 3], [1, "half", {"of": 1}], [1, "half", []], [1, "half", [1, 2]], [1, "half", ["1"]]],
         lambda got: len(got) == 1 and got[0][0] == "lf:throw" and got[0][1][:2] == [1, "FLET1884"] and got[0][1][3:] == ["", 0])
    each("calls without a number", "lf:call", [[], [1.5, "half", [1]], [1e30, "half", [1]], ["1", "half", [1]], [None, "half", [1]]], fault)
    check("a number of 64 bits", told(p, "lf:call", [9007199254740993, "half", [1]]), [("lf:return", [9007199254740993, 10])])

    check("an error of the author's, and its place", told(p, "lf:call", [1, "half", [-1]]), [("lf:throw", [1, "Half", "below zero", *place(26)])])
    check("one of the language", told(p, "lf:call", [1, "half", [0]]), [("lf:throw", [1, "FLET2002", "Division by zero.", *place(27)])])
    check("an index", [(c, v[1], v[3:]) for c, v in told(p, "lf:call", [1, "pick", [7]])], [("lf:throw", "FLET2501", place(31))])
    check("an error thrown again has the place of the second", told(p, "lf:call", [1, "rethrow", []]), [("lf:throw", [1, "Again", "below zero", *place(39)])])
    check("a change before an error is told", told(p, "lf:call", [1, "setThrow", []]), [("lf:value", ["count", 77]), ("lf:throw", [1, "After", "a change", *place(40)])])
    check("an infinite answer is null", told(p, "lf:call", [1, "toNan", []]), [("lf:return", [1, None])])
    check("a deep call", told(p, "lf:call", [1, "deep", [10000]]), [("lf:return", [1, 10000])])
    if runner:
        # (A native library has the stack of the process, and no guard: Docs/froglet/embed.md.)
        check("a call without end has an answer", [(c, v[:2], v[3:]) for c, v in told(p, "lf:call", [5, "forever", []])], [("lf:throw", [5, "FLET5003"], place(30))])
        alive("forever")
    check("a long list", len(told(p, "lf:call", [1, "many", [20000]])[0][1][1]), 20000)
    check("a long text", told(p, "lf:call", [1, "echo", ["\u00e9" * 300000]])[0][1][1] == "\u00e9" * 300000, True)

    p.answers.update(price=lambda item: "x")
    check("the application answers with another type", told(p, "lf:call", [1, "ask", ["a"]]), [("lf:throw", [1, "FLET1884", 'the answer of price: an Int was expected, not "x"', "", 0])])
    p.answers.clear()
    check("the application does not have it", told(p, "lf:call", [1, "ask", ["a"]]), [("lf:throw", [1, "FLET1885", "the application does not give 'price'", "", 0])])
    each("answers to nothing", "lf:answer", [[5, 1], [0, 1], [-1, 1], ["1", 1], [1.5, 1], [], [None], [1e300, 1]], fault)
    told(p, "lf:call", [1, "askLater", ["a"]])
    first, second = told(p, "lf:answer", [1, "x"]), told(p, "lf:answer", [1, 5])
    check("a wrong answer is a fault, and so is the next to the same question", (bool(fault(first)), bool(fault(second))), (True, True))
    told(p, "lf:call", [1, "askLater", ["a"]])
    got = told(p, "lf:answer", [2, 13])
    check("a receiver that fails: its change is told, and its error is in the console", (got[0], got[1][0], got[1][1].startswith("Unlucky: 13")), (("lf:value", ["count", 13]), "error", True))
    alive("a receiver that fails")

    got = told(p, "lf:set", ["index", 9])
    check("a value the page cannot draw is its error, with its place", [c for c, _ in got] + ["wrong.fletx:44:" in str(got) or not runner], ["error", True])
    alive("a page that failed")
    check("and the next one is drawn", (told(p, "lf:set", ["index", 1]), p.find("#word").words()), ([], "one"))
    check("a click that fails", (p.fire(p.find("#b"), "click"), p.take())[1], [])
    alive("a click that fails")

    each("channels that are not", "lf:ready", [[1]], lambda got: got[0][0] == "lf:fault")
    for name in ("lf:value", "lf:", "lf:SET"):
        each(f"the channel {name}", name, [[1]], lambda got: got[0][0] == "lf:fault")
    for name in ("LF:set", "", "x" * 100000):
        each(f"a channel of the author's own ({name[:6]})", name, [[1]], lambda got: got == [])
    each("styles that are not", "lf:style", [["--lf-x", "1"], ["--lf-x;color", "1"], ["--a", None], ["--a"], ["--" + "a" * 300, "1"], ["-- a", "1"], ["--\u00e9", "1"], ["", ""], ["color", "red"]], fault)
    p.close()


def native():
    p = host.open_program(folder, "weigh", None, {"limit": lambda: 100})
    check("a native library is called", (p.take()[0][0], told(p, "lf:call", [1, "weight", [1, 5]]), p.logged), ("lf:ready", [("lf:value", ["last", 55]), ("lf:return", [1, 55])], [("log", "weighed 55")]))
    check("beside the application", [told(p, "lf:call", [1, "fits", [n]])[0][1][1] for n in (2, 3)], [True, False])
    p.close()


{"author": author, "host": hostile, "native": native}[what]()
