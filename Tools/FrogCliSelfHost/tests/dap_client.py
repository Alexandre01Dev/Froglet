#!/usr/bin/env python3
"""A Debug Adapter Protocol client for the tests of `frog debug` (Tools/FrogCliSelfHost/src/Cli/DebugSession.flet).

It starts the debugger as an editor does, over its standard input and output, and debugs
Examples/Froglet/debugging/orders.flet and small programs it writes in <work>. Standard library only.

    dap_client.py <work> <repo> <frog> [argument...]    one ok/FAIL line per check, then "N of M checks pass"
"""
import json
import pathlib
import queue
import subprocess
import sys
import threading
import time

WAIT = 60


class Session:
    """One `frog debug` and the program it runs."""

    def __init__(self, command, cwd):
        self.process = subprocess.Popen(command, cwd=cwd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE)
        self.seq = 0
        self.messages = queue.Queue()
        self.events = []
        self.stderr = b""
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=self._drain, daemon=True).start()

    def _drain(self):
        self.stderr = self.process.stderr.read()

    def _read(self):
        stream = self.process.stdout
        while True:
            length = None
            while True:
                line = stream.readline()
                if not line:
                    self.messages.put(None)
                    return
                line = line.strip()
                if not line:
                    break
                name, _, value = line.partition(b":")
                if name.lower() == b"content-length":
                    length = int(value)
            self.messages.put(json.loads(stream.read(length).decode("utf-8")))

    def next(self, timeout=WAIT):
        try:
            message = self.messages.get(timeout=timeout)
        except queue.Empty:
            raise TimeoutError("no message from frog debug") from None
        if message is None:
            raise EOFError("frog debug ended: " + self.stderr.decode("utf-8", "replace")[-400:])
        if message["type"] == "event":
            self.events.append(message)
        return message

    def ask(self, command, arguments=None):
        """The response to a request; the events before it are kept."""
        self.seq += 1
        request = {"seq": self.seq, "type": "request", "command": command}
        if arguments is not None:
            request["arguments"] = arguments
        body = json.dumps(request, ensure_ascii=False).encode("utf-8")
        self.process.stdin.write(b"Content-Length: %d\r\n\r\n" % len(body) + body)
        self.process.stdin.flush()
        while True:
            message = self.next()
            if message["type"] == "response" and message["request_seq"] == self.seq:
                return message

    def until(self, *names, timeout=WAIT):
        """The next event of one of these names, one already received included."""
        end = time.monotonic() + timeout
        while True:
            for index, event in enumerate(self.events):
                if event["event"] in names:
                    del self.events[index]
                    return event
            self.next(max(0.1, end - time.monotonic()))

    def text(self, *categories):
        return "".join(e["body"]["output"] for e in self.events
                       if e["event"] == "output" and (not categories or e["body"]["category"] in categories))

    # What an editor asks at each stop.

    def stack(self):
        return self.ask("stackTrace", {"threadId": 1})["body"]["stackFrames"]

    def place(self):
        top = self.stack()[0]
        return top["name"], top["line"]

    def scope(self, name, frame=0):
        scopes = self.ask("scopes", {"frameId": self.stack()[frame]["id"]})["body"]["scopes"]
        found = [s for s in scopes if s["name"] == name]
        return self.children(found[0]["variablesReference"]) if found else None

    def children(self, reference, **page):
        listed = self.ask("variables", {"variablesReference": reference, **page})["body"]["variables"]
        return {v["name"]: v for v in listed}

    def value(self, expression, **more):
        answer = self.ask("evaluate", {"expression": expression, **more})
        return answer["body"]["result"] if answer["success"] else "! " + answer["message"]

    def go(self, command="continue"):
        """Goes on, then waits for the next stop or the end of the program."""
        assert self.ask(command, {"threadId": 1})["success"]
        return self.until("stopped", "terminated")

    def close(self):
        """Disconnects; the exit code of frog debug, whose input stays open as an editor's does."""
        self.ask("disconnect", {"terminateDebuggee": True})
        return self.process.wait(timeout=WAIT)


class Checks:
    def __init__(self):
        self.passed = 0
        self.count = 0

    def equal(self, name, got, wanted):
        self.count += 1
        if got == wanted:
            self.passed += 1
            print("ok   " + name)
        else:
            print(f"FAIL {name}\n       wanted {wanted!r}\n       got    {got!r}")
        sys.stdout.flush()

    def true(self, name, value, detail=""):
        self.equal(name if value else f"{name} ({detail})", bool(value), True)


def main():
    work, repo, command = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3:]
    check = Checks()
    orders = repo / "Examples/Froglet/debugging/orders.flet"
    lines = orders.read_text("utf-8").split("\n")
    here = {line.rsplit("here: ", 1)[1]: number for number, line in enumerate(lines, 1) if "// here: " in line}

    def program(name, text):
        path = work / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, "utf-8")
        return path

    def start(path, breakpoints=(), filters=("uncaught",), run=True, **launch):
        session = Session(command, str(work))
        session.ask("initialize", {"adapterID": "froglet", "linesStartAt1": True, "columnsStartAt1": True})
        session.launched = session.ask("launch", {"program": str(path), **launch})
        if session.launched["success"]:
            session.until("initialized")
            asked = [b if isinstance(b, dict) else {"line": b} for b in breakpoints]
            session.set = session.ask("setBreakpoints", {"source": {"path": str(path)}, "breakpoints": asked})["body"]["breakpoints"]
            session.ask("setExceptionBreakpoints", {"filters": list(filters)})
            if run:
                session.ask("configurationDone")
        return session

    def group(name, body):
        try:
            body()
        except Exception as error:  # a check that cannot go on is one failure, and the next ones still run
            check.equal(name + ": to its end", f"{type(error).__name__}: {error}", "no error")

    def basics():
        session = Session(command, str(work))
        answer = session.ask("initialize", {"adapterID": "froglet"})
        check.true("initialize: conditions, log points, hovers", all(answer["body"].get(k) for k in (
            "supportsConfigurationDoneRequest", "supportsConditionalBreakpoints", "supportsHitConditionalBreakpoints",
            "supportsLogPoints", "supportsEvaluateForHovers", "supportsExceptionInfoRequest")))
        check.equal("launch: no program", session.ask("launch", {})["success"], False)
        check.true("launch: a missing file is named", "nowhere.flet" in session.ask("launch", {"program": "nowhere.flet"})["message"])
        check.true("launch: another backend is refused", "'web'" in session.ask("launch", {"program": str(orders), "backend": "web"})["message"])
        bad = program("bad.flet", "Int x = \"one\";\n")
        answer = session.ask("launch", {"program": str(bad)})
        check.true("launch: a program that does not compile", "1 error" in answer["message"], answer["message"])
        check.true("launch: its error and place in the console", "bad.flet:1:" in session.text("stderr"), session.text("stderr"))
        check.equal("evaluate: nothing is paused", session.ask("evaluate", {"expression": "1"})["success"], False)
        check.equal("an unknown request is refused", session.ask("gotoTargets")["success"], False)
        check.equal("disconnect ends frog debug", session.close(), 0)

    def walk():
        session = start(orders, [here["add"], here["counter"] - 2, 100000])
        check.equal("breakpoints: an empty line and a comment move to the next statement", [b.get("line") for b in session.set], [here["add"], here["counter"], None])
        check.equal("breakpoints: past the end is refused", [b["verified"] for b in session.set], [True, True, False])
        other = session.ask("setBreakpoints", {"source": {"path": str(work / "other.flet")}, "breakpoints": [{"line": 1}]})
        check.true("breakpoints: a file outside the program", "not part of the program" in other["body"]["breakpoints"][0]["message"])
        stop = session.until("stopped")
        check.equal("stop: breakpoint", stop["body"]["reason"], "breakpoint")
        check.equal("stop: which one", stop["body"]["hitBreakpointIds"], [session.set[1]["id"]])
        frames = session.stack()
        check.equal("stack: names", [f["name"] for f in frames], ["countUp", "anonymous function", "(module)"])
        check.equal("stack: lines", [f["line"] for f in frames], [here["counter"], here["closure"] - 1, here["loop"]])
        check.equal("stack: files", {f["source"]["path"] for f in frames}, {str(orders)})
        local = session.scope("Locals")
        check.equal("locals: a ref shows the value behind it", (local["counter"]["value"], local["step"]["value"]), ("ref → 0", "1"))
        check.equal("locals: of a caller", session.scope("Locals", 1)["text"]["value"], '"2 x frog"')
        module = session.scope("Module", 2)
        check.equal("module: its variables so far", (module["currency"]["value"], module["printed"]["value"]), ('"EUR"', "0"))
        check.equal("evaluate: a ref in an expression", session.value("counter + step * 10"), "10")
        session.ask("setBreakpoints", {"source": {"path": str(orders)}, "breakpoints": [{"line": here["add"]}]})
        session.go()
        check.equal("breakpoints: replaced while paused", session.place(), ("sum", here["add"]))
        check.equal("output: before the stop", session.text("stdout"), "1. 2 x frog EUR\n2. 10 x lily EUR\n3. (Nothing ordered: pond.) EUR\n")
        local = session.scope("Locals")
        check.equal("locals: names and types", {n: v["type"] for n, v in local.items()}, {"orders": "List<Order>", "result": "Float", "order": "Order", "line": "Float"})
        check.equal("locals: a list says how many", (local["orders"].get("indexedVariables"), local["orders"]["variablesReference"] > 0), (3, True))
        items = session.children(local["orders"]["variablesReference"])
        check.equal("children: a list's", sorted(items), ["[0]", "[1]", "[2]"])
        check.equal("children: a page of them", list(session.children(local["orders"]["variablesReference"], start=1, count=1)), ["[1]"])
        fields = session.children(items["[1]"]["variablesReference"])
        check.equal("children: an object's", {n: v["value"] for n, v in fields.items()}, {"name": '"lily"', "price": "3", "count": "10"})
        check.equal("children: how to read one again", session.value(fields["name"]["evaluateName"]), '"lily"')
        for expression, wanted in (("line * 2 + 1", "51"), ("orders[1].price", "3"), ("orders[-1].name", '"pond"'), ("orders.length > 2 && order.count == 2", "true"),
                                   ('"${order.name}!"', '"frog!"'), ("stock[\"frog\"] % 3", "1"), ("order == orders[0]", "true"), ("order.name[0]", '"f"'),
                                   ("orders[7]", "! Index 7 is outside the list (length 3)."), ("nothing", "! 'nothing' does not exist at this point of the program."),
                                   ("stock[\"rose\"] ?? 5", "! The map has no key \"rose\"."), ("1 / 0", "! Division by zero."), ("order.weight", "! 'Order' has no field 'weight'.")):
            check.equal("evaluate: " + expression, session.value(expression), wanted)
        check.true("evaluate: a call is refused", "Calls are not allowed" in session.value("order.total()"))
        check.true("evaluate: a change is refused", "Assignments are not allowed" in session.value("result = 5"))
        check.true("evaluate: not an expression", "not a valid" in session.value("1 +"))
        answer = session.ask("evaluate", {"expr": "order", "id": "e7"})["body"]
        check.equal("evaluate: the console's form", (answer["id"], answer["ok"], answer["type"]), ("e7", True, "Order"))
        answer = session.ask("evaluate", {"expression": "1 +\n  missing"})["body"]["error"]
        check.equal("evaluate: where it fails", (answer["line"], answer["column"]), (2, 3))
        old = local["orders"]["variablesReference"]
        session.go("next")
        check.equal("step over: the next line of the loop", session.place(), ("sum", here["call"] - 1))
        check.equal("a value of an earlier stop is refused", session.ask("variables", {"variablesReference": old})["success"], False)
        session.go("next")
        check.equal("step over: into the body", session.place(), ("sum", here["call"]))
        session.go("stepIn")
        check.equal("step in", session.place(), ("Order.total", here["total"]))
        check.equal("this", session.value("this.name"), '"lily"')
        session.go("stepOut")
        check.equal("step out", session.place()[0], "sum")
        session.go("next")
        session.ask("setBreakpoints", {"source": {"path": str(orders)}, "breakpoints": []})
        end = session.go()
        check.equal("the end", end["event"], "terminated")
        check.equal("exit code", session.until("exited")["body"]["exitCode"], 0)
        check.true("output: to the end", session.text("stdout").endswith("Total: 55, 4 in stock\n"), session.text("stdout"))
        check.equal("disconnect after the end", session.close(), 0)

    def special():
        session = start(orders, [
            {"line": here["call"], "condition": "order.count > 5 && order.price < 100.0"},
            {"line": here["total"], "condition": "this.count >"},
            {"line": here["add"], "condition": "line > missing"},
            {"line": here["loop"], "hitCondition": "== 2"},
            {"line": here["closure"], "logMessage": "said {text} {printed + 1} times {nope}"},
            {"line": here["return"], "hitCondition": "often"}])
        check.equal("conditions: which are accepted", [b["verified"] for b in session.set], [True, False, True, True, True, False])
        check.true("conditions: an unreadable one says why", "is invalid" in session.set[1]["message"], session.set[1])
        check.true("conditions: also in the console", "orders.flet:%d" % here["total"] in session.text("important"), session.text())
        session.until("stopped")
        check.equal("hit condition", (session.place()[1], session.value("order.name")), (here["loop"], '"lily"'))
        session.go()
        check.equal("condition", (session.place()[1], session.value("order.name")), (here["call"], '"lily"'))
        check.true("log point: text, expressions, and what fails", "said 2 x frog 2 times <'nope'" in session.text("console"), session.text("console"))
        changed = [e["body"]["breakpoint"] for e in session.events if e["event"] == "breakpoint"]
        check.equal("condition that fails: told once, unverified", [(b["id"], b["verified"]) for b in changed], [(session.set[2]["id"], False)])
        check.true("condition that fails: why", "missing" in changed[0]["message"] and "missing" in session.text("important"), changed)
        check.equal("then to the end", session.go()["event"], "terminated")
        session.close()

    def failures():
        failing = program("failing.flet", 'fun half(value: Int): Int {\n    return 10 / value;\n}\n\ntry {\n    half(0);\n} catch (error: Error) {\n    print("caught");\n}\nprint(half(2));\nprint(half(0));\n')
        session = start(failing)
        stop = session.until("stopped")
        check.equal("uncaught error: stops where it happens", (stop["body"]["reason"], session.place()), ("exception", ("half", 2)))
        info = session.ask("exceptionInfo", {"threadId": 1})["body"]
        check.true("uncaught error: what it is", info["exceptionId"] in stop["body"]["description"] and "failing.flet:11" in info["details"]["stackTrace"], info)
        check.equal("uncaught error: the variables are there", session.value("value"), "0")
        check.equal("uncaught error: ends the program", session.go()["event"], "terminated")
        check.equal("uncaught error: exit code", session.until("exited")["body"]["exitCode"], 2)
        check.true("uncaught error: printed with its place", "failing.flet:2:" in session.text("stderr"), session.text("stderr"))
        check.equal("the error output is the editor's", session.stderr, b"")
        session.close()
        session = start(failing, filters=["all"])
        session.until("stopped")
        check.equal("all errors: a caught one stops too", session.stack()[1]["line"], 6)
        session.go()
        check.equal("all errors: then the uncaught one", session.stack()[1]["line"], 11)
        session.close()
        session = start(failing, filters=[])
        check.equal("no filter: no stop", session.until("stopped", "terminated")["event"], "terminated")
        session.close()

    def running():
        endless = program("endless.flet", "var turns = 0;\nfun turn() {\n    turns += 1;\n}\nwhile (true) {\n    turn();\n}\n")
        session = start(endless)
        time.sleep(0.5)
        check.equal("while it runs: no stack", session.ask("stackTrace", {"threadId": 1})["success"], False)
        session.ask("pause", {"threadId": 1})
        check.equal("pause", session.until("stopped")["body"]["reason"], "pause")
        check.true("pause: it was running", int(session.value("turns")) > 1000, session.value("turns"))
        session.ask("continue", {"threadId": 1})
        session.ask("setBreakpoints", {"source": {"path": str(endless)}, "breakpoints": [{"line": 3}]})
        check.equal("a breakpoint set while it runs", session.until("stopped")["body"]["reason"], "breakpoint")
        session.ask("setBreakpoints", {"source": {"path": str(endless)}, "breakpoints": []})
        session.ask("continue", {"threadId": 1})
        began = time.monotonic()
        check.equal("disconnect: ends an endless program", session.close(), 0)
        check.true("disconnect: at once", time.monotonic() - began < 5, time.monotonic() - began)
        session = start(endless)
        session.process.stdin.close()
        check.equal("an editor that goes away ends it too", session.process.wait(timeout=20), 0)
        waiting = program("waiting.flet", 'async fun later() {\n    await sleep(20s);\n    print("late");\n}\nlater();\nprint("waiting");\n')
        session = start(waiting)
        session.until("output")
        time.sleep(0.5)
        began = time.monotonic()
        check.equal("disconnect: during a sleep", session.close(), 0)
        check.true("disconnect: during a sleep, at once", time.monotonic() - began < 5, time.monotonic() - began)

    def system():
        program("shop/project.pad", 'project shop {\n    version = "0.1.0"\n    include std\n    startup { file = "main.flet", function = open }\n    capability fs "."\n    capability process "Starts echo and cat"\n}\n')
        program("shop/prices.txt", "12")
        program("shop/lib/tax.flet", "export fun withTax(price: Int): Int {\n    return price * 2;\n}\n")
        shop = program("shop/main.flet", 'import lib.tax.{withTax};\ninclude std.fs as fs;\ninclude std.cli as cli;\ninclude std.process as process;\n\nprint("args ${cli.args().join("+")}");\ncli.eprint("to the errors");\n'
                       'print(process.output("echo", ["from", "echo"]).trim());\nprocess.run("cat");\nprint("line ${cli.readLine() ?? "none"}");\n\nfun open(): Int {\n    String price = fs.readText("prices.txt");\n    print("price ${price} ${withTax(12)}");\n    return 7;\n}\n')
        session = Session(command, str(work))
        session.ask("initialize", {"linesStartAt1": False, "columnsStartAt1": False})
        session.launched = session.ask("launch", {"program": str(shop.parent), "cwd": str(shop.parent), "args": ["a", "b"], "stopOnEntry": True})
        check.true("project: launched", session.launched["success"], session.launched.get("message"))
        set_in_lib = session.ask("setBreakpoints", {"source": {"path": str(shop.parent / "lib/tax.flet")}, "breakpoints": [{"line": 1}]})["body"]["breakpoints"]
        session.ask("configurationDone")
        check.equal("stop on entry", session.until("stopped")["body"]["reason"], "entry")
        check.equal("lines counted from 0 when asked", (session.place()[1], set_in_lib[0]["line"]), (5, 1))
        session.go()
        frames = session.stack()
        check.equal("project: a breakpoint in a module, from the startup function", [f["name"] for f in frames], ["withTax", "open"])
        check.equal("project: the module's file", frames[0]["source"]["name"], "tax.flet")
        check.equal("project: to its end", session.go()["event"], "terminated")
        check.equal("project: the startup function's result is the exit code", session.until("exited")["body"]["exitCode"], 7)
        check.equal("system: arguments, a program's output, files; an empty input", session.text("stdout"), "args a+b\nfrom echo\nline none\nprice 12 24\n")
        check.equal("system: the error output", session.text("stderr"), "to the errors\n")
        session.close()
        manifest = 'project events {\n    version = "0.1.0"\n    include std\n    startup { file = "main.flet", event = opened }\n}\n'
        program("event/project.pad", manifest.replace("project events", "project event"))
        told = program("event/main.flet", 'event opened();\nprint("top");\non opened() {\n    print("first");\n}\non opened() {\n    print("second");\n}\n')
        # A keyword as a project name rejects launch; no program will send an exited event.
        session = start(told.parent, run=False)
        check.true("startup event: keyword project name rejected",
                   not session.launched["success"] and "FLET1513" in session.text("stderr"), session.text())
        session.close()
        program("event/project.pad", manifest)
        for launched, printed, name in ((told.parent, "top\nfirst\nsecond\n", "project event (main.flet, then event opened)"), (told, "top\n", "main.flet")):
            session = start(launched)
            if not session.launched["success"]:
                check.true(f"startup event: {name} launches", False, session.text())
                session.close()
                continue
            session.until("exited")
            check.equal(f"startup event: {name}", session.text("stdout"), printed)
            check.true(f"startup event: {name}, said", f"Froglet: {name} runs" in session.text("console"), session.text("console"))
            session.close()
        text = program("text.flet", 'String word = "frog";\nprint(word[0] + word[3]);\nfun maker(): fun(Int): Int {\n    return fun(n) { return n + 1; };\n}\nvar add = maker();\nprint(add(1));\n')
        session = start(text, [2])
        if session.launched["success"]:
            session.until("stopped", "terminated")
            session.go()
            check.equal("what frog run accepts: a character by index, a lambda without types", session.text("stdout"), "fg\n2\n")
        else:
            check.true("what frog run accepts", False, session.text())
        session.close()

    for name, body in (("basics", basics), ("walk", walk), ("special", special), ("failures", failures), ("running", running), ("system", system)):
        group(name, body)
    print(f"{check.passed} of {check.count} checks pass")
    return 0 if check.passed == check.count else 1


if __name__ == "__main__":
    sys.exit(main())
