#!/usr/bin/env python3
"""A Language Server Protocol client for the tests of `frog lsp` (Tools/FrogCliSelfHost/src/Cli/Lsp.flet).

It starts a server, frames JSON-RPC messages with Content-Length headers over the server's standard input and output,
answers the server's own requests (workspace/configuration) and keeps every notification. Standard library only.

    lsp_client.py checks <frog> <repo> <work>          what tests/Lsp.sh runs: one ok/FAIL line per check
    lsp_client.py memory <frog> <repo> <work> [edits]  what tests/LspMemory.sh runs: memory over hundreds of edits
    lsp_client.py parity <frog> <repo> <work> <server command...> --files <file...>
                                                      the same requests to another server (the C# one), compared
"""
import json
import os
import pathlib
import subprocess
import sys
import threading
import time


class Client:
    """One server process and the messages it sent."""

    def __init__(self, command, cwd, env, configuration=None):
        self.process = subprocess.Popen(command, cwd=cwd, env=env, stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        self.configuration = configuration if configuration is not None else {"lsp": {}}
        self.responses = {}
        self.notifications = []
        self.server_requests = []
        self.stderr = []
        self.next_id = 1
        self.changed = threading.Condition()
        self.ended = False
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=self._drain_stderr, daemon=True).start()

    def _drain_stderr(self):
        for line in self.process.stderr:
            self.stderr.append(line.decode("utf-8", "replace").rstrip())

    def _read_exact(self, count):
        data = b""
        while len(data) < count:
            chunk = self.process.stdout.read(count - len(data))
            if not chunk:
                return None
            data += chunk
        return data

    def _read(self):
        stream = self.process.stdout
        while True:
            length = None
            while True:
                line = stream.readline()
                if not line:
                    self._end()
                    return
                line = line.rstrip(b"\r\n")
                if not line:
                    if length is not None:
                        break
                    continue
                name, _, value = line.decode("ascii", "replace").partition(":")
                if name.strip().lower() == "content-length":
                    length = int(value.strip())
            body = self._read_exact(length)
            if body is None:
                self._end()
                return
            message = json.loads(body.decode("utf-8"))
            message["_bytes"] = length
            if "method" in message and "id" in message:
                self.server_requests.append(message)
                result = [self.configuration] if message["method"] == "workspace/configuration" else None
                self.send({"jsonrpc": "2.0", "id": message["id"], "result": result})
                continue
            with self.changed:
                if "id" in message:
                    self.responses[message["id"]] = message
                else:
                    message["_at"] = time.perf_counter()
                    self.notifications.append(message)
                self.changed.notify_all()

    def _end(self):
        with self.changed:
            self.ended = True
            self.changed.notify_all()

    def send(self, message):
        body = json.dumps(message, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        try:
            self.process.stdin.write(b"Content-Length: " + str(len(body)).encode("ascii") + b"\r\n\r\n" + body)
            self.process.stdin.flush()
        except OSError:
            pass

    def request(self, method, params=None, timeout=120):
        """The response to a request: the whole message, with "result" or "error"."""
        ident = self.next_id
        self.next_id += 1
        message = {"jsonrpc": "2.0", "id": ident, "method": method}
        if params is not None:
            message["params"] = params
        self.send(message)
        deadline = time.monotonic() + timeout
        with self.changed:
            while ident not in self.responses:
                left = deadline - time.monotonic()
                if left <= 0 or self.ended:
                    return {"error": {"code": 0, "message": "no answer to " + method}}
                self.changed.wait(left)
            return self.responses.pop(ident)

    def notify(self, method, params):
        self.send({"jsonrpc": "2.0", "method": method, "params": params})

    def mark(self):
        with self.changed:
            return len(self.notifications)

    def wait(self, predicate, since, timeout=120):
        """The first notification from index `since` on that satisfies `predicate`, or None."""
        deadline = time.monotonic() + timeout
        with self.changed:
            while True:
                for message in self.notifications[since:]:
                    if predicate(message):
                        return message
                left = deadline - time.monotonic()
                if left <= 0 or self.ended:
                    return None
                self.changed.wait(left)

    def diagnostics(self, uri, since, timeout=120):
        message = self.wait(lambda m: m.get("method") == "textDocument/publishDiagnostics"
                            and same_uri(m["params"]["uri"], uri), since, timeout)
        return None if message is None else message["params"]["diagnostics"]

    def stop(self, timeout=30):
        """shutdown then exit; the exit code (None when the process had to be killed)."""
        self.request("shutdown", timeout=timeout)
        self.notify("exit", None)
        try:
            return self.process.wait(timeout)
        except subprocess.TimeoutExpired:
            self.process.kill()
            return None


def uri_of(path):
    return pathlib.Path(path).resolve().as_uri()


def same_uri(left, right):
    """Whether two file URIs name one file: a server may write the drive in lower case or escape its colon."""
    from urllib.parse import unquote
    return unquote(left).lower() == unquote(right).lower()


def utf16_position(text, index):
    """The protocol position (line, UTF-16 character) of a Python string index."""
    line = text.count("\n", 0, index)
    start = text.rfind("\n", 0, index) + 1
    return {"line": line, "character": len(text[start:index].encode("utf-16-le")) // 2}


def position_of(text, needle, occurrence=0, delta=0):
    index = -1
    for _ in range(occurrence + 1):
        index = text.index(needle, index + 1)
    return utf16_position(text, index + delta)


def read_text(path):
    with open(path, encoding="utf-8", newline="") as handle:
        return handle.read()


def server_env(work):
    env = dict(os.environ)
    home = os.path.join(work, "home")
    os.makedirs(home, exist_ok=True)
    env["HOME"] = home
    env["USERPROFILE"] = home
    return env


def initialize(client, root_uri):
    return client.request("initialize", {
        "processId": os.getpid(),
        "rootUri": root_uri,
        "capabilities": {"workspace": {"configuration": True},
                         "textDocument": {"publishDiagnostics": {"versionSupport": True}}},
    })


class Checks:
    def __init__(self):
        self.passed = 0
        self.total = 0

    def check(self, name, condition, detail=""):
        self.total += 1
        if condition:
            self.passed += 1
            print("ok   " + name, flush=True)
        else:
            print("FAIL " + name + (": " + str(detail)[:600] if detail != "" else ""), flush=True)
        return condition


NAV = """class Point {
    var x: Int = 0;
    var y: Int = 0;
    init(x: Int, y: Int) {
        this.x = x;
        this.y = y;
    }
    fun length(): Int {
        return this.x + this.y;
    }
}

fun total(a: Int, b: Int): Int {
    return a + b;
}

Point p = Point(1, 2);
var sum = total(p.x, 3);
print(sum);
print(p.length());
print("😀 frog", sum);
"""


def run_checks(frog, repo, work):
    c = Checks()
    examples = os.path.join(repo, "Examples", "Froglet")
    html = os.path.join(examples, "include_html")
    css = os.path.join(examples, "include_css")
    watched = [os.path.join(html, n) for n in os.listdir(html)] + [os.path.join(css, n) for n in os.listdir(css)]
    before = {p: pathlib.Path(p).read_bytes() for p in watched}
    cases = os.path.join(work, "cases")
    os.makedirs(cases, exist_ok=True)

    client = Client([frog, "lsp"], work, server_env(work))
    early = client.request("textDocument/hover", {"textDocument": {"uri": "file:///x.flet"}, "position": {"line": 0, "character": 0}})
    c.check("a request before initialize is refused (-32002)", early.get("error", {}).get("code") == -32002, early)
    init = initialize(client, uri_of(repo))
    caps = init.get("result", {}).get("capabilities", {})
    c.check("initialize: serverInfo names frog", init.get("result", {}).get("serverInfo", {}).get("name") == "frog", init)
    wanted = ["textDocumentSync", "hoverProvider", "definitionProvider", "typeDefinitionProvider", "referencesProvider",
              "documentSymbolProvider", "foldingRangeProvider", "semanticTokensProvider", "completionProvider",
              "signatureHelpProvider", "renameProvider", "codeActionProvider"]
    c.check("initialize: every capability announced", all(k in caps for k in wanted), sorted(caps))
    c.check("initialize: incremental sync, UTF-16 positions", caps.get("textDocumentSync", {}).get("change") == 2
            and caps.get("positionEncoding") == "utf-16", caps.get("textDocumentSync"))
    client.notify("initialized", {})
    unknown = client.request("frog/unknown", {})
    c.check("an unknown method is answered -32601", unknown.get("error", {}).get("code") == -32601, unknown)
    c.check("initialized: the server asks for the \"froglet\" settings (workspace/configuration)",
            any(r["method"] == "workspace/configuration" for r in client.server_requests), client.server_requests)

    def open_file(path, language="froglet", text=None, version=1):
        uri = uri_of(path)
        since = client.mark()
        client.notify("textDocument/didOpen", {"textDocument": {
            "uri": uri, "languageId": language, "version": version, "text": read_text(path) if text is None else text}})
        return uri, since

    # ---- diagnostics: frog check --no-fix's ----
    main_uri, since = open_file(os.path.join(html, "main.flet"))
    d = client.diagnostics(main_uri, since)
    c.check("include_html/main.flet: no diagnostic", d == [], d)
    good_uri, since = open_file(os.path.join(css, "good.fletx"))
    d = client.diagnostics(good_uri, since)
    c.check("include_css/good.fletx: no diagnostic", d == [], d)
    wrong_path = os.path.join(html, "wrong.flet")
    wrong_text = read_text(wrong_path)
    wrong_uri, since = open_file(wrong_path, version=7)
    message = client.wait(lambda m: m.get("method") == "textDocument/publishDiagnostics"
                          and m["params"]["uri"] == wrong_uri, since)
    d = [] if message is None else message["params"]["diagnostics"]
    first = d[0] if d else {}
    c.check("include_html/wrong.flet: FLET1771 at page.mroe (5:6)", len(d) == 1 and first.get("code") == "FLET1771"
            and first["range"]["start"] == {"line": 4, "character": 5} and "mroe" in first.get("message", ""), d)
    c.check("include_html/wrong.flet: published with the document's version", message is not None
            and message["params"].get("version") == 7, message)
    c.check("include_html/wrong.flet: the repair travels in data (write, certain)",
            "page.more" in (first.get("data") or {}).get("write", ""), first)
    wrongx_uri, since = open_file(os.path.join(css, "wrong.fletx"))
    d = client.diagnostics(wrongx_uri, since)
    got = sorted((x.get("code"), x["range"]["start"]["line"], x["range"]["start"]["character"]) for x in d or [])
    c.check("include_css/wrong.fletx: FLET1343 5:28, FLET1344 6:32, FLET1345 7:48",
            got == [("FLET1343", 4, 27), ("FLET1344", 5, 31), ("FLET1345", 6, 47)], d)

    actions = client.request("textDocument/codeAction", {"textDocument": {"uri": wrong_uri},
                                                        "range": first.get("range"), "context": {"diagnostics": d and [first]}})
    edits = [e for a in actions.get("result") or [] for e in a.get("edit", {}).get("changes", {}).get(wrong_uri, [])]
    titles = [a.get("title", "") for a in actions.get("result") or []]
    c.check("codeAction: frog fix's repair of FLET1771 (page.more), proposed, not certain",
            any("page.more" in e["newText"] for e in edits) and any(t.endswith("(to check)") for t in titles), actions)

    # Incremental edits, in memory only.
    start = position_of(wrong_text, "page.mroe", delta=5)
    end = position_of(wrong_text, "page.mroe", delta=9)
    since = client.mark()
    timed = time.perf_counter()
    client.notify("textDocument/didChange", {"textDocument": {"uri": wrong_uri, "version": 8},
                                             "contentChanges": [{"range": {"start": start, "end": end}, "text": "more"}]})
    d = client.diagnostics(wrong_uri, since)
    c.check("didChange (a range): mroe -> more clears the diagnostic", d == [], d)
    since = client.mark()
    client.notify("textDocument/didChange", {"textDocument": {"uri": wrong_uri, "version": 9},
                                             "contentChanges": [{"text": wrong_text}]})
    d = client.diagnostics(wrong_uri, since)
    c.check("didChange (the whole text): FLET1771 back", d is not None and len(d) == 1 and d[0]["code"] == "FLET1771", d)

    # An included page the editor holds open: its unsaved text is what the Froglet files are checked against.
    counter = os.path.join(html, "counter.html")
    page = read_text(counter)
    since = client.mark()
    open_file(counter, language="html", text=page.replace('id="more"', 'id="moar"'))
    d = client.diagnostics(main_uri, since)
    c.check("an open, unsaved counter.html without id more: main.flet gets FLET1771",
            d is not None and any(x["code"] == "FLET1771" for x in d), d)
    since = client.mark()
    client.notify("textDocument/didClose", {"textDocument": {"uri": uri_of(counter)}})
    d = client.diagnostics(main_uri, since)
    c.check("counter.html closed: main.flet is clean again (the file on disk)", d == [], d)

    # Speed: a small file, edited.
    main_text = read_text(os.path.join(html, "main.flet"))
    times = []
    for i in range(6):
        since = client.mark()
        began = time.perf_counter()
        client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 10 + i},
                                                 "contentChanges": [{"text": main_text + "\n" * (i % 2)}]})
        client.diagnostics(main_uri, since)
        times.append((time.perf_counter() - began) * 1000)
    times.sort()
    print("     main.flet, edit to diagnostics: median %.0f ms, best %.0f ms, worst %.0f ms" % (times[3], times[0], times[-1]), flush=True)
    c.check("main.flet: diagnostics within 2 s of an edit", times[3] < 2000, times)

    since = client.mark()
    client.notify("textDocument/didClose", {"textDocument": {"uri": wrong_uri}})
    d = client.diagnostics(wrong_uri, since)
    c.check("didClose: its diagnostics are cleared", d == [], d)

    # ---- navigation and editing ----
    nav_path = os.path.join(cases, "nav.flet")
    with open(nav_path, "w", encoding="utf-8", newline="") as handle:
        handle.write(NAV)
    nav_uri, since = open_file(nav_path)
    d = client.diagnostics(nav_uri, since)
    c.check("nav.flet: no diagnostic", d == [], d)
    times = []
    for i in range(6):
        since = client.mark()
        began = time.perf_counter()
        client.notify("textDocument/didChange", {"textDocument": {"uri": nav_uri, "version": 100 + i},
                                                 "contentChanges": [{"text": NAV + "\n" * (i % 2)}]})
        client.diagnostics(nav_uri, since)
        times.append((time.perf_counter() - began) * 1000)
    times.sort()
    print("     nav.flet (no include), edit to diagnostics: median %.0f ms, best %.0f ms, worst %.0f ms" %
          (times[3], times[0], times[-1]), flush=True)
    c.check("nav.flet: diagnostics within 500 ms of an edit", times[3] < 500, times)
    doc = {"uri": nav_uri}

    def at(needle, occurrence=0, delta=0):
        return {"textDocument": doc, "position": position_of(NAV, needle, occurrence, delta)}

    h = client.request("textDocument/hover", at("total(p.x", delta=1)).get("result") or {}
    value = h.get("contents", {}).get("value", "")
    c.check("hover on a call: the function's signature", "```froglet" in value and "total(a: Int, b: Int): Int" in value, h)
    h = client.request("textDocument/hover", at("print(sum)", delta=7)).get("result") or {}
    c.check("hover on a variable: var sum", "sum" in h.get("contents", {}).get("value", ""), h)
    h = client.request("textDocument/hover", at("x: Int", delta=3)).get("result") or {}
    c.check("hover on a built-in type: Int, std", "Int" in h.get("contents", {}).get("value", "")
            and "*std*" in h.get("contents", {}).get("value", ""), h)
    h = client.request("textDocument/hover", at('frog", sum', delta=7)).get("result") or {}
    c.check("hover after an emoji: the range is in UTF-16", h.get("range", {}).get("start") ==
            position_of(NAV, 'frog", sum', delta=7), h)
    r = client.request("textDocument/definition", at("total(p.x", delta=1)).get("result") or []
    c.check("definition: the function's name", len(r) == 1 and r[0]["range"]["start"] == position_of(NAV, "total"), r)
    r = client.request("textDocument/typeDefinition", at("p.length", delta=0)).get("result") or []
    c.check("typeDefinition: the class of a variable", len(r) == 1 and r[0]["range"]["start"] == position_of(NAV, "Point"), r)
    r = client.request("textDocument/references", {**at("total(p.x"), "context": {"includeDeclaration": True}}).get("result") or []
    c.check("references: the declaration and the call", len(r) == 2, r)
    r = client.request("textDocument/documentSymbol", {"textDocument": doc}).get("result") or []
    names = [s["name"] for s in r]
    point = next((s for s in r if s["name"] == "Point"), {})
    c.check("documentSymbol: Point (x, y, init, length), total, p, sum",
            all(n in names for n in ["Point", "total", "p", "sum"]) and
            {"x", "y", "length"} <= {s["name"] for s in point.get("children", [])}, r)
    r = client.request("textDocument/foldingRange", {"textDocument": doc}).get("result") or []
    c.check("foldingRange: the class body", any(f["startLine"] == 0 for f in r), r)
    r = client.request("textDocument/semanticTokens/full", {"textDocument": doc}).get("result") or {}
    data = r.get("data", [])
    c.check("semanticTokens/full: tokens, five numbers each", len(data) > 50 and len(data) % 5 == 0, len(data))
    r = client.request("textDocument/semanticTokens/full", {"textDocument": {"uri": good_uri}})
    data = (r.get("result") or {}).get("data", [])
    c.check("semanticTokens/full of a .fletx file (its markup left out)", len(data) > 20 and len(data) % 5 == 0, r)
    r = client.request("textDocument/completion", at("print(sum)", delta=7)).get("result") or {}
    labels = {i["label"] for i in r.get("items", [])}
    c.check("completion inside a call: names in scope and the library, no statement keyword (var)", {"sum", "total", "p", "print"} <= labels and "var" not in labels,
            sorted(labels)[:40])
    r = client.request("textDocument/signatureHelp", at("total(p.x, 3", delta=11)).get("result") or {}
    sig = (r.get("signatures") or [{}])[0]
    c.check("signatureHelp: total's parameters, the second active", "a: Int" in sig.get("label", "")
            and r.get("activeParameter") == 1, r)
    r = client.request("textDocument/prepareRename", at("total(p.x")).get("result") or {}
    c.check("prepareRename: the name and its range", r.get("placeholder") == "total", r)
    r = client.request("textDocument/rename", {**at("total(p.x"), "newName": "add"}).get("result") or {}
    edits = r.get("changes", {}).get(nav_uri, [])
    c.check("rename: the declaration and the call", len(edits) == 2 and all(e["newText"] == "add" for e in edits), r)
    r = client.request("textDocument/rename", {**at("total(p.x"), "newName": "class"})
    c.check("rename to a keyword is refused", "error" in r, r)
    r = client.request("textDocument/rename", {**at("print(sum)"), "newName": "show"})
    c.check("rename of a library function is refused", "error" in r, r)

    # Member completion on an unfinished line.
    since = client.mark()
    client.notify("textDocument/didChange", {"textDocument": {"uri": nav_uri, "version": 2},
                                             "contentChanges": [{"text": NAV + "p.\n"}]})
    client.diagnostics(nav_uri, since)
    lines = (NAV + "p.\n").split("\n")
    r = client.request("textDocument/completion", {"textDocument": doc, "position": {"line": len(lines) - 2, "character": 2}}).get("result") or {}
    labels = {i["label"] for i in r.get("items", [])}
    c.check("completion after a dot: the class's members", {"x", "y", "length"} <= labels, sorted(labels))

    # ---- completion everywhere: after a dot through an included page, and Ctrl+Space (no trigger character) ----
    def complete_in(uri, text, line, character, trigger=None):
        since = client.mark()
        client.notify("textDocument/didChange", {"textDocument": {"uri": uri, "version": client.mark() + 1000},
                                                 "contentChanges": [{"text": text}]})
        context = {"triggerKind": 2, "triggerCharacter": trigger} if trigger else {"triggerKind": 1}
        began = time.perf_counter()
        r = client.request("textDocument/completion", {"textDocument": {"uri": uri}, "position": {"line": line, "character": character},
                                                       "context": context}).get("result") or {}
        took = (time.perf_counter() - began) * 1000
        return {i["label"] for i in r.get("items", [])}, r.get("items", []), took

    main_lines = main_text.split("\n")
    line_at = next(i for i, l in enumerate(main_lines) if l.startswith("var count")) + 2
    def main_with(extra):
        copy = list(main_lines)
        copy.insert(line_at, extra)
        return "\n".join(copy)
    completion_times = []
    labels, items, took = complete_in(main_uri, main_with("page."), line_at, 5, ".")
    completion_times.append(took)
    c.check("completion after page. (an included page): its ids, more and line", {"more", "line"} <= labels, sorted(labels))
    more = next((i for i in items if i["label"] == "more"), {})
    c.check("completion after page.: more is the HtmlButton <button id=\"more\">", more.get("detail") == "HtmlButton"
            and 'id=\\"more\\"' in json.dumps(more.get("documentation", "")), more)
    labels, items, took = complete_in(main_uri, main_with("page.more."), line_at, 10, ".")
    completion_times.append(took)
    c.check("completion after page.more.: the element's methods", {"onClick", "setText", "text", "disabled", "addClass"} <= labels,
            sorted(labels))
    labels, items, took = complete_in(main_uri, main_with(""), line_at, 0)
    completion_times.append(took)
    snippet = next((i for i in items if i["label"] == "for" and i.get("kind") == 15), {})
    c.check("Ctrl+Space on an empty line: globals, the include's alias, the library, keywords and snippets",
            {"count", "page", "print", "var", "fun", "if"} <= labels and snippet.get("insertTextFormat") == 2, sorted(labels)[:60])
    labels, items, took = complete_in(main_uri, main_with("var n = co"), line_at, 10)
    completion_times.append(took)
    c.check("Ctrl+Space inside an expression: the names (count), no statement snippet",
            "count" in labels and not any(i.get("kind") == 15 for i in items), sorted(labels)[:60])
    labels, items, took = complete_in(main_uri, main_with("// a comment page"), line_at, 17)
    c.check("Ctrl+Space in a comment: nothing", labels == set(), sorted(labels))
    labels, items, took = complete_in(main_uri, main_with("print(\"text pa"), line_at, 14)
    c.check("Ctrl+Space in a string: nothing", labels == set(), sorted(labels))
    labels, items, took = complete_in(main_uri, main_with("include std."), line_at, 12, ".")
    c.check("completion after include std.: the rest of the library's module names (cli)", "cli" in labels and "count" not in labels, sorted(labels))
    labels, items, took = complete_in(main_uri, main_with("var q: "), line_at, 7)
    c.check("Ctrl+Space where a type goes (var q: ): the types, not the values", {"Int", "String", "Element"} <= labels
            and "count" not in labels, sorted(labels)[:60])
    labels, items, took = complete_in(main_uri, main_with('include "'), line_at, 9, '"')
    c.check('completion in include "…": the files an include can name', {"counter.html", "counter.css", "badge.html"} <= labels,
            sorted(labels))
    completion_times.sort()
    print("     completion in main.flet: median %.0f ms, worst %.0f ms" % (completion_times[len(completion_times) // 2],
          completion_times[-1]), flush=True)
    c.check("completion answers within 300 ms (the target is 30 ms on a quiet machine)", completion_times[-1] < 300,
            completion_times)
    since = client.mark()
    client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 40},
                                             "contentChanges": [{"text": main_text}]})
    client.diagnostics(main_uri, since)
    on_more = position_of(main_text, "page.more.onClick", delta=6)
    h = client.request("textDocument/hover", {"textDocument": {"uri": main_uri}, "position": on_more}).get("result") or {}
    value = h.get("contents", {}).get("value", "")
    c.check("hover on page.more: the element, HtmlButton, <button id=\"more\">", "HtmlButton" in value and 'id="more"' in value, h)
    r = client.request("textDocument/definition", {"textDocument": {"uri": main_uri}, "position": on_more}).get("result") or []
    target = r[0] if r else {}
    c.check("definition of page.more: the id in counter.html", same_uri(target.get("uri", ""), uri_of(counter))
            and target.get("range", {}).get("start") == position_of(page, 'id="more"', delta=4), r)
    r = client.request("textDocument/definition", {"textDocument": {"uri": main_uri},
                                                   "position": position_of(main_text, "page.more.onClick")}).get("result") or []
    c.check("definition of the alias page: counter.html", len(r) == 1 and same_uri(r[0].get("uri", ""), uri_of(counter)), r)

    # ---- a burst of edits: applied at once, one check; shutdown answered between checks ----
    before_burst = client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}
    since = client.mark()
    for i in range(20):
        client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 60 + i},
                                                 "contentChanges": [{"text": main_text + "\n" * (i % 3)}]})
    client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 80},
                                             "contentChanges": [{"text": main_text}]})
    d = client.diagnostics(main_uri, since)
    after_burst = client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}
    burst_runs = after_burst.get("runs", 0) - before_burst.get("runs", 0)
    c.check("21 edits in a burst: diagnostics of the last text, at most 3 checks", d == [] and 1 <= burst_runs <= 3,
            (burst_runs, d))

    # Auto-import: a name another file of the folder exports.
    proj = os.path.join(cases, "proj")
    os.makedirs(proj, exist_ok=True)
    with open(os.path.join(proj, "util.flet"), "w", encoding="utf-8", newline="") as handle:
        handle.write("export fun helper(): Int {\n    return 1;\n}\n")
    user_text = "print(helper());\n"
    user_path = os.path.join(proj, "user.flet")
    with open(user_path, "w", encoding="utf-8", newline="") as handle:
        handle.write(user_text)
    user_uri, since = open_file(user_path)
    d = client.diagnostics(user_uri, since) or []
    r = client.request("textDocument/codeAction", {"textDocument": {"uri": user_uri}, "range": d[0]["range"] if d else
                                                  {"start": {"line": 0, "character": 6}, "end": {"line": 0, "character": 12}},
                                                  "context": {"diagnostics": d}}).get("result") or []
    titles = [a.get("title") for a in r]
    texts = [e["newText"] for a in r for e in a.get("edit", {}).get("changes", {}).get(user_uri, [])]
    c.check("codeAction: import a name another file exports", "Import 'util.helper'" in titles and
            any("import util.{helper};" in t for t in texts), {"diagnostics": d, "actions": r})

    # ---- Froglet's own requests ----
    r = client.request("froglet/introspect/document", {"uri": nav_uri, "line": 18, "character": 4}).get("result") or {}
    c.check("froglet/introspect/document: the text held and a position's round trip", r.get("open") is True
            and r.get("content") == NAV + "p.\n" and r.get("roundTripLine") == 18 and r.get("roundTripCharacter") == 4, r)
    r = client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}
    print("     main.flet analyses: %s" % json.dumps(r), flush=True)
    c.check("froglet/introspect/analysis: the checks of main.flet counted", r.get("runs", 0) >= 7, r)
    since = client.mark()
    client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 50},
                                             "contentChanges": [{"text": main_text}]})
    client.diagnostics(main_uri, since)
    checked = client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}
    client.notify("textDocument/didSave", {"textDocument": {"uri": main_uri}})
    saved = client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}
    c.check("didSave right after its check: not checked again (nothing it reads changed)",
            checked.get("runs", 0) > 0 and saved.get("runs") == checked.get("runs"), (checked, saved))
    package = os.path.join(work, "home", ".frog", "packages", "demo", "demo.fleti")
    r = client.request("froglet/contractAccess", {"uris": [nav_uri, uri_of(package)]}).get("result") or {}
    owners = [(e.get("owner"), e.get("readOnly")) for e in r.get("contracts", [])]
    c.check("froglet/contractAccess: a source is the user's, a package's contract read-only",
            owners == [("user", False), ("package", True)], r)

    # ---- large messages, both ways ----
    big = os.path.join(repo, "Tools", "FletSelfHost", "Compilation", "BytecodeCompiler.flet")
    big_uri, since = open_file(big)
    d = client.diagnostics(big_uri, since, timeout=300)
    c.check("a large file (%d KiB) opened: diagnostics published" % (os.path.getsize(big) // 1024), d is not None, d)
    r = client.request("textDocument/semanticTokens/full", {"textDocument": {"uri": big_uri}}, timeout=300)
    c.check("semanticTokens/full of the large file: an answer over 16 KiB, whole", r.get("_bytes", 0) > 16384
            and len((r.get("result") or {}).get("data", [])) % 5 == 0, r.get("_bytes"))

    after = {p: pathlib.Path(p).read_bytes() for p in watched}
    c.check("no file was written", before == after, [p for p in watched if before[p] != after[p]])
    since = client.mark()
    client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": 99},
                                             "contentChanges": [{"text": main_text + "\n"}]})
    began = time.perf_counter()
    code = client.stop()
    took = (time.perf_counter() - began) * 1000
    print("     shutdown and exit right after an edit of main.flet: %.0f ms" % took, flush=True)
    c.check("shutdown then exit: exit code 0", code == 0, code)
    c.check("shutdown right after an edit: answered and exited within 2 s (VS Code's wait)", took < 2000, took)
    if c.passed != c.total and client.stderr:
        print("     server's standard error (last lines):\n       " + "\n       ".join(client.stderr[-15:]))
    print("%d of %d checks pass" % (c.passed, c.total))
    return 0 if c.passed == c.total else 1


def memory_of(pid):
    """(resident bytes, private bytes) of a process: the working set and private usage on Windows, VmRSS and
    RssAnon on Linux."""
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes

        class Counters(ctypes.Structure):
            _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD),
                        ("PeakWorkingSetSize", ctypes.c_size_t), ("WorkingSetSize", ctypes.c_size_t),
                        ("QuotaPeakPagedPoolUsage", ctypes.c_size_t), ("QuotaPagedPoolUsage", ctypes.c_size_t),
                        ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t), ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
                        ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t),
                        ("PrivateUsage", ctypes.c_size_t)]
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel32.OpenProcess.restype = wintypes.HANDLE
        handle = kernel32.OpenProcess(0x1000 | 0x0010, False, pid)
        counters = Counters()
        counters.cb = ctypes.sizeof(Counters)
        ok = kernel32.K32GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb)
        kernel32.CloseHandle(handle)
        return (counters.WorkingSetSize, counters.PrivateUsage) if ok else (0, 0)
    fields = {}
    with open("/proc/%d/status" % pid) as status:
        for line in status:
            name, _, value = line.partition(":")
            fields[name] = int(value.split()[0]) * 1024 if value.strip().endswith("kB") else 0
    return fields.get("VmRSS", 0), fields.get("RssAnon", 0)


def run_memory(frog, repo, work, edits):
    """Hundreds of edits to one open file, with open/close cycles of others and navigation requests: passes when the
    memory levels off (the last third's peak at most MARGIN above the middle third's)."""
    margin = 0.05
    html = os.path.join(repo, "Examples", "Froglet", "include_html")
    main_path = os.path.join(html, "main.flet")
    main_text = read_text(main_path)
    wrong_path = os.path.join(html, "wrong.flet")
    mid_path = os.path.join(repo, "Tools", "FletSelfHost", "Lexing", "Lexer.flet")
    mid_text = read_text(mid_path)
    client = Client([frog, "lsp"], work, server_env(work))
    initialize(client, uri_of(repo))
    client.notify("initialized", {})
    main_uri = uri_of(main_path)
    mid_uri = uri_of(mid_path)
    since = client.mark()
    client.notify("textDocument/didOpen", {"textDocument": {"uri": main_uri, "languageId": "froglet", "version": 1, "text": main_text}})
    client.diagnostics(main_uri, since)
    since = client.mark()
    client.notify("textDocument/didOpen", {"textDocument": {"uri": mid_uri, "languageId": "froglet", "version": 1, "text": mid_text}})
    client.diagnostics(mid_uri, since, timeout=300)
    broken = main_text.replace("page.more", "page.mroe")
    hover_at = position_of(main_text, "count += 1")
    samples = []
    started = time.perf_counter()
    every = 10
    for edit in range(1, edits + 1):
        text = broken if edit % 2 else main_text
        since = client.mark()
        client.notify("textDocument/didChange", {"textDocument": {"uri": main_uri, "version": edit + 1},
                                                 "contentChanges": [{"text": text}]})
        d = client.diagnostics(main_uri, since)
        if d is None:
            print("FAIL edit %d: no diagnostics (the server ended?)" % edit)
            print("\n".join(client.stderr[-15:]))
            return 1
        client.request("textDocument/hover", {"textDocument": {"uri": main_uri}, "position": hover_at})
        client.request("textDocument/definition", {"textDocument": {"uri": main_uri}, "position": hover_at})
        if edit % 10 == 5:
            wrong_uri = uri_of(wrong_path)
            since = client.mark()
            client.notify("textDocument/didOpen", {"textDocument": {"uri": wrong_uri, "languageId": "froglet", "version": 1, "text": read_text(wrong_path)}})
            client.diagnostics(wrong_uri, since)
            client.notify("textDocument/didClose", {"textDocument": {"uri": wrong_uri}})
        if edit % 25 == 0:
            since = client.mark()
            client.notify("textDocument/didChange", {"textDocument": {"uri": mid_uri, "version": edit + 1},
                                                     "contentChanges": [{"text": mid_text + ("\n// edit %d\n" % edit)}]})
            client.diagnostics(mid_uri, since, timeout=300)
            client.request("textDocument/semanticTokens/full", {"textDocument": {"uri": mid_uri}})
        if edit % every == 0:
            resident, private = memory_of(client.process.pid)
            # The bytes the runtime's world holds after the collection that follows each check (std.memory.bytes).
            held = (client.request("froglet/introspect/analysis", {"uri": main_uri}).get("result") or {}).get("heldBytes")
            samples.append((edit, resident, private, held))
            print("     edit %4d  resident %7.1f MiB  private %7.1f MiB  held %s  %6.1f s" %
                  (edit, resident / 1048576, private / 1048576, "?" if held is None else "%.1f MiB" % (held / 1048576),
                   time.perf_counter() - started), flush=True)
    code = client.stop()
    third = len(samples) // 3
    if third < 2:
        print("FAIL too few samples: %d" % len(samples))
        return 1
    middle = samples[third:2 * third]
    last = samples[2 * third:]
    result = 0
    series = [(1, "resident"), (2, "private")]
    if all(s[3] is not None for s in samples):
        series.append((3, "held (the runtime's world)"))
    for index, name in series:
        middle_peak = max(s[index] for s in middle)
        last_peak = max(s[index] for s in last)
        growth = (samples[-1][index] - samples[third][index]) / max(1, samples[-1][0] - samples[third][0])
        print("     %s: start %.1f MiB, peak %.1f MiB, end %.1f MiB; middle third's peak %.1f MiB, last third's %.1f MiB; "
              "%.1f KiB per edit after the warm-up" % (name, samples[0][index] / 1048576, max(s[index] for s in samples) / 1048576,
                                                       samples[-1][index] / 1048576, middle_peak / 1048576, last_peak / 1048576, growth / 1024))
        if last_peak <= middle_peak * (1 + margin):
            print("ok   %s memory levels off (last third's peak within %d%% of the middle third's)" % (name, margin * 100))
        else:
            print("FAIL %s memory still grows: the last third's peak is %.1f%% above the middle third's" %
                  (name, (last_peak / middle_peak - 1) * 100))
            result = 1
    print("     %d edits in %.0f s; exit code %s" % (edits, time.perf_counter() - started, code))
    return result


def normal_locations(result):
    if result is None:
        return []
    if isinstance(result, dict):
        result = [result]
    found = []
    for item in result:
        from urllib.parse import unquote
        uri = item.get("targetUri", item.get("uri", ""))
        where = item.get("targetSelectionRange", item.get("range", {})).get("start", {})
        found.append((unquote(uri).lower(), where.get("line"), where.get("character")))
    return sorted(found)


def flat_symbols(symbols, into=None):
    into = [] if into is None else into
    for symbol in symbols or []:
        where = symbol.get("selectionRange", symbol.get("location", {}).get("range", {})).get("start", {})
        into.append((symbol.get("name"), symbol.get("kind"), where.get("line"), where.get("character")))
        flat_symbols(symbol.get("children"), into)
    return sorted(into)


def hover_text(result):
    if not result:
        return ""
    contents = result.get("contents")
    if isinstance(contents, dict):
        return contents.get("value", "").strip()
    if isinstance(contents, list):
        return "\n".join(c if isinstance(c, str) else c.get("value", "") for c in contents).strip()
    return str(contents or "").strip()


def first_line(text):
    return (text or "").split("\n")[0].strip()


class Server:
    """One server for the parity run: started, initialized, then asked about each file."""

    def __init__(self, command, work, root):
        self.client = Client(command, work, server_env(work))
        self.spent = {}
        self.unanswered = {}
        initialize(self.client, uri_of(root))
        self.client.notify("initialized", {})

    def open(self, path, text):
        uri = uri_of(path)
        since = self.client.mark()
        self.client.notify("textDocument/didOpen", {"textDocument": {"uri": uri, "languageId": "froglet", "version": 1, "text": text}})
        first = self.client.diagnostics(uri, since, timeout=60)
        # A server may publish more than once (a quick pass, then the full check): the last one within a quiet second.
        quiet = self.client.wait(lambda m: False, self.client.mark(), timeout=1.5)
        last = None
        for message in self.client.notifications[since:]:
            if message.get("method") == "textDocument/publishDiagnostics" and same_uri(message["params"]["uri"], uri):
                last = message["params"]["diagnostics"]
        return uri, (last if last is not None else first) or []

    def ask(self, method, params):
        began = time.perf_counter()
        answer = self.client.request(method, params, timeout=20)
        self.spent[method] = self.spent.get(method, 0.0) + time.perf_counter() - began
        if "error" in answer and answer["error"].get("code") == 0:
            self.unanswered[method] = self.unanswered.get(method, 0) + 1
        return answer.get("result")

    def close(self, uri):
        self.client.notify("textDocument/didClose", {"textDocument": {"uri": uri}})


KEYWORDS = {"var", "fun", "if", "else", "return", "for", "in", "while", "include", "import", "class", "true", "false",
            "null", "this", "export", "const", "is", "as", "match", "init", "record", "enum", "on", "event"}


def sample_positions(text, limit):
    """Positions on the first `limit` identifiers outside comments and strings, one per distinct name."""
    import re
    seen = set()
    found = []
    for line_number, line in enumerate(text.split("\n")):
        code = line.split("//")[0]
        code = re.sub(r'"([^"\\]|\\.)*"', lambda m: " " * len(m.group(0)), code)
        for match in re.finditer(r"[A-Za-z_][A-Za-z0-9_]*", code):
            word = match.group(0)
            if word in seen or word in KEYWORDS:
                continue
            seen.add(word)
            found.append({"line": line_number, "character": len(line[:match.start()].encode("utf-16-le")) // 2})
            if len(found) >= limit:
                return found
    return found


def run_parity(frog, repo, work, other, files):
    """The same requests to `frog lsp` and to another server; per feature, how many answers are the same."""
    features = ["diagnostics", "hover", "definition", "references", "documentSymbol", "foldingRange",
                "semanticTokens", "completion", "signatureHelp"]
    same = {f: 0 for f in features}
    differ = {f: 0 for f in features}
    firsts = {f: [] for f in features}
    # A .dll in place of the frog checks the harness itself: the other server against itself.
    # The folder the files share is the workspace: the repository's root would have each server read all of it.
    root = os.path.commonpath([os.path.dirname(f) for f in files])
    ours = Server(["dotnet", frog, "--stdio"] if frog.lower().endswith(".dll") else [frog, "lsp"], work, root)
    theirs = Server(other, work, root)

    def compare(feature, where, a, b):
        if a == b:
            same[feature] += 1
        else:
            differ[feature] += 1
            if len(firsts[feature]) < 2:
                firsts[feature].append("%s: frog lsp %s, other %s" % (where, json.dumps(a, ensure_ascii=False)[:240],
                                                                        json.dumps(b, ensure_ascii=False)[:240]))

    def labels(result):
        items = result.get("items", []) if isinstance(result, dict) else (result or [])
        return sorted({i["label"] for i in items})

    def signatures(result):
        return None if not result else ([s.get("label") for s in result.get("signatures", [])], result.get("activeParameter"))

    def diagnostic_key(d):
        return (d.get("code"), d["range"]["start"]["line"], d["range"]["start"]["character"], first_line(d.get("message")))

    for path in files:
        text = read_text(path)
        name = os.path.relpath(path, repo).replace("\\", "/")
        print("     " + name, file=sys.stderr, flush=True)
        uri, ours_diagnostics = ours.open(path, text)
        _, their_diagnostics = theirs.open(path, text)
        compare("diagnostics", name, sorted(diagnostic_key(d) for d in ours_diagnostics),
                sorted(diagnostic_key(d) for d in their_diagnostics))
        doc = {"textDocument": {"uri": uri}}
        compare("documentSymbol", name, flat_symbols(ours.ask("textDocument/documentSymbol", doc)),
                flat_symbols(theirs.ask("textDocument/documentSymbol", doc)))
        compare("foldingRange", name, sorted((f["startLine"], f["endLine"]) for f in ours.ask("textDocument/foldingRange", doc) or []),
                sorted((f["startLine"], f["endLine"]) for f in theirs.ask("textDocument/foldingRange", doc) or []))
        compare("semanticTokens", name, (ours.ask("textDocument/semanticTokens/full", doc) or {}).get("data"),
                (theirs.ask("textDocument/semanticTokens/full", doc) or {}).get("data"))
        for position in sample_positions(text, 12):
            at = {"textDocument": {"uri": uri}, "position": position}
            where = "%s:%d:%d" % (name, position["line"] + 1, position["character"] + 1)
            compare("hover", where, hover_text(ours.ask("textDocument/hover", at)), hover_text(theirs.ask("textDocument/hover", at)))
            compare("definition", where, normal_locations(ours.ask("textDocument/definition", at)),
                    normal_locations(theirs.ask("textDocument/definition", at)))
            refs = dict(at, context={"includeDeclaration": True})
            compare("references", where, normal_locations(ours.ask("textDocument/references", refs)),
                    normal_locations(theirs.ask("textDocument/references", refs)))
            compare("completion", where, labels(ours.ask("textDocument/completion", at)), labels(theirs.ask("textDocument/completion", at)))
        calls = 0
        for line_number, line in enumerate(text.split("\n")):
            index = line.find("(")
            if index < 0 or line.lstrip().startswith("//") or calls >= 4:
                continue
            calls += 1
            at = {"textDocument": {"uri": uri}, "position": {"line": line_number, "character": index + 1}}
            compare("signatureHelp", "%s:%d" % (name, line_number + 1), signatures(ours.ask("textDocument/signatureHelp", at)),
                    signatures(theirs.ask("textDocument/signatureHelp", at)))
        ours.close(uri)
        theirs.close(uri)
    ours.client.stop()
    theirs.client.stop()
    for label, server in (("frog lsp", ours), ("other", theirs)):
        print("%s: seconds per method %s; unanswered %s" % (label, json.dumps({k: round(v, 1) for k, v in server.spent.items()}),
                                                          json.dumps(server.unanswered)))
    print("| Feature | Same | Different | First differences |")
    print("|---|---|---|---|")
    for feature in features:
        print("| %s | %d | %d | %s |" % (feature, same[feature], differ[feature], " / ".join(firsts[feature]).replace("|", "\\|")))
    return 0


def main():
    mode, frog, repo, work = sys.argv[1:5]
    if mode == "checks":
        return run_checks(frog, repo, work)
    if mode == "memory":
        return run_memory(frog, repo, work, int(sys.argv[5]) if len(sys.argv) > 5 else 300)
    if mode == "parity":
        rest = sys.argv[5:]
        split = rest.index("--files") if "--files" in rest else len(rest)
        return run_parity(frog, repo, work, rest[:split], rest[split + 1:])
    print("unknown mode " + mode, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
