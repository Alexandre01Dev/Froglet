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
import re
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

    def diagnostics(self, uri, since, timeout=120, version=None):
        """The first published for a file from `since` on; with `version`, the first for that version of its text or a later one."""
        message = self.wait(lambda m: m.get("method") == "textDocument/publishDiagnostics" and same_uri(m["params"]["uri"], uri)
                            and (version is None or (m["params"].get("version") or 0) >= version), since, timeout)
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


def path_of(uri):
    from urllib.parse import unquote, urlparse
    from urllib.request import url2pathname
    return url2pathname(unquote(urlparse(uri).path))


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
    check_modules(c, frog, work)
    check_highlight_positions(c, frog, work)
    check_futures(c, frog, work)
    check_test_modules(c, frog, work)
    check_result_profile(c, frog, work)
    check_manifest_isolation(c, frog, work)
    check_places(c, frog, work)
    check_life(c, frog, work)
    check_languages(c, frog, work)
    check_typescript(c, frog, work)
    check_grammars(c, frog, work)
    check_language_selectors(c, frog, work)
    check_grammar_navigation(c, frog, work)
    check_token_conditions(c, frog, work)
    check_grammar_checks(c, frog, work)
    check_unfinished(c, frog, work)
    check_named(c, frog, work)
    check_every_rename(c, frog, work)
    check_long_header(c, frog, work)
    print("%d of %d checks pass" % (c.passed, c.total))
    return 0 if c.passed == c.total else 1


# ---- names of other files: Froglet's, and those of other languages ----

PHYSICS = """#ifndef PHYSICS_H
#define PHYSICS_H
/** The pull of the Earth. */
#define GRAVITY 9.81

/** A point of the plane. */
typedef struct { double x, y; } Vec2;

/** A world: only its functions know what it holds. */
typedef struct World World;

/** Where a falling thing is `dt` seconds later.
 *  @param speed its speed, which grows downwards */
Vec2 step(Vec2 at, Vec2 *speed, double dt);
World *world_new(void);
int log_all(const char *format, ...);
#endif
"""

WORDS = """//! Words of a text.

/// A word and how many times it is written.
pub struct Count {
    pub word: String,
    pub times: usize,
}

/// The words written most.
pub fn most_used(text: &str, how_many: usize) -> Vec<Count> { Vec::new() }
"""

UTIL = """/// Adds to a number.
/// `by`: how much, one when it is not said
export fun increase(value: Int, by: Int = 1): Int {
    return value + by;
}

/// A shape with a name.
export class Shape {
    var name: String = "";
    private var secret: Int = 0;
    /// Makes a shape.
    init(name: String) {
        this.name = name;
    }
    /// How large it is.
    fun size(scale: Float): Float {
        return scale;
    }
}

export record Place { row: Int, column: Int }
export const LIMIT: Int = 12;
"""

CLIB = """export extern "c" {
    handle File close fclose
    const SEEK_SET: Int32 = 0
    fun fopen(path: String, mode: String): File?
    fun fgetc(file: File): Int32
}
/// `base` to the power of `exponent`.
export extern "m" fun power(base: Float, exponent: Float = 2.0): Float as "pow"
"""

MODULES_MAIN = """using interop.c;
using interop.rust;

import physics.{step, Vec2, GRAVITY}
import words.{most_used}
import util.{increase, Shape, Place, LIMIT}
include clib as c
import c "physics.h" as raw

var speed = Vec2(x: 3.0, y: 0.0);
Vec2 at = step(Vec2(x: 0.0, y: 1.0), ref speed, 0.5);
print(at.x + GRAVITY);
for (count in most_used("a b a", 2)) {
    print(count.word);
}
Shape shape = Shape("round");
print(shape.size(2.0));
print(increase(LIMIT, by: 2));
Place place = Place(row: 1, column: 2);
print(place.row);
print(c.power(3.0));
print("${raw.GRAVITY}");
"""


class Program:
    """A folder of files, some of them open in an editor that watches and follows files when it is asked."""

    def __init__(self, frog, work, folder, files, capabilities=None, env=None):
        self.folder = os.path.join(work, "cases", folder)
        os.makedirs(self.folder, exist_ok=True)
        self.texts = {}
        for name, text in files.items():
            self.write(name, text)
        self.client = Client([frog, "lsp"], work, env if env is not None else server_env(work))
        text_document = {"synchronization": {"dynamicRegistration": True},
                         "publishDiagnostics": {"versionSupport": True, "relatedInformation": True},
                         "completion": {"completionItem": {"tagSupport": {"valueSet": [1]}, "documentationFormat": ["markdown"]}}}
        answer = self.client.request("initialize", {"processId": os.getpid(), "rootUri": uri_of(self.folder), "capabilities": capabilities or {
            "workspace": {"configuration": True, "didChangeWatchedFiles": {"dynamicRegistration": True}}, "textDocument": text_document}})
        self.legend = answer["result"]["capabilities"]["semanticTokensProvider"]["legend"]["tokenTypes"] if "result" in answer else []
        self.client.notify("initialized", {})
        self.version = 1
        self.edits = {}  # (file, mark) -> the version of the text sent then (shown)

    def path(self, name):
        return os.path.join(self.folder, name)

    def uri(self, name):
        return uri_of(self.path(name))

    def write(self, name, text):
        os.makedirs(os.path.dirname(self.path(name)), exist_ok=True)
        with open(self.path(name), "w", encoding="utf-8", newline="") as handle:
            handle.write(text)

    def open(self, name, text=None, language="froglet"):
        self.texts[name] = read_text(self.path(name)) if text is None else text
        since = self.client.mark()
        self.client.notify("textDocument/didOpen", {"textDocument": {"uri": self.uri(name), "languageId": language,
                                                                      "version": 1, "text": self.texts[name]}})
        return since

    def edit(self, name, text):
        self.version += 1
        self.texts[name] = text
        since = self.client.mark()
        self.edits[name, since] = self.version
        self.client.notify("textDocument/didChange", {"textDocument": {"uri": self.uri(name), "version": self.version},
                                                      "contentChanges": [{"text": text}]})
        return since

    def close(self, name):
        since = self.client.mark()
        self.client.notify("textDocument/didClose", {"textDocument": {"uri": self.uri(name)}})
        return since

    def tell(self, name, kind):
        """What an editor that watches the disk says: 1 a file was made, 2 changed, 3 removed."""
        since = self.client.mark()
        self.client.notify("workspace/didChangeWatchedFiles", {"changes": [{"uri": self.uri(name), "type": kind}]})
        return since

    def errors(self, name, since, timeout=60):
        """The codes published for a file from `since` on, or None when nothing is."""
        found = self.client.diagnostics(self.uri(name), since, timeout)
        return None if found is None else [d["code"] for d in found]

    def ask(self, method, name, needle, occurrence=0, delta=0, **more):
        return self.client.request("textDocument/" + method, {
            "textDocument": {"uri": self.uri(name)}, "position": position_of(self.texts[name], needle, occurrence, delta), **more}).get("result")

    def errors_now(self, name, timeout=60):
        """The codes of a file as everything sent until now makes it: those published for a new version of the same text."""
        since = self.edit(name, self.texts[name])
        told = self.client.wait(lambda m: m.get("method") == "textDocument/publishDiagnostics" and m["params"].get("version") == self.version
                                and same_uri(m["params"]["uri"], self.uri(name)), since, timeout)
        return None if told is None else [d["code"] for d in told["params"]["diagnostics"]]

    def hover(self, name, needle, occurrence=0, delta=0):
        return ((self.ask("hover", name, needle, occurrence, delta) or {}).get("contents") or {}).get("value", "")

    def places(self, method, name, needle, occurrence=0, delta=0):
        """The places an answer gives, as the text found there: (file, line from 1, text)."""
        found = []
        for hit in self.ask(method, name, needle, occurrence, delta, context={"includeDeclaration": True}) or []:
            target = os.path.basename(hit["uri"])
            line = (self.texts.get(target) or read_text(self.path(target))).split("\n")[hit["range"]["start"]["line"]]
            found.append((target, hit["range"]["start"]["line"] + 1,
                          line[hit["range"]["start"]["character"]:hit["range"]["end"]["character"]]))
        return found

    def complete(self, name, line, trigger=None):
        """What is offered at the `|` of `line`, written after the text of the file: the items in the order shown."""
        kept = self.texts[name]
        text = kept + line.replace("|", "", 1) + "\n"
        self.edit(name, text)
        context = {"triggerKind": 2, "triggerCharacter": trigger} if trigger else {"triggerKind": 1}
        answer = self.client.request("textDocument/completion", {
            "textDocument": {"uri": self.uri(name)}, "position": utf16_position(text, len(kept) + line.index("|")), "context": context}).get("result")
        self.edit(name, kept)
        return sorted((answer or {}).get("items", []), key=lambda item: item.get("sortText", item["label"]))

    def asked_after(self, method, name, needle, typed, **more):
        """What `method` answers at the `|` of `typed`, written after the first `needle` of the file, which is then put back."""
        kept = self.texts[name]
        at = kept.index(needle) + len(needle)
        text = kept[:at] + typed.replace("|", "", 1) + kept[at:]
        self.edit(name, text)
        answer = self.client.request("textDocument/" + method, {
            "textDocument": {"uri": self.uri(name)}, "position": utf16_position(text, at + typed.index("|")), **more}).get("result")
        self.edit(name, kept)
        return answer

    def offered(self, name, needle, typed):
        """The completions there, in the order shown."""
        answer = self.asked_after("completion", name, needle, typed, context={"triggerKind": 1})
        return sorted((answer or {}).get("items", []), key=lambda item: item.get("sortText", item["label"]))

    def save(self, name):
        since = self.client.mark()
        self.write(name, self.texts[name])
        self.client.notify("textDocument/didSave", {"textDocument": {"uri": self.uri(name)}})
        return since

    def shown(self, name, since, timeout=60):
        """The diagnostics published for a file from `since` on, as (code, line from 1, text underlined, message). When `since` is
        an edit of this file, those of the text it sent: the server may still be publishing the text before it."""
        found = self.client.diagnostics(self.uri(name), since, timeout, self.edits.get((name, since)))
        if found is None:
            return None
        lines = (self.texts.get(name) or read_text(self.path(name))).split("\n")
        return [(d["code"], d["range"]["start"]["line"] + 1, lines[d["range"]["start"]["line"]][d["range"]["start"]["character"]:d["range"]["end"]["character"]
                 if d["range"]["end"]["line"] == d["range"]["start"]["line"] else None], d["message"]) for d in found]

    def rename(self, name, needle, new_name, occurrence=0, delta=0):
        """Applies a rename to the open texts; the number of edits by file, or the error."""
        return self.rename_at(name, position_of(self.texts[name], needle, occurrence, delta), new_name)

    def rename_at(self, name, position, new_name):
        answer = self.client.request("textDocument/rename", {"textDocument": {"uri": self.uri(name)}, "position": position, "newName": new_name})
        if "error" in answer or not (answer.get("result") or {}).get("changes"):
            return (answer.get("error") or {}).get("message", "nothing to rename")
        counts = {}
        for uri, edits in answer["result"]["changes"].items():
            target = next(n for n in self.texts if same_uri(self.uri(n), uri))
            lines = self.texts[target].split("\n")
            for edit in sorted(edits, key=lambda e: (e["range"]["start"]["line"], e["range"]["start"]["character"]), reverse=True):
                start, end = edit["range"]["start"], edit["range"]["end"]
                line = lines[start["line"]]
                lines[start["line"]] = line[:start["character"]] + edit["newText"] + line[end["character"]:]
            counts[target] = len(edits)
            self.edit(target, "\n".join(lines))
        return counts


def labels(items):
    return [item["label"] for item in items]


def check_highlight_positions(c, frog, work):
    """Highlights, references and rename must agree on every UTF-16 range, in source order."""
    file = "main.flet"
    externs = ('export extern "demo" {\r\n'
               '    fun first(arg1: Int32): Int32\r\n'
               '    fun second(arg1: Int32): Int32\r\n'
               '    fun third(arg1: Int32): Int32\r\n'
               '}\r\n'
               'print("😀", first(arg1: second(arg1: 7)));\r\n')
    program = Program(frog, work, "highlight positions", {file: externs})
    uri = program.uri(file)

    def positions(label, word, caret, occurrences):
        text = program.texts[file]
        ranges = [{"start": position_of(text, word, i), "end": position_of(text, word, i, len(word))} for i in occurrences]
        highlights = program.ask("documentHighlight", file, word, caret, 1)
        c.check("documentHighlight: " + label, highlights == [{"range": r} for r in ranges], highlights)
        refs = program.ask("references", file, word, caret, 1, context={"includeDeclaration": True})
        c.check("references: " + label, refs == [{"uri": uri, "range": r} for r in ranges], refs)
        edits = program.ask("rename", file, word, caret, 1, newName="changed")
        c.check("rename: " + label, edits == {"changes": {uri: [{"range": r, "newText": "changed"} for r in ranges]}}, edits)

    try:
        program.open(file)
        positions("overlapping exports and an argument after an emoji", "arg1", 0, [0, 3])
        positions("the inner call's argument", "arg1", 4, [1, 4])
        positions("an unused parameter of the same name", "arg1", 2, [2])

        program.edit(file, "fun take(value: Int): Int { return value; }\n"
                           "fun take(value: Int, by: Int): Int { return value + by; }\n"
                           "var value = 2;\n"
                           "print(take(value: value), take(value: 3, by: 1));\n")
        positions("a parameter of the first overload", "value", 1, [0, 1, 5])
        positions("a named argument of the second overload", "value", 7, [2, 3, 7])
        positions("the variable passed under its own name", "value", 6, [4, 6])
        positions("the overload set", "take", 3, [0, 1, 2, 3])

        program.edit(file, "fun show(value: Int): Int { for (value in [1]) { print(value); } return value; }\n"
                           "record Box { value: Int }\n"
                           "Box box = Box(value: 1);\n"
                           "print(box with { value: show(value: box.value) });\n")
        positions("a parameter shadowed by a loop binding", "value", 0, [0, 3, 7])
        positions("a field in a record copy and a nested call", "value", 6, [4, 5, 6, 8])

        since = program.edit(file, "fun take(value: Int): Int { return value; }\nprint(take(value: ")
        errors = program.errors(file, since)
        c.check("the unfinished call has diagnostics", bool(errors), errors)
        positions("a call being typed", "value", 0, [0, 1, 2])
    finally:
        program.client.stop()


def check_modules(c, frog, work):
    """Hover, completion, signatures, places and errors of the names a program takes from other files."""
    program = Program(frog, work, "modules", {"physics.h": PHYSICS, "words.rs": WORDS, "util.flet": UTIL, "clib.flet": CLIB,
                                              "native/tools.rs": "pub fn twice(n: i64) -> i64 { n * 2 }\n", "main.flet": MODULES_MAIN})
    asked = [r["method"] for registration in program.client.server_requests if registration["method"] == "client/registerCapability"
             for r in registration["params"]["registrations"]] if program.client.request("frog/unknown", {}) else []
    c.check("initialized: the editor is asked to watch files, and to send the open ones that are not Froglet",
            {"workspace/didChangeWatchedFiles", "textDocument/didOpen", "textDocument/didChange", "textDocument/didClose"} <= set(asked), asked)
    d = program.errors("main.flet", program.open("main.flet"))
    c.check("a program that names C, Rust and Froglet files: no diagnostic", d == [], d)

    # Hover.
    h = program.hover("main.flet", "step(Vec2", 0, 1)
    c.check("hover on a C function: the Froglet signature, its comment, what C writes and where",
            "fun step(at: Vec2, ref speed: Vec2, dt: Float): Vec2" in h and "`dt` seconds later" in h
            and "```c\nVec2 step(Vec2 at, Vec2 *speed, double dt);\n```" in h and "*physics.h:14*" in h, h)
    c.check("hover on the same name in the import", program.hover("main.flet", "step, Vec2", 0, 1) == h)
    c.check("hover behind an alias: the C constant", "const GRAVITY: Float" in program.hover("main.flet", "raw.GRAVITY", 0, 5))
    h = program.hover("main.flet", "physics.{", 0, 1)
    c.check("hover on the module: its file, and how many names cannot be used", "module physics" in h and "a C file" in h and "1 that Froglet cannot use" in h, h)
    h = program.hover("main.flet", "count.word", 0, 7)
    c.check("hover on a field of a Rust struct, through a loop", "field word: String" in h and "words.rs:5" in h, h)
    h = program.hover("main.flet", "increase(LIMIT", 0, 1)
    c.check("hover on an imported Froglet function: defaults and comment", "fun increase(value: Int, by: Int = 1): Int" in h
            and "Adds to a number." in h and "util.flet" in h, h)
    h = program.hover("main.flet", "c.power", 0, 3)
    c.check("hover on an extern: its library and its symbol", 'extern "m" fun power(base: Float, exponent: Float = 2.0): Float as "pow"' in h
            and "to the power of" in h, h)
    c.check("hover on an argument's name: the field it gives", "field row: Int" in program.hover("main.flet", "row: 1"))

    # Signature help.
    s = program.ask("signatureHelp", "main.flet", "step(Vec2(x: 0.0, y: 1.0), ref", 0, 27) or {}
    signature = (s.get("signatures") or [{}])[0]
    c.check("signatureHelp in a C function: the second parameter, with its own comment", signature.get("label", "").startswith("step(at: Vec2, ref speed")
            and s.get("activeParameter") == 1 and "grows downwards" in json.dumps(signature["parameters"][1]), s)
    s = program.ask("signatureHelp", "main.flet", "by: 2", 0, 4) or {}
    c.check("signatureHelp: an argument given by its name is that parameter", s.get("activeParameter") == 1, s)
    for needle, shown in [("c.power(", "power(base: Float"), ("shape.size(", "size(scale: Float)"), ('Shape("', "Shape(name: String)"),
                          ("Place(row", "Place(row: Int, column: Int)")]:
        s = program.ask("signatureHelp", "main.flet", needle, 0, needle.index("(") + 1) or {}
        c.check("signatureHelp in %s" % needle, (s.get("signatures") or [{}])[0].get("label", "").startswith(shown), s)

    # Places.
    c.check("definition of a C function: its name in physics.h", program.places("definition", "main.flet", "step(Vec2", 0, 1) == [("physics.h", 14, "step")],
            program.places("definition", "main.flet", "step(Vec2", 0, 1))
    c.check("definition of a C field: x, on a line that has several", program.places("definition", "main.flet", "at.x", 0, 3) == [("physics.h", 7, "x")])
    c.check("definition of a Rust struct's field", program.places("definition", "main.flet", "count.word", 0, 7) == [("words.rs", 5, "word")])
    c.check("definition of an imported method", program.places("definition", "main.flet", "shape.size", 0, 7) == [("util.flet", 16, "size")])
    c.check("definition of a module: its file", [p[:2] for p in program.places("definition", "main.flet", "physics.{", 0, 1)] == [("physics.h", 1)])
    c.check("typeDefinition of a value a C function gives", program.places("typeDefinition", "main.flet", "at.x", 0, 1) == [("physics.h", 7, "Vec2")])
    r = program.places("references", "main.flet", "step(Vec2", 0, 1)
    c.check("references of a C function: the import, the call, the header", sorted(r) == [("main.flet", 4, "step"), ("main.flet", 11, "step"), ("physics.h", 14, "step")], r)
    r = program.ask("documentHighlight", "main.flet", "speed = ", 0, 1) or []
    c.check("documentHighlight: a variable and its use, not the parameter of that name", len(r) == 2, r)

    # Completion.
    items = program.complete("main.flet", "import physics.{|}", "{")
    c.check("completion in import physics.{ }: every name with its type", labels(items)[:5] == ["GRAVITY", "Vec2", "World", "step", "world_new"]
            and next(i for i in items if i["label"] == "step")["detail"] == "(at: Vec2, ref speed: Vec2, dt: Float): Vec2", labels(items))
    c.check("completion in import physics.{ }: the comments", "seconds later" in json.dumps(next(i for i in items if i["label"] == "step").get("documentation", "")))
    last = items[-1] if items else {}
    c.check("completion in import physics.{ }: what cannot be used last, struck out, with the reason", last.get("label") == "log_all"
            and last.get("tags") == [1] and "it takes `...`" in json.dumps(last.get("documentation", "")), last)
    c.check("completion in import util.{Shape, }: not Shape again", labels(program.complete("main.flet", "import util.{Shape, |}", " ")) == ["LIMIT", "Place", "increase"])
    c.check("completion after raw. (import c \"physics.h\" as raw)", labels(program.complete("main.flet", "raw.|", "."))[:5] == ["GRAVITY", "Vec2", "World", "step", "world_new"])
    c.check("completion after c. (include clib as c)", labels(program.complete("main.flet", "c.|", ".")) == ["File", "SEEK_SET", "fgetc", "fopen", "power"])
    r = program.complete("main.flet", "c.File? opened = null;\nif (opened != null) {\n    opened.|\n}", ".")
    c.check("completion after a handle: dispose()", [(i["label"], i["detail"]) for i in r] == [("dispose", "dispose()")], r)
    c.check("completion after shape.: no private member", labels(program.complete("main.flet", "shape.|", ".")) == ["name", "size"])
    items = program.complete("main.flet", "import |", " ")
    c.check("completion after import: the modules beside the program, whatever their language, then the languages",
            [(i["label"], i["detail"]) for i in items][:5] == [("clib", "clib"), ("native.tools", "tools.rs, Rust"), ("physics", "physics.h, C"), ("util", "util"), ("words", "words.rs, Rust")]
            and {"c", "rust", "python", "java", "csharp"} <= set(labels(items)), labels(items))
    c.check("completion after include: the modules too", labels(program.complete("main.flet", "include |", " "))[:3] == ["clib", "native.tools", "physics"])
    c.check("completion after import native.: what is in that folder", labels(program.complete("main.flet", "import native.|", ".")) == ["tools"])
    c.check("completion after a module name offers an alias", "as" in labels(program.complete("main.flet", "import native.tools |", " ")))
    c.check("a wildcard cannot take an alias", "as" not in labels(program.complete("main.flet", "import util.* |", " ")))
    c.check('completion in import | "physics.h": the languages only', labels(program.complete("main.flet", 'import | "physics.h" as other')) == ["c", "csharp", "java", "python", "rust"])
    c.check('completion in import c "|": the C files first', labels(program.complete("main.flet", 'import c "|"', '"'))[:1] == ["physics.h"])
    c.check('completion in include "|": the files of other languages too', {"physics.h", "words.rs"} <= set(labels(program.complete("main.flet", 'include "|"', '"'))))
    c.check('completion in import rust "native/|"', labels(program.complete("main.flet", 'import rust "native/|"', "/")) == ["tools.rs"])
    six = ["interop.c", "interop.csharp", "interop.java", "interop.python", "interop.rust", "interop.typescript"]
    c.check("completion after import physics.{step} using: the languages that frog calls, that of the file first", labels(program.complete("main.flet", "import physics.{step} using |", " ")) == six)
    c.check("completion after import words.{count} using: Rust first", labels(program.complete("main.flet", "import words.{count} using |", " "))[:1] == ["interop.rust"])
    c.check("completion after using interop., at the end of an import over several lines", labels(program.complete("main.flet", "import words.{\n    count\n} using interop.|", "."))
            == ["rust", "c", "csharp", "java", "python", "typescript"])
    c.check("completion after using interop. on a line of its own", labels(program.complete("main.flet", "using interop.|", "."))
            == ["c", "csharp", "java", "python", "rust", "typescript"])
    items = labels(program.complete("main.flet", 'include "words.rs" using interop.| as other;', "."))
    c.check("completion after using in an include: the language of the file, then the others, then those of data", items[:1] == ["rust"] and items[6:8] == ["csv", "dataset"], items)
    c.check("completion after the using of a resource: no language", "interop.c" not in labels(program.complete("main.flet", "fun f() {\n    using |\n}")))
    c.check("a { or a space elsewhere offers nothing", program.complete("main.flet", "if (true) {|", "{") == [] and program.complete("main.flet", "var a = |", " ") == [])
    offered = labels(program.complete("main.flet", "|"))
    c.check("completion where a statement starts: extern and handle too", {"extern", "handle", "step", "shape"} <= set(offered), offered)
    c.check("completion where a type goes: CLong and CULong, the imported types", {"CLong", "CULong", "Vec2", "Shape"} <= set(labels(program.complete("main.flet", "var q: |"))))

    # A name that cannot be told gets nothing.
    kept = program.texts["main.flet"]
    program.edit("main.flet", kept + "fun f(any: Any) { print(any.sqrt(2.0)); }\nraw.max(1, 2);\n")
    c.check("hover on a member of what is not known: nothing, not another thing of that name",
            program.hover("main.flet", "any.sqrt", 0, 5) == "" and program.hover("main.flet", "raw.max", 0, 5) == "",
            (program.hover("main.flet", "any.sqrt", 0, 5), program.hover("main.flet", "raw.max", 0, 5)))
    program.edit("main.flet", kept)

    # Rename.
    r = program.rename("main.flet", "step(Vec2", "advance", 0, 1)
    c.check("rename of a C function from Froglet is refused, saying where", "physics.h, a C file" in str(r), r)
    program.open("util.flet")
    program.open("clib.flet")
    for needle, delta, new_name in [("increase(LIMIT", 1, "add"), ("LIMIT, by", 1, "MOST"), ("Place place", 1, "Spot"), ("shape.size", 7, "extent"),
                                    ("Shape shape", 1, "Figure"), ("place.row", 7, "line")]:
        r = program.rename("main.flet", needle, new_name, 0, delta)
        d = program.errors_now("main.flet")
        c.check("rename of %s, imported: the program still compiles" % needle.split("(")[0], isinstance(r, dict) and {"main.flet", "util.flet"} == set(r) and d == [], (r, d))
    r = program.rename("clib.flet", "fgetc", "next_byte", 0, 1)
    c.check("rename of an extern without `as` keeps its C symbol", 'fun next_byte(file: File): Int32 as "fgetc"' in program.texts["clib.flet"], program.texts["clib.flet"])
    r = program.rename("clib.flet", "File?", "Stream", 0, 1)
    d = program.errors("clib.flet", program.edit("clib.flet", program.texts["clib.flet"] + "\n"))
    c.check("rename of a handle, from a use: its declaration too", r == {"clib.flet": 3} and d == [], (r, d))

    # The server starts nothing and writes nothing.
    if os.name != "nt":
        children = subprocess.run(["pgrep", "-P", str(program.client.process.pid)], capture_output=True, text=True).stdout.split()
        c.check("no process is started for the foreign files", children == [], children)
    files = sorted(pathlib.Path(at, f).relative_to(program.folder).as_posix() for at, _, names in os.walk(program.folder) for f in names)
    c.check("no file is written beside them", files == ["clib.flet", "main.flet", "native/tools.rs", "physics.h", "util.flet", "words.rs"], files)
    program.client.stop()


TOOL_JAVA = """import java.time.LocalDate;

/** Tools: put, count. */
public class Tool {
    private final String name;

    public Tool(String name, int size) {
        this.name = name;
    }

    /** One. */
    public static String put(String a) {
        return a;
    }

    /** Two. */
    public static String put(String a, int b) {
        return a + b;
    }

    /** The day it opened. */
    public LocalDate opened() {
        return LocalDate.of(2026, 1, 2);
    }

    public static int scaled(int count, int by) {
        return count * by;
    }
}
"""

WORLD_H = """/** A Body has a place.
 *  x and y are in metres, mass in kilograms. */
typedef struct {
    double x;
    double y;
} Body;
/** Moves a Body by dt seconds. */
Body moved(
    Body body,
    double dt);
"""


def check_futures(c, frog, work):
    """The functions the compiler brings from std.future, their results and their source."""
    text = """async fun one(): Int { return 1; }
async fun main() {
    List<Future<Int>> jobs = [one(), one()];
    var both = await Future.all([one(), one()]);
    var first = await Future.any(jobs);
    var limited = await Future.withTimeout(one(), 1s);
    var raced = await Future.race(jobs);
    var pending = Future.race([one(), one()]);
    var winner = await pending;
    var words = [Future.resolved("one"), Future.resolved("two")];
    var chosen = await Future.race(words);
    var timed = await Future.withTimeout(Future.all(jobs), 1s);
    print(both, first, limited, raced, winner, chosen, timed);
}
main().detach();
"""
    file = "main.flet"
    program = Program(frog, work, "futures", {file: text})
    errors = program.shown(file, program.open(file))
    c.check("the four Future functions need no explicit import", errors == [], errors)
    for valid, invalid, line in [("race(jobs)", "race()", 7), ("withTimeout(one(), 1s)", "withTimeout(one())", 6),
                                 ("any(jobs)", "any(jobs, jobs)", 5), ("all([one(), one()])", "all()", 4)]:
        errors = program.shown(file, program.edit(file, text.replace(valid, invalid)))
        c.check("one arity diagnostic on Future." + invalid, errors is not None and len(errors) == 1
                and errors[0][:3] == ("FLET1205", line, "Future." + invalid) and "__future" not in errors[0][3], errors)
    errors = program.shown(file, program.edit(file, text))
    c.check("restoring the arguments clears the diagnostic", errors == [], errors)
    module = pathlib.Path(__file__).resolve().parents[2] / "FletSelfHost/Bundled/std.future/future.flet"
    source = read_text(module)
    items = program.complete(file, "Future.|", ".")
    c.check("Future offers the exported functions, without the private helper or instance methods",
            {"all", "any", "race", "withTimeout"} <= set(labels(items)) and
            not {"waited", "then", "cancel", "detach"}.intersection(labels(items)), labels(items))
    for name, comment in [("all", "in the order of the list"), ("any", "first value to arrive"),
                          ("race", "cancels the other downloads"), ("withTimeout", "TimedOut")]:
        params = ["future: Future<T>", "limit: Duration"] if name == "withTimeout" else ["futures: List<Future<T>>"]
        result = "Future<List<T>>" if name == "all" else "Future<T>"
        detail = "<T>(" + ", ".join(params) + "): " + result
        item = next((i for i in items if i["label"] == name), {})
        c.check("completion of Future." + name + ": signature and comment",
                item.get("detail") == detail and comment in json.dumps(item.get("documentation")), item)
        call = "Future." + name + "("
        hover = program.hover(file, call, delta=8)
        c.check("hover on Future." + name + ": the call type and the module's comment",
                "fun " + name + detail in hover and comment in hover and "std.future" in hover, hover)
        help_at = program.ask("signatureHelp", file, call, delta=len(call)) or {}
        signature = (help_at.get("signatures") or [{}])[0]
        c.check("signature help for Future." + name, signature.get("label") == name + detail
                and [p["label"] for p in signature.get("parameters", [])] == params
                and help_at.get("activeParameter") == 0 and comment in json.dumps(signature.get("documentation")), help_at)
        hits = program.ask("definition", file, call, delta=8) or []
        start = source.index("fun " + name + "<") + len("fun ")
        c.check("definition of Future." + name + " is its name in the bundled module",
                len(hits) == 1 and same_uri(hits[0]["uri"], uri_of(module)) and
                hits[0]["range"] == {"start": utf16_position(source, start), "end": utf16_position(source, start + len(name))}, hits)
    help_at = program.ask("signatureHelp", file, "1s);") or {}
    c.check("the second argument of withTimeout is the limit", help_at.get("activeParameter") == 1, help_at)
    for name, expected in [("both", "List<Int>"), ("first", "Int"), ("limited", "Int"), ("raced", "Int"),
                           ("pending", "Future<Int>"), ("winner", "Int"), ("chosen", "String"), ("timed", "List<Int>")]:
        hover = program.hover(file, name + " =", delta=1)
        c.check("inferred type of " + name, "var " + name + ": " + expected + "\n" in hover, hover)
    members = labels(program.offered(file, "    print(", "pending.|"))
    c.check("a Future value has its instance methods", {"then", "detach", "cancel"} <= set(members)
            and not {"all", "any", "race", "withTimeout"}.intersection(members), members)
    program.open(str(module), "\n" + source)
    hits = program.ask("definition", file, "race(jobs)", delta=1)
    c.check("a different version of the library cannot supply a stale location", hits == [], hits)
    program.close(str(module))
    hits = program.ask("definition", file, "race(jobs)", delta=1)
    c.check("closing the changed library restores its definition", len(hits or []) == 1 and same_uri(hits[0]["uri"], uri_of(module)), hits)
    refused = program.rename(file, "race(jobs)", "choose", delta=1)
    c.check("the bundled function cannot be renamed", isinstance(refused, str) and "library" in refused, refused)
    program.edit(file, 'class Contest { fun race(): String { return "won"; } }\nvar Future = Contest();\nvar result = Future.race();\n')
    hits = program.places("definition", file, "Future.race", delta=8)
    hover = program.hover(file, "result")
    c.check("a local Future keeps its own method and return type", hits == [(file, 1, "race")] and "result: String" in hover,
            (hits, hover))
    program.client.stop()


def check_test_modules(c, frog, work):
    """Same import, same folder, different providers. Keep both clients of the module open."""
    ordinary = "import mailer.{send};\nprint(send());\n"
    test = "replace { mailer = fake }\n" + ordinary
    real = "export fun send(): Int { return 1; }\n"
    fake = "// Test mail.\nexport fun send(): Int { return 2; }\n"
    entry = "mail_test.flet"
    program = Program(frog, work, "providers", {
        "project.pad": "project example {\n    include std\n}\n", "main.flet": ordinary, entry: test,
        "mailer.flet": real, "fake.flet": fake, "mocks/one.flet": fake,
        "inner/project.pad": "project inner {\n    include std\n}\n", "inner/main.flet": ordinary, "inner/mailer.flet": real,
    })
    program.open("main.flet")
    d = program.errors(entry, program.open(entry))
    c.check("a test with a replacement checks against its module", d == [], d)
    program.open("inner/main.flet")

    def points_to(name, needle, path, line, shown):
        hits = program.ask("definition", name, needle, delta=1) or []
        hover = program.hover(name, needle, delta=1)
        c.check("definition and hover: %s %s -> %s:%d" % (name, needle, path, line),
                len(hits) == 1 and same_uri(hits[0]["uri"], program.uri(path)) and
                hits[0]["range"]["start"]["line"] == line - 1 and shown in hover, (hits, hover))

    points_to("main.flet", "send()", "mailer.flet", 1, "*mailer.flet*")
    points_to(entry, "send()", "fake.flet", 2, "*fake.flet*")
    points_to(entry, "send}", "fake.flet", 2, "fun send(): Int")
    points_to(entry, "mailer.", "fake.flet", 1, "*fake.flet*")
    points_to(entry, "mailer =", "mailer.flet", 1, "*mailer.flet*")
    points_to(entry, "fake }", "fake.flet", 1, "*fake.flet*")
    points_to("inner/main.flet", "send()", "inner/mailer.flet", 1, "*mailer.flet*")
    h = program.hover(entry, "replace", delta=2)
    c.check("hover explains the scope of a test replacement", "same project" in h and "signatures" in h, h)
    for prefix, wanted in [("rep", "replace"), ("replace{", "mailer"), ("replace { mailer = ", "fake"),
                           ("replace { other = fake, ", "mailer"), ("replace { mailer = mocks.", "one")]:
        program.edit(entry, prefix + "\n" + ordinary)
        trigger = prefix[-1] if prefix[-1] in "{ ." else None
        context = {"triggerKind": 2, "triggerCharacter": trigger} if trigger else {"triggerKind": 1}
        result = program.ask("completion", entry, prefix, delta=len(prefix), context=context) or {}
        got = labels(result.get("items", []))
        c.check("only project modules in a test header: " + prefix, wanted in got and "inner.mailer" not in got, got)
    program.edit(entry, test.replace("fake", "mocks.one"))
    points_to(entry, "one }", "mocks/one.flet", 1, "*one.flet*")
    points_to(entry, "send()", "mocks/one.flet", 2, "*one.flet*")
    for explicit in [test.replace("{send};", "{send} from mailer;"), "use mailer mailer;\n" + test]:
        program.edit(entry, explicit)
        points_to(entry, "send()", "mailer.flet", 1, "*mailer.flet*")
    program.edit(entry, test.replace("import mailer.{send};", "include mailer as m;").replace("print(send", "print(m.send"))
    points_to(entry, "send()", "fake.flet", 2, "*fake.flet*")
    program.edit(entry, test.replace("import mailer.{send};", "import mailer as m;").replace("print(send", "print(m.send"))
    d = program.errors_now(entry)
    c.check("a module alias follows the test replacement", d == [], d)
    points_to(entry, "send()", "fake.flet", 2, "fun send(): Int")
    c.check("the alias offers the replacement's members", "send" in labels(program.complete(entry, "m.|", ".")))
    renamed = program.rename(entry, "m.send", "mail")
    c.check("renaming a module alias changes its declaration and its use", renamed == {entry: 2} and
            "import mailer as mail;" in program.texts[entry] and "mail.send()" in program.texts[entry], renamed)
    program.edit(entry, test)
    program.open("fake.flet")
    program.edit("fake.flet", "\n" + fake.replace("send()", "send(count: Int)").replace("return 2", "return count"))
    points_to(entry, "send()", "fake.flet", 3, "count: Int")
    d = program.errors_now(entry)
    c.check("an unsaved edit of the provider breaks the test's import contract", "FLET1764" in (d or []), d)
    points_to("main.flet", "send()", "mailer.flet", 1, "*mailer.flet*")
    program.edit(entry, ordinary)
    points_to(entry, "send()", "mailer.flet", 1, "*mailer.flet*")
    for name, after in [("main.flet", ""), (entry, "import mailer.{send};")]:
        items = labels(program.offered(name, after, "\nrep|\n"))
        c.check("replace is offered only at the head of a test: " + name, "replace" not in items, items)
    d = program.shown(entry, program.edit(entry, test.replace("mailer =", "maielr =")))
    c.check("an unused replacement is underlined at the role", any(e[:3] == ("FLET1763", 1, "maielr") for e in d or []), d)
    program.client.stop()


def check_result_profile(c, frog, work):
    """The built-in profile, its diagnostics and the fixes carried by the server's own diagnostics."""
    pad = "project.pad"
    save = "fun save(): Result<Int, String> { return Ok(1); }\n"
    name = "save.flet"
    program = Program(frog, work, "results", {
        pad: "project results {\n    include std\n    features { flint.results = [declarative] }\n}\n",
        name: save + "fun run(): Result<Int, String> {\n    save();\n    return Ok(1);\n}\n",
    })
    program.open(pad)
    h = program.hover(pad, "flint.results", delta=8)
    c.check("project.pad: flint.results explains FLINT1006", "FLINT1006" in h and "Result" in h, h)
    manifest = program.texts[pad]
    program.edit(pad, manifest.replace("flint.results = [declarative]", ""))
    for needle, typed, wanted in [("features { ", "|", "flint.results"), ("features { ", "flint.|", "results"),
                                  ("project results {", " |", None)]:
        items = program.offered(pad, needle, typed)
        writes = {i["label"]: i.get("insertText") for i in items}
        c.check("project.pad completion after " + needle + typed,
                (writes.get(wanted) == wanted + " = [declarative]" if wanted else "flint.results" not in writes), writes)
    program.edit(pad, 'project choices {\n    include ".env" using interop.env as settings\n'
                 '    const mode = settings.MODE ?? "dev"\n    startup = if (mode == "prod") "release.flet" else "dev.flet"\n}\n')
    h = program.hover(pad, "interop.env", delta=9)
    c.check("project.pad: reader hover explains the grant", "FROG_PAD_ROOT" in h, h)
    h = program.hover(pad, "settings.MODE", delta=3)
    c.check("project.pad: binding hover describes the alias", "Manifest data" in h, h)
    labels = {i["label"] for i in program.offered(pad, "startup = ", "|")}
    c.check("project.pad: offer preceding names without reading files", labels == {"settings", "mode"}, labels)
    labels = {i["label"] for i in program.offered(pad, "using interop.", "|")}
    readers = {"env", "ini", "json", "toml", "yaml"}
    c.check("project.pad: offer bounded readers", labels == readers, labels)
    program.edit(pad, 'project choices {\n    import "policy.flet" as policy\n'
                 '    import "build.json" using interop.json as paths\n    startup = policy.entry(paths.dev)\n}\n')
    h = program.hover(pad, "interop.json", delta=9)
    c.check("project.pad: import reader hover explains the grant", "FROG_PAD_ROOT" in h, h)
    h = program.hover(pad, "policy.entry", delta=2)
    c.check("project.pad: import policy hover", "Manifest policy" in h, h)
    labels = {i["label"] for i in program.offered(pad, "startup = ", "|")}
    c.check("project.pad: import names without input access", labels == {"policy", "paths"}, labels)
    labels = {i["label"] for i in program.offered(pad, "using interop.", "|")}
    c.check("project.pad: import readers", labels == readers, labels)
    for reader in ["ini", "toml", "yaml"]:
        program.edit(pad, 'project choices {\n    import "not-present" using interop.' + reader +
                     ' as config\n    startup = config.paths["release-file"]\n}\n')
        h = program.hover(pad, "interop." + reader, delta=9)
        c.check("project.pad: " + reader + " hover explains the grant", "FROG_PAD_ROOT" in h, h)
    program.edit(pad, manifest)
    for text, code, edit, preferred in [(None, "FLINT1006", "save()?;", False),
                                        (save + "var _ = save();\nvar _ = save();\n", "FLET1201", "_ = save();", True),
                                        (save + "const _ = save();\nvar _ = save();\n", "FLET1201", None, False)]:
        since = program.open(name) if text is None else program.edit(name, text)
        found = program.client.diagnostics(program.uri(name), since) or []
        ds = [d for d in found if d["code"] == code]
        actions = program.client.request("textDocument/codeAction", {"textDocument": {"uri": program.uri(name)},
            "range": ds[0]["range"] if ds else {}, "context": {"diagnostics": ds}}).get("result") or []
        edits = [(e["newText"], a.get("isPreferred", False)) for a in actions for e in
                 a.get("edit", {}).get("changes", {}).get(program.uri(name), [])]
        c.check("%s: %s" % (code, edit or "no assignment to const _"), len(ds) == 1 and
                ((edit, preferred) in edits if edit else not edits), (found, edits))
    program.client.stop()


def check_manifest_isolation(c, frog, work):
    """Even a grant inherited by the server must leave both kinds of manifest input unopened."""
    pad, main = "project.pad", "main.flet"
    manifest = '''project choices {
    include std
    sources = "src"
    include "settings.json" using interop.json as paths
    import "policy.flet" as policy
    startup = policy.entry(paths.dev)
}
'''
    source = "import values.{number};\nprint(number());\n"
    folder = pathlib.Path(work, "cases", "manifest-inputs").resolve()
    folder.mkdir(parents=True)
    # A blocking read cannot silently pass this test. On platforms without FIFOs,
    # missing inputs would invalidate the manifest and lose the sources directory.
    if hasattr(os, "mkfifo"):
        for name in ("settings.json", "policy.flet"):
            os.mkfifo(folder / name)
    env = server_env(work)
    env["FROG_PAD_ROOT"] = str(folder)
    program = Program(frog, work, folder.name, {
        pad: manifest, main: source, "src/values.flet": "export fun number(): Int { return 7; }\n",
    }, env=env)
    try:
        errors = program.errors(main, program.open(main), timeout=10)
        if not c.check("project.pad: check a source without opening data or policy files", errors == [], errors):
            return
        hits = program.ask("definition", main, "number()", delta=2)
        c.check("project.pad: navigation uses the declared sources folder",
                len(hits or []) == 1 and same_uri(hits[0]["uri"], program.uri("src/values.flet")), hits)
        program.open(pad)
        bad = manifest.replace("policy.entry(paths.dev)", "policy.entry(")
        errors = program.errors(pad, program.edit(pad, bad), timeout=10)
        c.check("project.pad: malformed expression still has a syntax diagnostic", "FLET1522" in (errors or []), errors)
        errors = program.errors(pad, program.edit(pad, manifest), timeout=10)
        c.check("project.pad: correcting the expression clears the diagnostic", errors == [], errors)
        errors = program.errors(main, program.edit(main, source + 'Int x = "wrong";\n'), timeout=10)
        c.check("project.pad: source diagnostics survive an unsaved manifest", errors == ["FLET1215"], errors)
    finally:
        program.client.stop(timeout=2)


def check_places(c, frog, work):
    """A file of a subfolder, a program for the JVM, functions that share a name, declarations a comment speaks of, packages."""
    rules = "using interop.c;\n\nimport pond.{step}\n\nexport fun two(): Int {\n    return step(2);\n}\n"
    for folder, extra in (("in a project", {"project.pad": "name rules\n"}), ("without a project", {})):
        program = Program(frog, work, "subfolder " + folder, {**extra, "pond.h": "int step(int a);\n", "game/rules.flet": rules,
                                                              "main.flet": "import game.rules.{two}\nprint(two());\n"})
        d = program.errors("game/rules.flet", program.open("game/rules.flet"))
        h = program.hover("game/rules.flet", "step(2", 0, 1)
        c.check("a file of a subfolder, %s: its imports start where its program's do" % folder, d == [] and "fun step" in h, (d, h))
        d = program.errors("game/rules.flet", program.edit("game/rules.flet", rules.replace("pond", "lake")))
        c.check("a file of a subfolder, %s: a module that is nowhere is an error" % folder, "FLET1302" in (d or []), d)
        program.client.stop()

    program = Program(frog, work, "headed", {"jvm.flet": 'target jvm\n\nprint(fall_speed(2.0));\nInt x = "a";\n', "web.flet": 'target web\n\nInt x = "a";\n'})
    d = program.errors("jvm.flet", program.open("jvm.flet"))
    c.check("a program headed `target jvm` is checked for it", d is not None and set(d) == {"FLET1204", "FLET1215"}, d)
    d = program.errors("web.flet", program.open("web.flet"))
    c.check("a program headed `target web` is checked for it", d == ["FLET1215"], d)
    program.client.stop()

    main = ('using interop.c;\nusing interop.java;\nusing interop.python;\nusing interop.rust;\n\nimport world.{Body, moved}\nimport Tool.{Tool, LocalDate}\nimport app.{make_user}\nimport shapes.{area}\n\n'
            'Body b = moved(Body(x: 1.0, y: 2.0), dt: 0.5);\nprint(Tool.put("x", 2));\nprint(Tool.put("x"));\nTool tool = Tool("n", 4);\n'
            'print(tool.opened().plusDays(1));\nprint(Tool.scaled(3, 4));\n')
    program = Program(frog, work, "places", {
        "world.h": WORLD_H, "Tool.java": TOOL_JAVA, "app/__init__.py": "from app.models import make_user\n", "app/models.py": "def make_user() -> str:\n    return 'a'\n",
        "shapes/Cargo.toml": '[package]\nname = "shapes"\nversion = "0.1.0"\nedition = "2021"\n', "shapes/src/lib.rs": "mod inner;\npub fn area(a: f64) -> f64 {\n    a\n}\n",
        "shapes/src/inner.rs": "pub fn deep() {}\n", "main.flet": main})
    program.errors("main.flet", program.open("main.flet"))
    p = program.places("definition", "main.flet", "Body b", 0, 1)
    c.check("definition of a struct whose name ends it: that name, not the comment", p == [("world.h", 6, "Body")], p)
    p = program.places("definition", "main.flet", "dt: 0.5", 0, 1)
    c.check("definition of an argument's name: the parameter, not the comment", p == [("world.h", 10, "dt")], p)
    h = program.hover("main.flet", 'put("x", 2', 0, 1)
    p = program.places("definition", "main.flet", 'put("x", 2', 0, 1)
    c.check("a call with two arguments: hover and definition are of the function that takes two", "Two." in h and "b: Int32" in h and p[0][1] == 17, (h, p))
    h = program.hover("main.flet", 'put("x")', 0, 1)
    c.check("a call with one argument: hover is of the function that takes one", "One." in h, h)
    s = program.ask("signatureHelp", "main.flet", '"x", 2', 0, 5) or {}
    shown = (s.get("signatures") or [{}])[s.get("activeSignature", 0)].get("label", "")
    c.check("signature help shows the function that has the argument being written", "b: Int32" in shown and s.get("activeParameter") == 1, s)
    s = program.ask("signatureHelp", "main.flet", '("n", 4)', 0, 2) or {}
    c.check("signature help of a Java class: its constructors only", [x["label"] for x in s.get("signatures") or []] == ["Tool(name: String, size: Int32)"], s)
    h = program.hover("main.flet", "plusDays", 0, 1)
    p = program.places("definition", "main.flet", "plusDays", 0, 1)
    c.check("a method of a class of the JDK: the class's name, and no place", "java.time.LocalDate" in h and p == [], (h, p))
    ofClass = labels(program.complete("main.flet", "Tool.|"))
    ofObject = labels(program.complete("main.flet", "tool.|"))
    c.check("completion after a class: its static members", "put" in ofClass and "opened" not in ofClass and "foreign" not in ofClass, ofClass)
    c.check("completion after an object: its methods", "opened" in ofObject and "put" not in ofObject, ofObject)
    modules = labels(program.complete("main.flet", "import |"))
    c.check("completion offers a package by its folder, not its files", "app" in modules and "shapes" in modules and not [m for m in modules if "__init__" in m or m.startswith("shapes.")], modules)
    program.errors("main.flet", program.edit("main.flet", main))
    program.open("Tool.java", language="java")
    d = program.errors("main.flet", program.edit("Tool.java", TOOL_JAVA.replace("scaled(int count, int by) {", "scaled(int co")), 2)
    h = program.hover("main.flet", "scaled(3", 0, 1)
    c.check("Java's parameters being typed: the method stays as it was", d in (None, []) and "count: Int32, by: Int32" in h, (d, h))
    program.client.stop()

    program = Program(frog, work, "hidden maker", {"Tool.java": TOOL_JAVA, "main.flet": "using interop.java;\n\nimport Tool.{Tool}\n\nTool t = Tool.foreign(null);\n"})
    d = program.errors("main.flet", program.open("main.flet"))
    c.check("the constructor made for the classes of a class cannot be called", d == ["FLET1438"], d)
    program.client.stop()

    program = Program(frog, work, "python names", {"main.flet": 'import python "re" as re, "csv" as csv\n\nprint(re.IGNORECASE);\nprint(csv.QUOTE_ALL);\nprint(re.compile("a"));\n'})
    program.errors("main.flet", program.open("main.flet"))
    for name in ("IGNORECASE", "QUOTE_ALL", "compile"):
        found = program.client.request("textDocument/definition", {"textDocument": {"uri": program.uri("main.flet")},
                                                                   "position": position_of(program.texts["main.flet"], name, 0, 1)}).get("result") or []
        found = found if isinstance(found, list) else [found]
        lines = [read_text(path_of(f["uri"])).split("\n")[f["range"]["start"]["line"]] for f in found]
        c.check("definition of %s of a module of Python: a line that declares it, or none" % name,
                all(re.match(r"\s*(def |class |from |import |.*import )?.*\b%s\b" % name, one) and '"' not in one.split(name)[0] for one in lines), lines)
    program.client.stop()


def check_life(c, frog, work):
    """Files edited, saved, made and removed under an open program, and the errors of the files of other languages."""
    main = "using interop.c;\n\nimport physics.{step, Vec2}\nimport util.{increase}\n\nvar speed = Vec2(x: 0.0, y: 0.0);\nprint(step(speed, ref speed, 0.5).x);\nprint(increase(1));\n"
    program = Program(frog, work, "life", {"physics.h": PHYSICS, "util.flet": UTIL, "main.flet": main,
                                           "signal.flet": UTIL, "probe.flet": "import signal.{increase}\nprint(increase(1));\n"})
    d = program.errors("main.flet", program.open("main.flet"))
    c.check("the program that is open: no diagnostic", d == [], d)

    def runs():
        return (program.client.request("froglet/introspect/analysis", {"uri": program.uri("main.flet")}).get("result") or {}).get("runs")

    before = runs()
    program.open("physics.h", language="c")
    c.check("physics.h opened as it is on the disk: the program is not checked again", runs() == before, (before, runs()))
    d = program.errors("main.flet", program.edit("physics.h", PHYSICS.replace("double dt)", "double dt, int times)")))
    c.check("a parameter more in physics.h, not saved: the call has an error", d == ["FLET1205"], d)
    program.errors("main.flet", program.edit("physics.h", PHYSICS))
    since = program.edit("physics.h", PHYSICS.replace("double dt);", "dou"))
    d = program.errors("main.flet", since, 2)
    h = program.hover("main.flet", "step(speed", 0, 1)
    c.check("physics.h in the middle of an edit: the last interface that read stays", d in (None, []) and "dt: Float" in h, (d, h))
    program.write("physics.h", program.texts["physics.h"])
    since = program.client.mark()
    program.client.notify("textDocument/didSave", {"textDocument": {"uri": program.uri("physics.h")}})
    d = program.errors("main.flet", since)
    c.check("saved so: the error shows", d == ["FLET1391"], d)
    d = program.errors("main.flet", program.edit("physics.h", "\n\n" + PHYSICS))
    c.check("mended, two lines lower: no error, and the definition follows", d == []
            and program.places("definition", "main.flet", "step(speed", 0, 1) == [("physics.h", 16, "step")], d)
    program.write("physics.h", PHYSICS)
    program.close("physics.h")
    program.errors("main.flet", program.edit("main.flet", main + "\n"))
    os.remove(program.path("physics.h"))
    d = program.errors("main.flet", program.tell("physics.h", 3))
    c.check("physics.h removed: the import has an error", d == ["FLET1302"], d)
    program.write("physics.h", PHYSICS)
    d = program.errors("main.flet", program.tell("physics.h", 1))
    c.check("physics.h made: the program is right again", d == [], d)
    d = program.errors("probe.flet", program.open("probe.flet"))
    c.check("the independent import starts clean", d == [], d)
    before = runs()
    program.write("other.py", "x = 1\n")
    program.tell("other.py", 1)
    # Requests can overtake queued checks. Wait for a later watched change to reach diagnostics first.
    program.write("signal.flet", UTIL.replace("by: Int = 1", "by: Int"))
    d = program.errors("probe.flet", program.tell("signal.flet", 2))
    c.check("a later watched import has been checked", d == ["FLET1205"], d)
    after = runs()
    c.check("a file the program does not name: it is not checked again", before is not None and after == before, (before, after))
    program.close("probe.flet")
    os.rename(program.path("physics.h"), program.path("Physics.h"))
    d = program.errors("main.flet", program.tell("Physics.h", 1))
    c.check("the imported header changes case", d == ["FLET1302"], d)
    os.rename(program.path("Physics.h"), program.path("physics.h"))
    d = program.errors("main.flet", program.tell("physics.h", 1))
    c.check("restoring the spelling clears the import error", d == [], d)
    program.errors("util.flet", program.open("util.flet"))
    d = program.errors("main.flet", program.edit("util.flet", UTIL.replace("by: Int = 1", "by: Int")))
    c.check("an imported Froglet file edited, not saved: the program is checked again", d == ["FLET1205"], d)
    d = program.errors("main.flet", program.close("util.flet"))
    c.check("closed without saving: the file on the disk is what counts", d == [], d)

    # Errors of a header, in it and at the import.
    program.write("odd.h", '#include "nowhere.h"\nint known(int a);\nint log_all(const char *format, ...);\n')
    program.write("odd.flet.txt", "")
    program.write("uses.flet", "using interop.c;\nimport odd.{known, log_all}\nimport odd.{Known}\nprint(known(1));\n")
    since = program.open("uses.flet")
    found = program.client.diagnostics(program.uri("uses.flet"), since) or []
    c.check("a header that includes a missing one: said at the import, and in the header",
            any(d["code"] == "FLET1397" and d["range"]["start"] == {"line": 1, "character": 7} and "odd.h:1" in d["message"]
                and d["relatedInformation"][0]["location"]["uri"].endswith("odd.h") for d in found)
            and program.errors("odd.h", since) == ["FLET1397"], found)
    left_out = next((d for d in found if d["code"] == "FLET1391"), {})
    c.check("a name that cannot be used: the error on the name, with the place where C declares it", left_out.get("range", {}).get("start") == {"line": 1, "character": 19}
            and left_out["relatedInformation"][0]["location"]["range"]["start"] == {"line": 2, "character": 4}, left_out)
    other_case = next((d for d in found if d["code"] == "FLET1306"), {})
    c.check("a name in another case: the help says the right one", "`known`" in other_case.get("message", "") and "import odd.{known};" not in other_case, other_case)
    program.write("app.css", "body { margin: 0 }\n\n.card-title { color: red }\n")
    program.write("styled.flet", 'include "app.css" as css;\nprint(css.cardTitle == null);\n')
    program.open("styled.flet")
    r = program.places("definition", "styled.flet", "css.cardTitle", 0, 5)
    c.check("definition of a style of an included CSS file: its rule", r == [("app.css", 3, "card-title")], r)
    program.write("wants.flet", "print(world_new() == null);\n")
    found = program.client.diagnostics(program.uri("wants.flet"), program.open("wants.flet")) or []
    actions = program.client.request("textDocument/codeAction", {"textDocument": {"uri": program.uri("wants.flet")}, "range": found[0]["range"] if found else {},
                                                                 "context": {"diagnostics": found}}).get("result") or []
    c.check("codeAction on a name that a header beside the program declares: its import, and the line that announces C", "Import 'physics.world_new'" in [a["title"] for a in actions]
            and "using interop.c;" in json.dumps(actions), (found, actions))
    program.write("silent.flet", "import physics.{step}\nprint(1);\n")
    found = program.client.diagnostics(program.uri("silent.flet"), program.open("silent.flet")) or []
    actions = program.client.request("textDocument/codeAction", {"textDocument": {"uri": program.uri("silent.flet")}, "range": found[0]["range"] if found else {},
                                                                 "context": {"diagnostics": found}}).get("result") or []
    c.check("codeAction on an import whose language is not announced: the line that announces it, preferred", [d["code"] for d in found] == ["FLET1399"]
            and any(a.get("isPreferred") and "using interop.c;\\nimport physics.{step}" in json.dumps(a["edit"]) for a in actions), (found, actions))
    contract = "/// The square root.\nnative fun sqrt(value: Number): Float;\nnative type Window {\n    native property title: String;\n}\n"
    program.write("math.fleti", contract)
    since = program.open("math.fleti", language="froglet-interface")
    c.check("an open contract (.fleti) is not compiled: no false error", program.errors("math.fleti", since, 1.5) in (None, []))
    program.client.stop()


# One function in each language that frog may call: its file, its name, what the file holds.
SQUARES = {
    "C": ("shapes.h", "side_of", "/** The side of a square. */\ndouble side_of(double area);\n"),
    "Rust": ("shapes.rs", "side_of", "/// The side of a square.\npub fn side_of(area: f64) -> f64 {\n    area.sqrt()\n}\n"),
    "Python": ("shapes.py", "side_of", 'def side_of(area: float) -> float:\n    """The side of a square."""\n    return area ** 0.5\n'),
    "Java": ("Shapes.java", "sideOf", "public class Shapes {\n    /** The side of a square. */\n    public static double sideOf(double area) {\n"
                                      "        return Math.sqrt(area);\n    }\n}\n"),
    "C#": ("Shapes.cs", "SideOf", "public static class Shapes\n{\n    /// <summary>The side of a square.</summary>\n"
                                  "    public static double SideOf(double area) => System.Math.Sqrt(area);\n}\n"),
    "TypeScript": ("shapes.ts", "sideOf", "/** The side of a square. */\nexport function sideOf(area: number): number {\n  return Math.sqrt(area);\n}\n"),
}


def check_languages(c, frog, work):
    """The same answers whatever the language: the type and the comment of a function, its place, an edit that takes it away."""
    for language, (file, function, text) in SQUARES.items():
        module = file.split(".")[0]
        program = Program(frog, work, "square in " + language.replace("#", "sharp"),
                          {file: text, "main.flet": "using interop.%s;\n\nimport %s.{%s}\n\nprint(%s(4.0));\n" % (language.lower().replace("#", "sharp"), module, function, function)})
        said = subprocess.run([frog, "doc", file], cwd=program.folder, env=server_env(work), capture_output=True, text=True).stdout
        if "does not call yet" in said:
            print("     skip %s: this frog does not call it" % language)
            program.client.stop()
            continue
        d = program.errors("main.flet", program.open("main.flet"))
        h = program.hover("main.flet", function + "(", 0, 1)
        p = program.places("definition", "main.flet", function + "(", 0, 1)
        items = [(i["label"], i["detail"]) for i in program.complete("main.flet", "import %s.{|}" % module, "{")]
        program.open(file, language=language.lower())
        program.errors_now("main.flet")
        gone = program.errors("main.flet", program.edit(file, text.replace(function, function + "2")))
        back = program.errors("main.flet", program.edit(file, text))
        line = text[:text.index(function)].count("\n") + 1
        c.check("%s: hover, definition, completion and an edit not saved, on a function of %s" % (language, file),
                d == [] and "fun %s(area: Float): Float" % function in h and "The side of a square." in h and p == [(file, line, function)]
                and items[:1] == [(function, "(area: Float): Float")] and gone == ["FLET1306"] and back == [], (d, h, p, items[:2], gone, back))
        program.client.stop()


CART_TS = """import { round } from "./money-text.ts";

/** A line of a cart. */
export class Line {
  name: string;
  price: number;
  constructor(name: string, price: number) {
    this.name = name;
    this.price = price;
  }
}

/** What the lines cost. */
export function total(lines: Line[]): string {
  return round(lines.reduce((sum, line) => sum + line.price, 0));
}

export const currency = "EUR";
"""

MONEY_TS = """/** Two decimals. */
export function round(amount: number): string {
  return `${Math.round(amount * 100) / 100}`;
}
"""


def check_typescript(c, frog, work):
    """A .ts beside a .flet: Froglet's own compiler compiles it, so its mistakes are shown in it, at their places."""
    main = 'using interop.typescript;\n\nimport cart.{Line, total, currency}\nimport money_text.{round}\n\nprint(total([Line("tea", 4.5)]) + currency);\nprint(round(2.0));\n'
    program = Program(frog, work, "typescript", {"cart.ts": CART_TS, "money-text.ts": MONEY_TS, "types.d.ts": "export type Id = string;\n", "main.flet": main})
    d = program.errors("main.flet", program.open("main.flet"))
    c.check("two .ts files, one reading the other, imported by a program: no diagnostic", d == [], d)
    h = program.hover("main.flet", "total([", 0, 1)
    c.check("hover on a function of cart.ts: its type, its comment, its file", "fun total(lines: List<Line>): String" in h and "What the lines cost." in h and "*cart.ts*" in h, h)
    p = program.places("definition", "main.flet", "total([", 0, 1)
    c.check("definition of a function: its name in cart.ts", p == [("cart.ts", 14, "total")], p)
    p = program.places("definition", "main.flet", "Line(\"", 0, 1)
    c.check("definition of a class: in cart.ts, its name or its constructor", p != [] and p[0][:2] in (("cart.ts", 4), ("cart.ts", 7)), p)
    p = program.places("definition", "main.flet", "round(2", 0, 1)
    c.check("definition of a function that cart.ts reads too: in the file that declares it", p == [("money-text.ts", 2, "round")], p)
    items = labels(program.complete("main.flet", "import cart.{|}", "{"))
    c.check("completion in import cart.{ }: what cart.ts exports, and not what it imports", sorted(items) == ["Line", "currency", "total"], items)
    items = [(i["label"], i["detail"]) for i in program.complete("main.flet", "import |", " ")]
    c.check("completion after import: the .ts files, a `-` written `_`, and no .d.ts",
            ("cart", "cart.ts, TypeScript") in items and ("money_text", "money-text.ts, TypeScript") in items and not any("types" in one for one, _ in items), items[:6])
    r = program.rename("main.flet", "total([", "sum", 0, 1)
    c.check("rename of a function of cart.ts from Froglet is refused, saying where", "cart.ts, a TypeScript file" in str(r), r)
    program.open("cart.ts", language="typescript")
    since = program.edit("cart.ts", CART_TS.replace("  return round(", "  return lines.length; round("))
    found = program.client.diagnostics(program.uri("cart.ts"), since, 60) or []
    c.check("a mistake in cart.ts, not saved: shown in cart.ts, at its line", [(e["code"], e["range"]["start"]["line"] + 1) for e in found][:1] == [("FLET1362", 15)], found)
    since = program.edit("cart.ts", CART_TS)
    d = (program.errors("main.flet", since), program.errors("cart.ts", since))
    c.check("the mistake taken back: none is left", d == ([], []), d)
    d = program.errors("main.flet", program.edit("main.flet", main.replace("currency}", "currency, missing}")))
    c.check("a name that cart.ts does not export: an error at the import", d == ["FLET1306"], d)
    files = sorted(os.path.relpath(os.path.join(folder, name), program.folder).replace(os.sep, "/") for folder, _, names in os.walk(program.folder) for name in names)
    c.check("no file is written beside them", files == ["cart.ts", "main.flet", "money-text.ts", "types.d.ts"], files)
    program.client.stop()


# What a language has without a file of the project: the program, a member that it calls, what is said of the member, what is
# typed, and a member that is then offered.
NAMED = {
    "Java": ('import java "java.util.UUID";\nimport java "java.time.LocalDate";\n\nvar id = UUID.fromString("0f8fad5b-d9cb-469f-a165-70867728950e");\n'
             "print(id.version());\nprint(LocalDate.of(2026, 12, 22).plusDays(10).toString());\n", "plusDays", "fun plusDays(", "LocalDate.of(2026, 1, 1)", "plusWeeks"),
    "C#": ('import csharp "System.Text.StringBuilder";\n\nvar made = StringBuilder();\nmade.Append("x");\nprint(made.ToString());\n',
           "Append", "fun Append(", "made", "Insert"),
    "Python": ('import python "math";\n\nprint(math.sqrt(4.0));\n', "sqrt", "fun sqrt(", "math", "floor"),
}


TILL_FGRAM = r'''// Sums of prices: every word is the grammar's, and Froglet is not seen.
language till {
    version = "0.1.0"
    forms = module
    start = File
}

tokens {
    skip  ws     = /[ \t\r\n]+/
    skip  note   = /#[^\n]*/             as comment
    keywords "item" "define" "as" "let" "give" "end" as keyword
    token INT    = "Int"                as type
    token NUMBER = /[0-9]+/              as number
    token NAME   = /[a-z][A-Za-z0-9]*/   as variable
    token KIND   = /[A-Z][A-Za-z0-9]*/   as type
    token LPAREN = "("
    token RPAREN = ")"
    token COMMA  = ","
    token COLON  = ":"
    token DOT    = "."
    token IS     = "="
    token PLUS   = "+"                   as operator
}

rules {
    File     = parts:(Item / Function)* EOF
    Item     = "item" name:KIND "(" fields:Field ("," fields:Field)* ")"
    // What a program calls.
    Function = "define" name:NAME "(" (fields:Field ("," fields:Field)*)? ")" "as" type:Type steps:Let* "give" value:Sum "end"
    Field    = name:NAME ":" type:Type
    Type     = INT / KIND
    Let      = "let" name:NAME "=" value:Sum
    Sum      = Add / Value
    Add      = left:Value "+" right:Sum
    Value    = Call / Member / NUMBER / NAME
    Call     = name:NAME "(" (values:Sum ("," values:Sum)*)? ")"
    Member   = owner:NAME "." name:NAME
}

lower {
    File     = """{each parts sep "\n"}"""
    Item     = """export record {name} { {each fields sep ", "} }"""
    Function = """
        export fun {name}({each fields sep ", "}): {type} {
            {each steps sep "\n"}
            return {value};
        }
    """
    Field    = "{name}: {type}"
    Let      = "var {name} = {value};"
    Add      = "({left} + {right})"
    Call     = """{name}({each values sep ", "})"""
    Member   = "{owner}.{name}"
}
'''

TALE_FGRAM = r'''// Rooms and the doors between them, with Froglet in the braces.
language tale {
    version = "0.1.0"
    forms = module
    start = Tale
}

tokens {
    skip  ws      = /[ \t]+/
    skip  note    = /#[^\n]*/          as comment
    token NEWLINE = /\r?\n/
    keywords "tale" "room" "door" "says" "end" as keyword
    token NAME    = /[a-z][a-z0-9]*/   as variable
    token LPAREN  = "("                push froglet.parameters until ")"
    token RPAREN  = ")"
    token OPEN    = "{"                push froglet.expression until "}"
    token CLOSE   = "}"
}

rules {
    Tale = NEWLINE* "tale" name:NAME LPAREN params:froglet.parameters RPAREN NEWLINE (NEWLINE / rooms:Room)* EOF
           @scope(file)
    Room = "room" name:NAME NEWLINE (NEWLINE / lines:Line)* "end" NEWLINE?
           @define(room, name, unique)
           @node(outline: name, symbol: function, fold)
    Line = Door / Says
    Door = "door" target:NAME NEWLINE
           @ref(room, target)
    Says = "says" OPEN text:froglet.expression CLOSE NEWLINE

    recover Line until NEWLINE
}

lower {
    Tale = """
        export enum {name:pascal}Room { {each rooms.name sep ", "} }

        export fun {name}({params}): List<String> {
            List<String> __said = [];
            {each rooms sep "\n"}
            return __said;
        }
    """
    Room = """{each lines sep "\n"}"""
    Door = "__said.add(str({Tale.name:pascal}Room.{target}));"
    Says = "__said.add({text: String});"
}
'''

PRICES = """# One thing on a shelf.
item Article(cost: Int, count: Int)

# What some articles cost,
# before any discount.
define total(article: Article, extra: Int) as Int
    let sum = twice(article.cost) + extra
    give sum + article.count
end

define twice(n: Int) as Int
    give n + n
end
"""

INN = """# A short tale.
tale inn(guest: String, coins: Int)

# Where everyone comes in.
room hall
    says {"Welcome, " + guest}
    door cellar
end

room cellar
    says {if (coins > 2) "Wine." else "Water."}
    door hall
end
"""

SHOP = """include "prices.till" as prices;
include "inn.tale" as inn;

var bread = prices.Article(cost: 3, count: 2);
print(prices.total(bread, 1));
print(inn.inn("Ada", bread.count));
print(inn.InnRoom.hall);
"""


def check_language_selectors(c, frog, work):
    """Two files in the same folder with the same suffix require different readers, even within one request."""
    manifest = '''project shop {
    include std
    languages {
        "stories/prices.txt", "stories/*.bill" = "till.fgram"
        "stories/**/*.txt" = "tale.fgram"
        "*.txt", till = "till.fgram"
    }
}
'''
    program = Program(frog, work, "selectors", {
        "project.pad": manifest, "till.fgram": TILL_FGRAM, "tale.fgram": TALE_FGRAM,
        "stories/prices.txt": PRICES, "stories/inn.txt": INN, "stories/sub/inn.txt": INN,
        "outside.txt": PRICES, "outside.bill": "unrelated", "unmapped.bill": "unrelated", "stories/one.bill": PRICES,
        "consumer.flet": "import outside.{twice}\nprint(twice(21));\n",
        "main.flet": SHOP.replace("prices.till", "stories/prices.txt").replace("inn.tale", "stories/inn.txt")})
    try:
        known = program.client.request("froglet/languages", {}).get("result") or {}
        matches = {row["id"]: row["match"] for row in known.get("languages", [])}
        registrations = [r for msg in program.client.server_requests if msg["method"] == "client/registerCapability"
                         for r in msg["params"]["registrations"]]
        watches = [w["globPattern"] for r in registrations for w in r["registerOptions"].get("watchers", [])]
        sync = [s["pattern"] for r in registrations if r["method"] == "textDocument/didOpen"
                for s in r["registerOptions"]["documentSelector"]]
        for kind, globs in [("watch", watches), ("open", sync)]:
            c.check("path mapping: " + kind + " only the selected directory",
                    any(g.endswith("/stories/*.[bB][iI][lL][lL]") for g in globs)
                    and not any("bill" in g for g in globs), globs)
        c.check("workspace languages: extension defaults and path selectors stay separate",
                set(matches.get("till", {}).get("extensions", [])) == {".till", ".txt"}
                and set(matches["till"]["patterns"]) == {"stories/prices.txt", "stories/*.bill"}
                and matches.get("tale", {}).get("patterns") == ["stories/**/*.txt"]
                and not matches["tale"]["extensions"], matches)
        for name, expected in [("outside.bill", False), ("stories/one.bill", True), ("stories/sub/a.bill", False),
                               ("stories/inn.txt", True), ("stories/prices.txt", True), ("outside.txt", True)]:
            result = program.client.request("froglet/documentLanguage", {"uri": program.uri(name)}).get("result")
            c.check("document language of " + name, result == {"workbench": expected}, result)
        for name in ("main.flet", "stories/inn.txt", "stories/prices.txt", "stories/sub/inn.txt", "outside.txt"):
            errors = program.errors(name, program.open(name))
            c.check("path mapping: " + name, errors == [], errors)
        for needle, delta, shown in [("prices.total", 8, "fun total("), ("inn.InnRoom.hall", 6, "enum InnRoom")]:
            hover = program.hover("main.flet", needle, 0, delta)
            c.check("hover across mappings: " + needle, shown in hover, hover)
        # All three documents stay open and keep their suffix. The exact match moves to the other file,
        # and the nested file falls back to the extension default when the folder stops being recursive.
        changed = manifest.replace("stories/prices.txt", "stories/inn.txt").replace("stories/**/*.txt", "stories/*.txt")
        for text, restored in [(changed, False), (manifest, True)]:
            program.write("project.pad", text)
            since = program.tell("project.pad", 2)
            stage = "restored" if restored else "changed"
            for name, word in [("stories/prices.txt", "item"), ("stories/inn.txt", "tale"), ("stories/sub/inn.txt", "tale")]:
                shown = program.shown(name, since)
                syntax = [d[:3] for d in shown or [] if d[0] == "FLW1002"]
                c.check(stage + " selector: " + name, shown == [] if restored else syntax == [("FLW1002", 2, word)], shown)
            hover = program.hover("main.flet", "inn.InnRoom.hall", 0, 6)
            c.check(stage + " selector: hover in the including program", ("enum InnRoom" in hover) == restored, hover)
        offered = labels(program.offered("stories/inn.txt", "door cellar\n", "    door |\n"))
        c.check("recursive mapping offers the rooms", offered == ["cellar", "hall"], offered)
        offered = labels(program.offered("stories/prices.txt", "+ extra\n", "    |\n"))
        c.check("file mapping offers the steps", {"let", "give"} <= set(offered), offered)
        offered = labels(program.complete("main.flet", 'include "|stories/prices.txt'))
        c.check("include completion omits files outside the mapped folder", "outside.txt" in offered and "outside.bill" not in offered, offered)
        offered = labels(program.complete("main.flet", 'include |'))
        c.check("module names omit files outside the mapped folder", "outside" in offered and "unmapped" not in offered, offered)
        errors = program.errors("consumer.flet", program.open("consumer.flet"))
        c.check("named import only counts files in scope", errors == [], errors)
        definition = program.ask("definition", "consumer.flet", "twice(21)", 0, 1) or []
        c.check("named import resolves the selected grammar", len(definition) == 1 and
                definition[0]["uri"] == program.uri("outside.txt") and definition[0]["range"]["start"]["line"] == 10, definition)
        program.write("project.pad", manifest.replace("stories/*.bill", "*.bill"))
        program.tell("project.pad", 2)
        result = program.client.request("froglet/documentLanguage", {"uri": program.uri("outside.bill")}).get("result")
        c.check("changed mappings invalidate the project cache", result == {"workbench": True}, result)
    finally:
        program.client.stop()

    weather = pathlib.Path(__file__).resolve().parents[3] / "Examples/modular/file-languages"
    files = {path.relative_to(weather).as_posix(): read_text(path) for path in weather.rglob("*")
             if path.suffix in (".fgram", ".temp", ".degrees", ".pad")}
    program = Program(frog, work, "weather", files)
    try:
        piece = "grammars/weather/pieces/numbers.fgram"
        for name in ("today.temp", "legacy/winter/night.temp", "legacy/report.temp",
                     "grammars/weather/standard.fgram", "grammars/reports/report.fgram", piece):
            errors = program.errors(name, program.open(name))
            c.check("nested grammar: " + name, errors == [], errors)
        for name in ("grammars/weather/standard.fgram", "grammars/reports/report.fgram"):
            hits = program.ask("definition", name, "Reading", 0, 1) or []
            c.check("shared reading from " + name, len(hits) == 1 and hits[0]["uri"] == program.uri(piece)
                    and hits[0]["range"]["start"] == position_of(files[piece], "Reading =", 0, 0), hits)
        bad = files[piece].replace("degrees:NUMBER", "degrees:MISSING")
        notes = program.client.diagnostics(program.uri(piece), program.edit(piece, bad), 10)
        c.check("one error at the unsaved shared rule", notes is not None and len(notes) == 1 and
                notes[0]["code"] == "FLW1000" and "MISSING" in notes[0]["message"]
                and notes[0]["range"]["start"] == position_of(bad, "MISSING", 0, 0), notes)
        errors = program.errors(piece, program.edit(piece, files[piece]))
        c.check("repairing the shared piece clears its error", errors == [], errors)
        name = "grammars/reports/report.fgram"
        escape = files[name].replace("../weather/pieces/numbers.fgram", "../../../outside.fgram")
        notes = program.client.diagnostics(program.uri(name), program.edit(name, escape), 10)
        c.check("includes cannot leave the project", notes and any("outside the folder" in d["message"] for d in notes), notes)
    finally:
        program.client.stop()


def check_grammars(c, frog, work):
    """A project with two languages of its own, told by their grammars alone, a program that includes a file of each, and a wrong grammar."""
    program = Program(frog, work, "grammars", {
        "project.pad": 'project shop {\n    include std\n    languages {\n        till = "till.fgram"\n        tale = "tale.fgram"\n        torn = "torn.fgram"\n    }\n}\n',
        "till.fgram": TILL_FGRAM, "tale.fgram": TALE_FGRAM, "torn.fgram": TILL_FGRAM.replace("till", "torn").replace("Add / Value", "Add / Vlaue").replace("{left}", "{lfet}"),
        "prices.till": PRICES, "inn.tale": INN, "one.torn": PRICES, "main.flet": SHOP},
        {"workspace": {"configuration": True, "didChangeWatchedFiles": {"dynamicRegistration": True}, "semanticTokens": {"refreshSupport": True}},
         "textDocument": {"synchronization": {"dynamicRegistration": True}, "publishDiagnostics": {"versionSupport": True, "relatedInformation": True}}})
    known = program.client.request("froglet/languages", {}).get("result") or {}
    c.check("froglet/languages: those of the project, by their extensions", {"till": [".till"], "tale": [".tale"]}.items()
            <= {entry["id"]: entry["match"]["extensions"] for entry in known.get("languages", [])}.items(), known)
    followed = json.dumps([r["params"] for r in program.client.server_requests if r["method"] == "client/registerCapability"])
    c.check("the editor is asked for the files of these languages, and the grammars", all(ending in followed for ending in (",till", ",tale", ",fgram")), followed)
    end = time.time() + 20
    while time.time() < end and "dlg" not in json.dumps([r["params"] for r in program.client.server_requests]):
        time.sleep(0.05)
    later = json.dumps([r["params"] for r in program.client.server_requests if r["method"] == "client/registerCapability"])
    c.check("and, once it is quiet, for those of the languages installed", "dlg" not in followed and "dlg" in later, later)
    told = [program.client.request("froglet/documentLanguage", {"uri": program.uri(name)}).get("result") for name in ("prices.till", "main.flet")]
    c.check("froglet/documentLanguage: a file of a language with a grammar, and one that is not", told == [{"workbench": True}, {"workbench": False}], told)
    for name in ("main.flet", "prices.till", "inn.tale", "till.fgram", "tale.fgram"):
        d = program.errors(name, program.open(name))
        c.check("%s: no diagnostic" % name, d == [], d)

    # What the names are, and where.
    h = program.hover("main.flet", "prices.total", 0, 8)
    c.check("hover on a function of a .till, from Froglet: its type, its comment, its file", "fun total(article: Article, extra: Int): Int" in h
            and "What some articles cost,\nbefore any discount." in h and "prices.till" in h, h)
    for name, needle, delta, shown in [("prices.till", "twice(article", 1, "fun twice(n: Int): Int"), ("prices.till", "sum + article", 1, "var sum: Int"), ("prices.till", "extra\n", 1, "parameter extra: Int"),
                                       ("prices.till", "article.count", 9, "field count: Int"), ("prices.till", "Article, extra", 1, "record Article(cost: Int, count: Int)"),
                                       ("inn.tale", "guest}", 1, "parameter guest: String"), ("inn.tale", "inn(guest", 1, "fun inn(guest: String, coins: Int): List<String>"),
                                       ("main.flet", "InnRoom", 1, "enum InnRoom")]:
        h = program.hover(name, needle, 0, delta)
        c.check("hover in %s on %s: %s" % (name, needle.strip(), shown), shown in h, h)
    h = program.hover("prices.till", "extra\n", 0, 1)
    c.check("hover on a parameter: not the comment of its function", "articles" not in h, h)
    h = program.hover("inn.tale", "door hall", 0, 6)
    c.check("hover on a name of a @ref: its kind and the comment above its definition", "**room** `hall`" in h and "Where everyone comes in." in h, h)
    for name, needle, delta, wanted in [
            ("main.flet", "prices.total", 8, ("prices.till", 6, "total")), ("main.flet", "prices.Article", 8, ("prices.till", 2, "Article")), ("main.flet", "bread.count", 7, ("prices.till", 2, "count")),
            ("main.flet", "InnRoom.hall", 9, ("inn.tale", 5, "hall")), ("main.flet", "InnRoom", 1, ("inn.tale", 2, "inn")),
            ("prices.till", "twice(article", 1, ("prices.till", 11, "twice")), ("prices.till", "article.cost", 9, ("prices.till", 2, "cost")), ("prices.till", "article.cost", 1, ("prices.till", 6, "article")),
            ("inn.tale", "door cellar", 6, ("inn.tale", 10, "cellar")), ("inn.tale", "coins > 2", 1, ("inn.tale", 2, "coins"))]:
        p = program.places("definition", name, needle, 0, delta)
        c.check("definition in %s of %s: %s:%d" % (name, needle, wanted[0], wanted[1]), p == [wanted], p)
    p = program.places("typeDefinition", "prices.till", "article.cost", 0, 1)
    c.check("typeDefinition in a .till", p == [("prices.till", 2, "Article")], p)
    wanted = [("main.flet", 5, "total"), ("prices.till", 6, "total")]
    p = sorted(program.places("references", "prices.till", "total(article", 0, 1))
    q = sorted(program.places("references", "main.flet", "prices.total", 0, 8))
    c.check("references of a function: the same from the .till and from Froglet", p == wanted and q == wanted, (p, q))
    p = sorted(program.places("references", "inn.tale", "room hall", 0, 6))
    c.check("references of a room: the doors, and the enum in Froglet", p == [("inn.tale", 5, "hall"), ("inn.tale", 12, "hall"), ("main.flet", 7, "hall")], p)
    p = program.ask("documentHighlight", "prices.till", "n + n", 0, 0) or []
    c.check("documentHighlight in a .till", len(p) == 3, p)

    # What may be written.
    items = program.offered("prices.till", "+ extra\n", "    let more = |\n")
    c.check("completion of a value in a .till: the names in scope with their types, and nothing of Froglet's own",
            [(i["label"], i.get("detail")) for i in items if i["kind"] != 24] == [("article", "Article"), ("extra", "Int"), ("sum", "Int"), ("total", "(article: Article, extra: Int): Int"), ("twice", "(n: Int): Int")], items)
    items = program.offered("prices.till", "+ extra\n", "    let more = article.|\n")
    c.check("completion after a dot in a .till: the fields", [(i["label"], i.get("detail")) for i in items] == [("cost", "Int"), ("count", "Int")], items)
    items = labels(program.offered("prices.till", "+ extra\n", "    |\n"))
    c.check("completion where a step starts: the words that may follow", {"let", "give"} <= set(items) and not {"define", "end", "sum"} & set(items), items)
    items = labels(program.offered("prices.till", "before any discount.\n", "define more(a: |) as Int give a end\n"))
    c.check("completion where a type goes: the types", set(items) == {"Article", "Int"}, items)
    items = [(i["label"], i.get("detail")) for i in program.offered("inn.tale", "door cellar\n", "    door |\n")]
    c.check("completion of a @ref: the names of its kind", items == [("cellar", "room"), ("hall", "room")], items)
    program.edit("inn.tale", INN.replace("room cellar", "rom cellar"))
    items = labels(program.offered("inn.tale", "door cellar\n", "    door |\n"))
    program.edit("inn.tale", INN)
    c.check("completion of a @ref in a file that does not read further on: the names of when it did", items == ["cellar", "hall"], items)
    items = labels(program.offered("inn.tale", "door cellar\n", "    says {gu|}\n"))
    c.check("completion in braces: Froglet's, with the parameters, and no name of the lowering", {"guest", "coins", "max"} <= set(items) and not [i for i in items if i.startswith("__")], items)
    items = labels(program.offered("inn.tale", "door cellar\n", "    says {guest.|}\n"))
    c.check("completion after a dot in braces: the members of the type", {"length", "toUpper"} <= set(items), items)
    items = labels(program.complete("main.flet", "prices.|", "."))
    c.check("completion after prices. in Froglet", items == ["Article", "total", "twice"], items)
    items = labels(program.complete("main.flet", 'include "|"', '"'))
    c.check('completion in include "|": the files of these languages too', {"prices.till", "inn.tale"} <= set(items), items)

    def signature(answer):
        return ((answer or {}).get("signatures") or [{}])[0].get("label"), (answer or {}).get("activeParameter")

    s = [signature(program.asked_after("signatureHelp", "prices.till", "+ extra\n", "    let more = total(article, |\n")), signature(program.ask("signatureHelp", "prices.till", "article.cost", 0, 0)),
         signature(program.asked_after("signatureHelp", "inn.tale", "door cellar\n", "    says {max(coins, |}\n")), signature(program.ask("signatureHelp", "main.flet", "bread, 1", 0, 7))]
    c.check("signatureHelp in a .till, the call finished or not, in braces, and in Froglet", s[0] == ("total(article: Article, extra: Int): Int", 1) and s[1] == ("twice(n: Int): Int", 0)
            and str(s[2][0]).startswith("max(") and s[2][1] == 1 and s[3] == s[0], s)

    # Outline, folding, colours.
    symbols = program.client.request("textDocument/documentSymbol", {"textDocument": {"uri": program.uri("prices.till")}}).get("result") or []
    c.check("documentSymbol of a grammar that says no outline: what the file declares", [s["name"] for s in symbols] == ["Article", "total", "twice"], symbols)
    symbols = program.client.request("textDocument/documentSymbol", {"textDocument": {"uri": program.uri("inn.tale")}}).get("result") or []
    c.check("documentSymbol of a grammar that says it", [(s["name"], s["kind"]) for s in symbols] == [("hall", 12), ("cellar", 12)], symbols)
    folds = program.client.request("textDocument/foldingRange", {"textDocument": {"uri": program.uri("prices.till")}}).get("result") or []
    c.check("foldingRange of a .till", {(5, 8), (10, 12)} <= {(f["startLine"], f["endLine"]) for f in folds}, folds)

    def colours(name):
        legend = program.legend
        data = (program.client.request("textDocument/semanticTokens/full", {"textDocument": {"uri": program.uri(name)}}).get("result") or {}).get("data", [])
        found, line, column = [], 0, 0
        for at in range(0, len(data), 5):
            line, column = line + data[at], data[at + 1] + (0 if data[at] else column)
            found.append((line + 1, program.texts[name].split("\n")[line][column:column + data[at + 2]], legend[data[at + 3]]))
        return found

    found = colours("prices.till")
    c.check("semanticTokens of a .till: the grammar's types, and what each name is", {(1, "# One thing on a shelf.", "comment"), (6, "define", "keyword"), (6, "Int", "type"), (6, "article", "parameter"),
            (7, "sum", "variable")} <= set(found) and (7, "twice", "variable") not in found, found)
    found = colours("inn.tale")
    c.check("semanticTokens in braces: Froglet's", {(6, "guest", "parameter"), (11, "if", "keyword"), (11, "2", "number")} <= set(found), found)

    # Rename, and what it refuses.
    for name, needle, delta, new_name, reason in [
            ("prices.till", "twice(n", 1, "give", "NAME"), ("prices.till", "twice(n", 1, "Twice", "NAME"), ("prices.till", "twice(n", 1, "while", "Froglet"), ("prices.till", "twice(n", 1, "total", "already"),
            ("prices.till", "extra: Int", 1, "sum", "already"), ("inn.tale", "room hall", 6, "cellar", "already"), ("main.flet", "InnRoom", 1, "Rooms", "made from 'inn' in inn.tale"), ("prices.till", "define twice", 1, "x", "nothing")]:
        r = program.rename(name, needle, new_name, 0, delta)
        c.check("rename in %s of %s to %s is refused" % (name, needle, new_name), isinstance(r, str) and reason in r, r)
        for one, text in (("main.flet", SHOP), ("prices.till", PRICES), ("inn.tale", INN)) if not isinstance(r, str) else ():
            program.edit(one, text)
    for name, needle, delta, new_name, wanted in [
            ("prices.till", "twice(article", 1, "double", {"prices.till": 2}), ("main.flet", "prices.total", 8, "price", {"prices.till": 1, "main.flet": 1}), ("prices.till", "article.count", 9, "amount", {"prices.till": 2, "main.flet": 2}),
            ("inn.tale", "inn(guest", 1, "tavern", {"inn.tale": 1, "main.flet": 2}), ("inn.tale", "door hall", 6, "lobby", {"inn.tale": 2, "main.flet": 1}), ("inn.tale", "coins > 2", 1, "gold", {"inn.tale": 2})]:
        r = program.rename(name, needle, new_name, 0, delta)
        d = [program.errors_now(one) for one in ("prices.till", "inn.tale", "main.flet")]
        c.check("rename in %s of %s to %s: every place, and the program still compiles" % (name, needle, new_name), r == wanted and d == [[], [], []], (r, d))
    c.check("a name made of the word renamed follows it", "print(inn.TavernRoom.lobby);" in program.texts["main.flet"], program.texts["main.flet"])
    for name, text in (("main.flet", SHOP), ("prices.till", PRICES), ("inn.tale", INN)):
        program.edit(name, text)
    program.errors_now("main.flet")

    # Mistakes.
    d = program.shown("prices.till", program.edit("prices.till", PRICES.replace("article.cost", "article.csot").replace("give n + n", 'give n + total')))
    c.check("Froglet's errors in a .till: each at its word", d is not None and [e[:3] for e in d][:1] == [("FLET1271", 7, "csot")] and all(e[1] in (7, 12) for e in d), d)
    since = program.edit("prices.till", PRICES.replace("let sum =", "let sum"))
    d = program.shown("prices.till", since)
    c.check("a word that the grammar does not take there", d is not None and [e[:3] for e in d] == [("FLW1002", 7, "twice")], d)
    d = program.shown("main.flet", since)
    c.check("the program that includes it: said at the include", d is not None and d[0][:3] == ("FLW1002", 1, '"prices.till"') and "prices.till:7" in d[0][3], d)
    h = program.hover("prices.till", "extra\n", 0, 1)
    c.check("while the file does not read, its names are still known", "parameter extra: Int" in h, h)
    program.edit("prices.till", PRICES)
    d = program.shown("inn.tale", program.edit("inn.tale", INN.replace("door cellar", "dor cellar").replace("door hall", "door hall hall")))
    c.check("the errors of a whole .tale, by its recover", d is not None and [e[:3] for e in d] == [("FLW1002", 7, "dor"), ("FLW1002", 12, "hall")], d)
    d = program.shown("inn.tale", program.edit("inn.tale", INN.replace("door hall", "door attic").replace("+ guest", "+ gest")))
    c.check("a @ref to nothing", d is not None and ("FLW1101", 12, "attic") in [e[:3] for e in d], d)
    d = program.shown("inn.tale", program.edit("inn.tale", INN.replace("+ guest", "+ gest")))
    c.check("an error of Froglet in braces, at its word", d is not None and [e[:3] for e in d] == [("FLET1202", 6, "gest")], d)
    program.edit("inn.tale", INN)
    program.errors_now("main.flet")
    check_grammar_files(c, program)
    program.client.stop()

    # A project that names its languages after their files are open.
    pad = 'project shop {\n    include std\n%s}\n'
    program = Program(frog, work, "named", {"project.pad": pad % "", "tale.fgram": TALE_FGRAM, "inn.tale": INN.replace("+ guest", "+ gest")}, {
        "workspace": {"didChangeWatchedFiles": {"dynamicRegistration": True}}})
    program.open("inn.tale")
    h = program.hover("inn.tale", "inn(guest", 0, 1)
    program.write("project.pad", pad % '    languages {\n        tale = "tale.fgram"\n    }\n')
    d = program.errors("inn.tale", program.tell("project.pad", 2))
    c.check("a language named in project.pad while a file of it is open: the file is checked", h == "" and d == ["FLET1202"] and "fun inn(" in program.hover("inn.tale", "inn(guest", 0, 1), (h, d))
    c.check("and its files are watched", "tale" in json.dumps([r["params"] for r in program.client.server_requests if r["method"] == "client/registerCapability"]),
            [r["params"] for r in program.client.server_requests if r["method"] == "client/registerCapability"])
    program.write("project.pad", pad % "")
    d = program.errors("inn.tale", program.tell("project.pad", 2))
    c.check("and no longer named: no diagnostic is left", d == [], d)
    program.write(".froglet/languages/tale/tale.fgram", TALE_FGRAM)
    program.write(".froglet/languages/tale/language.json", '{"schemaVersion": 1, "id": "tale", "kind": "language", "match": {"extensions": [".tale"]}, "analyzer": "workbench", "workbench": {"grammar": "tale.fgram"}}')
    d = program.errors("inn.tale", program.tell(".froglet/languages/tale/language.json", 1))
    c.check("a language added to the project's own folder of languages: the file is checked", d == ["FLET1202"], d)
    registry = ".froglet/languages/tale/language.json"
    program.write(registry, json.dumps({"schemaVersion": 1, "id": "tale", "kind": "language",
        "match": {"patterns": ["inn.TALE", "rooms/**/*.tale"]}, "analyzer": "workbench",
        "workbench": {"grammar": "tale.fgram"}}))
    program.tell(registry, 2)
    known = program.client.request("froglet/languages", {}).get("result") or {}
    match = next((e["match"] for e in known.get("languages", []) if e["id"] == "tale"), {})
    c.check("registry patterns remain scoped in the language list",
            match.get("extensions") == [] and set(match.get("patterns", [])) == {"inn.tale", "rooms/**/*.tale"}, match)
    for path, claimed in (("else.tale", False), ("inn.tale", True), ("rooms/a/b.TALE", True),
                          ("rooms2/a/b.tale", False), ("else.tale", False)):
        result = program.client.request("froglet/documentLanguage", {"uri": program.uri(path)}).get("result")
        c.check("installed grammar after editing its selectors: " + path, result == {"workbench": claimed}, result)
    program.client.stop()

    # A language installed with frog, which no project names.
    corpus = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "Editors", "Languages", "dialogue", "corpus")
    program = Program(frog, work, "installed", {"tavern.dlg": read_text(os.path.join(corpus, "tavern.dlg")),
        "main.flet": 'include "tavern.dlg" as tavern;\n\nvar evening = tavern.Tavern("Ada", 7);\nprint(evening.run(tavern.TavernScene.intro, [0]));\n'})
    d = [program.errors(name, program.open(name)) for name in ("tavern.dlg", "main.flet")]
    c.check("a language installed with frog: no diagnostic, in its file nor in the program", d == [[], []], d)
    p = [program.places("definition", "main.flet", "TavernScene.intro", 0, 13), sorted(program.places("references", "tavern.dlg", "scene bar", 0, 7))]
    c.check("definition and references through its file", p == [[("tavern.dlg", 5, "intro")], [("tavern.dlg", 7, "bar"), ("tavern.dlg", 11, "bar")]], p)
    h = program.hover("tavern.dlg", "{gold}", 0, 1)
    c.check("hover in a hole of its texts", "parameter gold: Int" in h, h)
    r = program.rename("main.flet", "tavern.Tavern", "Inn", 0, 8)
    d = [program.errors_now(name) for name in ("tavern.dlg", "main.flet")]
    c.check("rename from Froglet of a name made of a word: the word in its own case, and the other name made of it", r == {"tavern.dlg": 1, "main.flet": 2} and d == [[], []] and "tavern.Inn(" in program.texts["main.flet"] and "tavern.InnScene.intro" in program.texts["main.flet"]
            and "dialogue inn(name" in program.texts["tavern.dlg"], (r, d, program.texts["main.flet"]))
    program.client.stop()


def check_grammar_navigation(c, frog, work):
    """A grammar over a base language and a piece that asks it for an expression."""
    show = r'''needs Value, Step
tokens { words "show" }
rules {
    Step /= Show / "show" "otherwise"
    Show = "show" ^ values:Value % ("," "then"?) ";"
}
lower { Show = """print({each values sep " + "});""" }
'''
    program = Program(frog, work, "pieces", {
        "project.pad": 'project pieces {\n    include std\n    languages {\n        calc = "calc.fgram"\n    }\n}\n',
        "calc.fgram": '''language calc { start = File }
extends "base.fgram"
include "show.fgram" { Value = Sum  "show" = "say" }
operators Sum over Atom {
    none "<" = core.less(left, right)
    left PLUS = core.add(left, right)
    prefix "-" = own.negate(value)
    suffix "as" ^ "number" = "{value}"
    suffix "is" name:NAME @define(variable, name) = "{value}"
    suffix "of" target:NAME @ref(variable, target) = "{value}"
}
''',
        "base.fgram": r'''language base { start = File }
tokens {
    skip space = /\s+/
    words "one" "as" "number" "then" "otherwise" "is" "of"
    keywords "," ";" "-" "<"
    token PLUS = "+"
    token NUMBER = /[0-9]+/ as number
    token NAME = /[a-z]+/
}
rules {
    open Step
    File = steps:Step* EOF
    Atom = "one" / NUMBER
}
lower {
    File = """{each steps sep "\n"}"""
    Atom = "1"
}
operations own { negate(n: Expression): Expression = "(-{n})" }
''',
        "show.fgram": show,
        "pieces/nested.fgram": 'include "../show.fgram" { Value = Item }\n',
        "other.fgram": 'language other { start = Value }\nrules { Value = EOF }\n',
        "sample.calc": "say one is size;\nsay one + 2, then -3 as number;\n",
    })
    program.open("show.fgram")
    program.open("other.fgram")
    p = program.places("definition", "show.fgram", "needs Value", delta=7)
    c.check("needs finds the operator table through the binding in the project's unopened grammar", p == [("calc.fgram", 4, "Sum")], p)
    program.open("calc.fgram")
    program.open("base.fgram")
    for name, needle, expected in [
            ("calc.fgram", '"show.fgram"', [("show.fgram", 1, "")]), ("calc.fgram", '"base.fgram"', [("base.fgram", 1, "")]),
            ("calc.fgram", "Value =", [("calc.fgram", 4, "Sum")]), ("calc.fgram", '"say"', [("show.fgram", 2, '"show"')]),
            ("calc.fgram", "Atom", [("base.fgram", 13, "Atom")]), ("calc.fgram", "PLUS", [("base.fgram", 6, "PLUS")]),
            ("calc.fgram", "own.negate", [("base.fgram", 19, "negate")]), ("show.fgram", '"then"', [("base.fgram", 4, '"then"')]),
            ("show.fgram", "Step /=", [("base.fgram", 11, "Step"), ("show.fgram", 4, "Step")])]:
        p = program.places("definition", name, needle, delta=2)
        c.check("definition across grammar files: " + needle, p == expected, p)
    p = sorted(program.places("references", "calc.fgram", "operators Sum", delta=11))
    c.check("references across a binding: both sides, needs, and the use after a cut", p == [
        ("calc.fgram", 3, "Sum"), ("calc.fgram", 3, "Value"), ("calc.fgram", 4, "Sum"),
        ("show.fgram", 1, "Value"), ("show.fgram", 5, "Value")], p)
    p = program.ask("references", "base.fgram", "open Step", delta=6, context={"includeDeclaration": False})
    c.check("references without declarations omit both open and /=", p is not None and sorted(
        (os.path.basename(h["uri"]), h["range"]["start"]["line"]) for h in p) == [("base.fgram", 11), ("show.fgram", 0)], p)
    p = program.ask("documentHighlight", "calc.fgram", '"say"', delta=2)
    c.check("only the two sides of the word binding are highlighted in this file", p is not None and
            [h["range"]["start"]["line"] for h in p] == [2, 2], p)
    program.edit("other.fgram", 'language other { start = File }\nextends "base.fgram"\ninclude "pieces/nested.fgram" { Item = Atom }\n')
    p = sorted(program.places("definition", "show.fgram", "values:Value", delta=8))
    c.check("two grammars use the same piece with different bindings, one through another piece", p == [
        ("base.fgram", 13, "Atom"), ("calc.fgram", 4, "Sum")], p)
    program.close("other.fgram")
    program.edit("show.fgram", "// new line\n" + show.replace("values:Value", "values:Atom"))
    p = program.places("definition", "calc.fgram", '"say"', delta=2)
    r = sorted(program.places("references", "base.fgram", "Atom =", delta=1))
    c.check("an unsaved change of a piece moves its word and changes its references", p == [("show.fgram", 3, '"show"')] and
            r == [("base.fgram", 13, "Atom"), ("base.fgram", 17, "Atom"), ("calc.fgram", 4, "Atom"), ("show.fgram", 6, "Atom")], (p, r))
    program.close("show.fgram")
    del program.texts["show.fgram"]
    p = program.places("definition", "calc.fgram", '"say"', delta=2)
    c.check("closing the edited piece restores its declaration on disk", p == [("show.fgram", 2, '"show"')], p)
    p = program.places("references", "calc.fgram", "operators Sum", delta=11)
    c.check("closing a piece restores the references on disk", ("show.fgram", 5, "Value") in p, p)
    d = program.shown("sample.calc", program.open("sample.calc"))
    c.check("a file of the assembled language reads", d == [], d)
    for line, wanted in [("|", {"say"}), ("say |", {"one", "-"}), ("say one |", {"<", "+", "as", "is", "of", ",", ";"}),
                         ("say one + |", {"one", "-"}), ("say one as |", {"number"}), ("say one, |", {"then", "one", "-"}),
                         ("say one < one |", {"+", "as", "is", "of", ",", ";"}), ("say one of |", {"size"})]:
        items = labels(program.complete("sample.calc", line))
        c.check("completion with words, operators, a cut and a list separator: " + line, set(items) == wanted, items)
    program.open("other.fgram")
    program.edit("other.fgram", 'language other { }\ninclude "flet-if.fgram"\n')
    hits = program.ask("definition", "other.fgram", "flet-if.fgram", delta=3) or []
    c.check("a shipped short name opens its source in the family folder",
            len(hits) == 1 and hits[0]["uri"].endswith("/froglet.grammar/froglet/statements/flet-if.fgram"), hits)
    edited = program.open("custom.fgram", 'language custom { start = File }\nrules { File = EOF }\noperations core { }\n')
    notes = program.client.diagnostics(program.uri("custom.fgram"), edited, 10)
    c.check("ordinary grammars cannot redefine core", notes and any("operations of core" in d["message"] for d in notes), notes)
    program.client.stop()

    operations = '''operations math {
    /// Scale one reading.
    scale(n: Expression): Expression = from "scale.flet"
}
'''
    implementation = 'fun helper(): Int { return 1; }\n/// Twice the input.\nexport fun scale(n: Int): Int { return n * 2; }\n'
    program = Program(frog, work, "bindings", {
        "project.pad": 'project bindings {\n    include std\n    languages { unit = "unit.fgram" }\n}\n',
        "unit.fgram": 'language unit { start = File }\ninclude "math.fgram"\ntokens { token N = /[0-9]+/ }\n'
                      'rules { File = n:N EOF }\nlower { File = math.scale(n) }\n',
        "math.fgram": operations, "scale.flet": implementation,
    })
    try:
        program.open("unit.fgram")
        program.open("math.fgram")
        h = program.hover("unit.fgram", "math.scale", delta=7)
        c.check("operation hover includes both signatures and documentation, without bodies",
                all(s in h for s in ["math.scale(n: Expression): Expression", "Scale one reading.",
                                     "scale(n: Int): Int", "Twice the input."]) and "return" not in h, h)
        p = program.places("definition", "unit.fgram", "math.scale", delta=7)
        c.check("a lowering still navigates to the grammar operation", p == [("math.fgram", 3, "scale")], p)
        p = program.places("definition", "math.fgram", "scale.flet", delta=3)
        c.check("from selects the matching exported function", p == [("scale.flet", 3, "scale")], p)
        program.open("scale.flet")
        program.edit("scale.flet", "\n" + implementation.replace("Int", "Float"))
        p = program.places("definition", "math.fgram", "scale.flet", delta=3)
        h = program.hover("math.fgram", "scale.flet", delta=3)
        c.check("an unsaved export moves the definition and changes the hover",
                p == [("scale.flet", 4, "scale")] and "scale(n: Float): Float" in h, (p, h))
        program.edit("scale.flet", implementation.replace("export ", ""))
        p = program.places("definition", "math.fgram", "scale.flet", delta=3)
        h = program.hover("unit.fgram", "math.scale", delta=7)
        c.check("a private function supplies no signature or definition",
                p == [("scale.flet", 1, "")] and "Twice the input." not in h and "scale(n: Int)" not in h, (p, h))
        program.close("scale.flet")
        h = program.hover("unit.fgram", "math.scale", delta=7)
        c.check("closing an edited library restores the saved declaration", "scale(n: Int): Int" in h, h)
        for prefix, expected in [("math.", "scale"), ("core.", "add")]:
            items = program.complete("unit.fgram", "lower { Sample = " + prefix + "| }", ".")
            c.check("qualified operation completion: " + prefix,
                    any(i["label"] == expected and prefix + expected in i["detail"] for i in items), items[:3])
        program.edit("math.fgram", operations.replace("scale(n:", "other(n:"))
        items = program.complete("unit.fgram", "lower { Sample = math.| }", ".")
        c.check("only operations of the edited piece are offered", labels(items) == ["other"], items)
        program.edit("math.fgram", operations.replace("scale.flet", "../scale.flet"))
        p = program.places("definition", "math.fgram", "scale.flet", delta=3)
        c.check("a library outside the project is not inspected", p == [], p)
    finally:
        program.client.stop()

    bundled = pathlib.Path(__file__).resolve().parents[3] / "Tools/FletSelfHost/Bundled/froglet.grammar"
    files = {path.relative_to(bundled).as_posix(): read_text(path) for path in bundled.rglob("*.fgram")}
    program = Program(frog, work, "froglet.grammar", files)
    try:
        branch = "froglet/statements/flet-if.fgram"
        for name in ("core.fgram", branch, "fletx/markup/flet-markup.fgram", "moss/values/moss-function.fgram"):
            errors = program.errors(name, program.open(name))
            c.check("open bundled source without a manifest: " + name, errors == [], errors)
        hits = program.ask("definition", branch, "test:Condition", delta=6) or []
        c.check("a bundled rule finds its sibling without opening the entry point",
                len(hits) == 1 and same_uri(hits[0]["uri"], program.uri("froglet/statements/flet-condition.fgram")), hits)
        h = program.hover(branch, "test:Condition", delta=6)
        c.check("hover shows the documentation of the sibling piece", "\n\nA test before a block." in h, h)
        errors = program.errors("core.fgram", program.edit("core.fgram", 'operations core { broken( }'))
        c.check("syntax errors in bundled core remain visible", errors and "FLW1000" in errors, errors)
    finally:
        program.client.stop()

    # A local answer must not hide an override in a newly opened or newly registered parent.
    base = 'language base { start = File }\nrules {\n    File = Item EOF\n    Item = "a"\n}\n'
    parent = 'language child { start = File }\nextends "base.fgram"\nrules { Item = "b" }\n'
    plain = "project local {\n    include std\n}\n"
    program = Program(frog, work, "local-grammar", {
        "project.pad": plain, "base.fgram": base, "child.fgram": parent, "extra.fgram": 'rules { Item /= "c" }\n',
    })
    program.open("base.fgram")

    def item_at(label, *expected):
        places = sorted(program.places("definition", "base.fgram", "Item EOF", delta=1))
        c.check(label, places == sorted(expected), places)

    local = ("base.fgram", 4, "Item")
    override = ("child.fgram", 3, "Item")
    item_at("a local rule in a grammar on its own", local)
    program.edit("base.fgram", "\n" + base)
    item_at("an unsaved local declaration moves", ("base.fgram", 5, "Item"))
    program.edit("base.fgram", base + 'include "extra.fgram"\n')
    item_at("an unsaved include adds another declaration", local, ("extra.fgram", 1, "Item"))
    program.edit("base.fgram", base)
    program.open("child.fgram")
    item_at("opening a grammar adds its override", local, override)
    program.edit("child.fgram", "\n" + parent)
    item_at("the open override moves with its buffer", local, ("child.fgram", 4, "Item"))
    program.close("child.fgram")
    del program.texts["child.fgram"]
    item_at("closing an unregistered parent leaves the local definition", local)
    program.write("project.pad", plain.replace("}", '    languages { child = "child.fgram" }\n}'))
    program.tell("project.pad", 2)
    item_at("a newly registered parent also contributes its override", local, override)
    program.client.stop()


def check_token_conditions(c, frog, work):
    """The grammar editor knows the options even while the condition is incomplete."""
    text = r'''language sample { start = File }
tokens {
    skip spaces = / +/
    words "show"
    token IDENT = /[a-z]+/
    token CLOSE = "]"
    token TOKEN = /[0-9]+/ as type
}
mode text {
    token END = "!" pop
}
rules {
    open Step
    File = Step* EOF
    Step /= "show" IDENT
}
'''
    name = "sample.fgram"
    program = Program(frog, work, "conditions", {name: text})
    program.open(name)
    pattern = "token TOKEN = /[0-9]+/"
    for needle, typed, wanted, unwanted in [
            (pattern, " |", {"not", "as", "finite", "numeric", "before"}, {"after"}),
            (pattern, " before /ab/ |", {"not", "as", "finite", "numeric"}, {"before", "after"}),
            (pattern, " before /ab/ not |", {"after"}, {"before"}),
            (pattern, " not after IDENT before /ab/ |", {"as", "push"}, {"before", "not"}),
            (pattern, " finite |", {"as", "push"}, {"finite", "numeric", "not"}),
            (pattern, " numeric |", {"as", "push"}, {"finite", "numeric", "not"}),
            ("skip spaces = / +/", " |", {"as"}, {"finite", "numeric"}),
            ('token CLOSE = "]"', " |", {"as"}, {"finite", "numeric"}),
            (pattern, " not |", {"before", "after"}, {"not", "as"}),
            (pattern, " not after |", {"IDENT", "CLOSE", "END"}, {"File", "spaces", "as"}),
            (pattern, " not after IDENT, |", {"CLOSE", "END"}, {"File", "spaces", "not"}),
            ("skip spaces = / +/", ' not after IDENT, "]", |', {"TOKEN", "END"}, {"spaces", "File", "as"}),
            ('token CLOSE = "]"', " not after I|", {"IDENT"}, {"as", "not"}),
            ('token END = "!"', " not before /x/ not after |", {"IDENT", "CLOSE"}, {"File", "spaces"}),
            (pattern, ' not after IDENT, "]" not |', {"before"}, {"after"}),
            (pattern, " not before /x/ not |", {"after"}, {"before"}),
            (pattern, " not before /x/ not after IDENT |", {"as", "push"}, {"not"}),
            (pattern, " not after IDENT not before /x/ |", {"as", "push"}, {"not"}),
            (pattern, " as type |", {"push"}, {"not"})]:
        items = set(labels(program.offered(name, needle, typed)))
        c.check("token conditions after " + needle + typed, wanted <= items and not unwanted & items, sorted(items))
    for needle, typed, wanted in [("language sample {", " layout = |", {"tokens", "source"}),
                                  ("tokens {", "\n    |", {"words", "keywords"}), ("rules {", " |", {"open"}),
                                  ("File = ", "|", {"Step", '"show"'}), (pattern, " push |", {"default", "text"}),
                                  (pattern, " push default |", {"until"}), ("}\n", "|", {"include", "extends", "needs", "operators", "operations"})]:
        items = set(labels(program.offered(name, needle, typed)))
        c.check("completion in a grammar after " + needle.strip() + typed, wanted <= items, sorted(items))
    program.edit(name, text.replace(pattern, pattern + ' not after IDENT, "]", END not before /x/ finite'))
    for needle, expected in [("finite", "finite Float"), ("not after", "either order"), ("after IDENT", "last kept token"), ("before /x/", "next character"),
                             ("IDENT,", "token IDENT = /[a-z]+/"), ("END not", 'token END = "!"'), ('"]",', 'token CLOSE = "]"')]:
        h = program.hover(name, needle, delta=1)
        c.check("hover on a token condition: " + needle, expected in h, h)
    program.edit(name, text.replace(pattern, pattern + " numeric"))
    h = program.hover(name, "numeric", delta=1)
    c.check("hover on numeric", "signed 64-bit Int" in h and "finite Float" in h, h)
    d = program.shown(name, program.edit(name, text.replace(pattern, pattern + " finite numeric")))
    c.check("conflicting range checks at the second option",
            d is not None and any(item[2] == "numeric" and "both finite and numeric" in item[3] for item in d), d)
    program.client.stop()


def check_grammar_checks(c, frog, work):
    """Flint checks through an open source document and an unfinished grammar."""
    units = pathlib.Path(__file__).resolve().parents[3] / "Examples/modular/units"
    name = "units.fgram"
    grammar = (units / name).read_text().replace("tokens {", "tokens {\n    skip NOTE = /#[^#]*#/")
    grammar = grammar.replace("checks {", "checks {\n    count File.lines at most 2")
    source = "main.units"
    good = (units / source).read_text()
    program = Program(frog, work, "grammar-checks", {
        "project.pad": (units / "project.pad").read_text(), name: grammar, source: good})
    try:
        for path in (name, source):
            errors = program.errors(path, program.open(path))
            c.check("checks: clean " + path, errors == [], errors)
        bad = "show 12s + 3s\r\nwalk 2m + 3m + #🐸# 15s\r\nshow 1s\r\n"
        found = program.client.diagnostics(program.uri(source), program.edit(source, bad), 60)
        spans = {d["code"]: (d["range"], d["severity"]) for d in found or []}
        c.check("checks: the mismatched unit and the extra instruction, in UTF-16", len(found or []) == 2 and spans == {
            "FLINT1009": ({"start": {"line": 1, "character": 20}, "end": {"line": 1, "character": 23}}, 1),
            "FLINT1008": ({"start": {"line": 2, "character": 0}, "end": {"line": 2, "character": 7}}, 1)}, found)
        changed = program.shown(source, program.edit(source, "walk 3s + 4s"))
        c.check("checks: the custom message covers the whole sum",
                changed == [("FLINT1009", 1, "3s + 4s", "Walk expects a distance in metres.")], changed)
        errors = program.errors(source, program.edit(source, good))
        c.check("checks: editing the source clears both errors", errors == [], errors)
        shown = program.shown(name, program.edit(name, grammar.replace("Walk.total", "Walk.typo")))
        c.check("checks: only the unknown label is underlined", shown is not None and
                [(d[0], d[2]) for d in shown] == [("FLW1000", "typo")], shown)
        errors = program.errors(name, program.edit(name, grammar))
        c.check("checks: restoring the label clears the grammar error", errors == [], errors)
        for needle, delta, expected in [
                ("checks {", 1, "FLINT1008"), ("count File.lines", 1, "direct children"),
                ("at most", 1, "minimum"), ("most 2", 1, "first extra child"),
                ("type Metres", 1, "local to this grammar"), ("same(left", 1, "FLINT1009"),
                ("Walk.total", 6, "total:Sum"), ("is Length", 1, "every match"), ("is Length", 4, "Metres")]:
            h = program.hover(name, needle, delta=delta)
            c.check("checks: hover " + needle, expected in h, h)
        for needle, typed, wanted, unwanted in [
                ("}\n", "ch|", {"checks"}, {"require"}),
                ("checks {", "\n    |", {"count", "type", "forbid", "require"}, {"token", "each"}),
                ("checks {", " require |", {"Walk", "Quantity"}, {"NUMBER", "same"}),
                ("checks {", " count File.|", {"lines"}, {"total"}),
                ("checks {", " count File.lines |", {"at"}, {"is"}),
                ("checks {", " count File.lines at |", {"least", "most"}, {"at"}),
                ("checks {", " count File.lines at le|", {"least"}, {"at", "is"}),
                ("checks {", " require Walk |", {"starts", "ends"}, {"is"}),
                ("checks {", " require Walk starts |", {"with"}, {"at"}),
                ("checks {", " require Walk ends with |", {"Quantity"}, {"with"}),
                ("checks {", " forbid Walk.to|", {"total"}, {"lines"}),
                ("checks {", " require Walk.total |", {"is"}, {"at"}),
                ("checks {", " require Walk.total is |", {"Length", "Time"}, {"same", "File"}),
                ("checks {", " type Quantity = |", {"same", "Length"}, {"count", "require"}),
                ("checks {", " type Quantity = same(|", {"value"}, {"total"}),
                ("checks {", ' type Sum "+" = same(left, |', {"right"}, {"left", "value"}),
                ("checks {", ' forbid Walk "say |"', set(), {"type", "Walk"}),
                ("checks {", " // |", set(), {"count", "type"})]:
            items = set(labels(program.offered(name, needle, typed)))
            c.check("checks: completion " + typed, wanted <= items and not unwanted & items, sorted(items))
    finally:
        program.client.stop()


def check_grammar_files(c, program):
    """The .fgram files themselves, and what a saved one does to the files of its language."""
    h = program.hover("till.fgram", "/ Function)", 0, 3)
    c.check("hover on a rule: its text, its comment, what it is lowered to", 'Function = "define" name:NAME' in h and "What a program calls." in h and "export fun {name}" in h, h)
    original = program.texts["till.fgram"]
    program.edit("till.fgram", original.replace("// What a program calls.", "// Internal note.\n    /// A named function.\n    ///\n    ///     define step"))
    h = program.hover("till.fgram", "/ Function)", 0, 3)
    c.check("hover keeps triple-slash examples and omits preceding notes", "\n\nA named function.\n\n    define step" in h and "Internal note." not in h, h)
    program.edit("till.fgram", original)
    h = program.hover("till.fgram", "name:NAME \":\"", 0, 6)
    c.check("hover on a token: its line", "token NAME   = /[a-z][A-Za-z0-9]*/   as variable" in h, h)
    for needle, delta, shown in [("{each parts", 2, "every element"), ("skip  ws", 1, "left out"), ("as variable", 1, "colours")]:
        h = program.hover("till.fgram", needle, 0, delta)
        c.check("hover in a grammar on %s" % needle, shown in h, h)
    h = program.hover("tale.fgram", "@define", 0, 2)
    c.check("hover in a grammar on @define", "new name" in h, h)
    for name, needle, delta, wanted in [
            ("till.fgram", "/ Function)", 3, (29, "Function")), ("till.fgram", 'name:NAME ":"', 6, (14, "NAME")), ("till.fgram", '"let" name', 2, (11, '"let"')), ("till.fgram", "{value};\n        }", 2, (29, "value")),
            ("till.fgram", "start = File", 9, (26, "File")), ("tale.fgram", "@ref(room", 6, (24, "room")), ("tale.fgram", "@ref(room, target", 12, (27, "target")), ("tale.fgram", "{Tale.name", 6, (21, "name")),
            ("tale.fgram", "rooms.name sep", 6, (23, "name"))]:
        p = program.places("definition", name, needle, 0, delta)
        c.check("definition in a grammar of %s" % needle.split("\n")[0], p == [(name, *wanted)], p)
    p = program.places("references", "tale.fgram", "Tale.name", 0, 6)
    c.check("references of a label: the templates, and the path from another rule", [(line, text) for _, line, text in p] == [(21, "name"), (36, "name"), (38, "name"), (45, "name")], p)
    for needle, delta, new_name, reason in [("Let      = ", 1, "Sum", "already"), ("Let      = ", 1, "step", "upper-case"), ('"let" name', 2, "var", "not a name"), ("EOF", 1, "END", "every grammar")]:
        r = program.rename("till.fgram", needle, new_name, 0, delta)
        c.check("rename in a grammar of %s to %s is refused" % (needle.strip(), new_name), isinstance(r, str) and reason in r, r)
    for name, needle, delta, new_name, count in [("till.fgram", "Let      = ", 1, "Step", 3), ("till.fgram", "NAME   =", 1, "WORD", 8), ("tale.fgram", "Tale.name", 6, "title", 4), ("tale.fgram", "@ref(room", 6, "place", 2)]:
        r = program.rename(name, needle, new_name, 0, delta)
        d = program.errors_now(name)
        c.check("rename in a grammar of %s to %s: every place, and it is still right" % (needle.strip(), new_name), r == {name: count} and d == [], (r, d))
    program.edit("till.fgram", TILL_FGRAM)
    program.edit("tale.fgram", TALE_FGRAM)

    for name, needle, typed, wanted, unwanted in [
            ("till.fgram", "Add / Value", " / |", {"Call", "NAME", '"let"', "EOF"}, {"as", "each"}), ("till.fgram", "token DOT    = \".\"", " |", {"as", "push", "pop"}, {"Call"}),
            ("till.fgram", "token DOT    = \".\"", " as |", {"keyword", "comment", "variable"}, {"push"}), ("till.fgram", "{owner}", "{|}", {"owner", "name", "each", "escape"}, {"values"}),
            ("till.fgram", "{owner}", "{each |}", {"owner", "name"}, {"each"}), ("till.fgram", "    Field    = \"", "ret|", {"return", "String"}, {"owner", "______"}),
            ("tale.fgram", "Line = Door / Says\n", "           @|\n", {"define", "ref", "node", "scope"}, {"Door"}), ("tale.fgram", "@ref(room, target)", " @node(outline: |)", {"target"}, {"name", "Door"}),
            ("tale.fgram", "@ref(room, target)", " @ref(|)", {"room"}, {"target"}), ("tale.fgram", "{target}", "{Tale.|}", {"name", "params", "rooms"}, {"target"}),
            ("tale.fgram", "{target}", "{Tale.rooms.|}", {"name", "lines"}, {"rooms"}), ("tale.fgram", "{target}", "{target:|}", {"pascal", "camel"}, {"target"}), ("tale.fgram", "}\n", "|", {"rules", "mode", "lower"}, {"Door"})]:
        items = set(labels(program.offered(name, needle, typed)))
        c.check("completion in a grammar after %s%s" % (needle.strip(), typed.strip()), wanted <= items and not unwanted & items, sorted(items))
    symbols = program.client.request("textDocument/documentSymbol", {"textDocument": {"uri": program.uri("tale.fgram")}}).get("result") or []
    c.check("documentSymbol of a grammar: its blocks, and the rules and tokens in them", [s["name"] for s in symbols] == ["language tale", "tokens", "rules", "lower"]
            and [s["name"] for s in symbols[2]["children"]] == ["Tale", "Room", "Line", "Door", "Says"], symbols)

    # Every mistake at its place, though the reader stops at the first.
    wrong = TILL_FGRAM.replace("[0-9]+/", "[0-9+/").replace("Add / Value", "Add / Vlaue").replace("as operator", "as operator pusch x").replace("{owner}", "{owned}").replace('(values:Sum ("," values:Sum)*)?', '(values:Sum ("," values:Sum)*?')
    d = program.shown("till.fgram", program.edit("till.fgram", wrong))
    c.check("the mistakes of a grammar being typed: all, each at its word", d is not None and [(line, text) for _, line, text, _ in d] == [(13, "/[0-9+/"), (22, "pusch"), (33, "Vlaue"), (36, '")"'), (53, "owned")], d)
    d = program.shown("till.fgram", program.edit("till.fgram", TILL_FGRAM.replace('Let      = "var {name} = {value};"', 'Let      = "var {name} = = {value};"')))
    c.check("a template that is not Froglet", d is not None and [e[1:3] for e in d] == [(50, "Let")] and "not Froglet" in d[0][3], d)

    # The files of a language follow its grammar once it is saved.
    d = program.errors_now("prices.till")
    c.check("a grammar edited, not saved: the files of its language stay as they are", d == [], d)
    program.edit("till.fgram", TILL_FGRAM.replace('"give"', '"gives"'))
    since = program.save("till.fgram")
    d = [program.shown("prices.till", since), program.shown("main.flet", since)]
    c.check("saved: they are checked again, and the program that includes one", None not in d and [e[:3] for e in d[0]] == [("FLW1002", 8, "give")] and d[1][0][:3] == ("FLW1002", 1, '"prices.till"'), d)
    c.check("saved: the editor asks for the colours again", "workspace/semanticTokens/refresh" in [r["method"] for r in program.client.server_requests])
    program.edit("till.fgram", TILL_FGRAM.replace("Add / Value", "Add / Vlaue"))
    d = program.shown("prices.till", program.save("till.fgram"))
    h = program.hover("prices.till", "extra\n", 0, 1)
    c.check("saved with a mistake: said in the files of its language, whose names are still known", d is not None and [e[0] for e in d] == ["FLW1000"] and "Vlaue" in d[0][3]
            and "parameter extra: Int" in h, (d, h))
    program.edit("till.fgram", TILL_FGRAM)
    since = program.save("till.fgram")
    d = [program.errors("prices.till", since), program.errors("main.flet", since)]
    c.check("mended and saved: right again", d == [[], []], d)
    since = program.open("one.torn")
    d = [program.shown("one.torn", since), program.shown("torn.fgram", since)]
    c.check("a file whose grammar is wrong: said there, and in the grammar, which is not open", None not in d and [e[0] for e in d[0]] == ["FLW1000"]
            and [(line, text) for _, line, text, _ in d[1]] == [(33, "Vlaue"), (51, "lfet")], d)


def children_time():
    """What the programs started here, and ended, took of the processor, in ms (0 on Windows, which does not tell)."""
    now = os.times()
    return (now.children_user + now.children_system) * 1000


def check_unfinished(c, frog, work):
    """An import being typed, one letter after the other: the server lives and says something of each text."""
    whole = 'import %s "java.util.UUID" as x\n'
    for language in ("java", "csharp", "python", "rust", "c"):
        line = whole % language
        program = Program(frog, work, "unfinished " + language, {"main.flet": "print(1);\n"})
        program.open("main.flet")
        answered = []
        try:
            for end in (len("import ") + len(language) + 2, line.index("java.") + 5, line.index("util") + 5, len(line) - 1):
                for closing in ("", '"'):
                    since = program.edit("main.flet", line[:end] + closing + "\nprint(1);\n")
                    program.errors("main.flet", since)
                    answered.append(end)
            alive = program.hover("main.flet", "print") is not None
        except Exception as error:
            alive, answered = False, answered + [repr(error)[:200]]
        c.check("import %s being typed never ends the server" % language, alive and len(answered) == 8, answered)
        try:
            program.client.stop()
        except Exception:
            pass


def check_named(c, frog, work):
    """A class of the JDK, a type of .NET, a module of Python: read once, however often the program that names it is checked."""
    for language, (text, member, signature, value, offered) in NAMED.items():
        def server(edits):
            """What the server says of the program, then of each edit of it, and what it took of the processor."""
            before = children_time()
            program = Program(frog, work, "named in " + language.replace("#", "sharp"), {"main.flet": text})
            said = [program.errors("main.flet", program.open("main.flet"), 120)]
            hover = program.hover("main.flet", member, 0, 1)
            for k in range(edits):
                said.append(program.errors("main.flet", program.edit("main.flet", text + "// %d\n" % k), 120))
            items = labels(program.complete("main.flet", text + value + ".|;\n", "."))
            program.client.stop()
            return said, hover, items, children_time() - before
        said, hover, items, opened = server(1)
        if said[0] and set(said[0]) == {"FLET1392"}:
            print("     skip %s: it is not on this machine" % language)
            continue
        c.check("%s: errors, hover and completion of what the language has itself" % language,
                said == [[], []] and signature in hover and offered in items, (said, hover, items[:20]))
        said, _, _, edited = server(11)
        used = (edited - opened) / 10
        print("     a program that names %s of %s: of the processor, %.0f ms from the start to the first edit, %.0f ms for an edit" % (member, language, opened, used), flush=True)
        c.check("%s: an edit of the program takes less than 150 ms of the processor" % language, said == [[]] * 12 and used < 150, (said, used))


RENAMED_MAIN = """using interop.c;
using interop.rust;

import physics.{step, Vec2, GRAVITY}
import words.{most_used}
import util.{increase, Shape, Place, LIMIT}
include clib as c

var speed = Vec2(x: 3.0, y: 0.0);
Vec2 at = step(Vec2(x: 0.0, y: 1.0), ref speed, 0.5);
print(at.x + GRAVITY);
for (count in most_used("a b a", 2)) {
    print(count.word);
}
Shape shape = Shape("round");
shape.name = "square";
print(shape.size(scale: 2.0));
print(increase(LIMIT, by: 2));
Place place = Place(row: 1, column: 2);
print(c.power(3.0, exponent: 1.0));
c.File? file = c.fopen("x", "r");
enum Color { Red, Green, Custom(Int, Int) }
fun name(paint: Color): String {
    return match (paint) {
        Color.Red => "red",
        Color.Green => "green",
        Color.Custom(first, second) => "${first + second}"
    };
}
print(name(Color.Custom(1, 2)));
class Holder {
    var shape: Shape;
    init(shape: Shape) {
        this.shape = shape;
    }
    fun grow(by: Float): Float {
        return this.shape.size(by) + by;
    }
}
Holder holder = Holder(shape);
print(holder.grow(by: 2.0));
fun blocks(shape: Int, deep: Bool): Int {
    if (deep) {
        var total = shape;
        return total;
    }
    var total = shape + 1;
    return total;
}
print(blocks(1, true) + blocks(2, deep: false));
for (shape in 0..2) {
    print(shape);
}
"""


def check_every_rename(c, frog, work):
    """Renames every name of a program, one at a time: it must still compile each time."""
    import re
    program = Program(frog, work, "renames", {"physics.h": PHYSICS, "words.rs": WORDS, "util.flet": UTIL, "clib.flet": CLIB, "main.flet": RENAMED_MAIN})
    names = ["util.flet", "clib.flet", "main.flet"]
    for name in names:
        d = program.errors(name, program.open(name))
        if name == "main.flet":
            c.check("the program whose names are renamed: no diagnostic", d == [], d)
    kept = dict(program.texts)
    done, refused, broken = 0, set(), []
    for name in names:
        plain = re.sub(r'"[^"\n]*"|//[^\n]*|using interop[^\n]*', lambda found: " " * len(found.group()), kept[name])
        for word in re.finditer(r"[A-Za-z_]\w*", plain):
            place = utf16_position(plain, word.start())
            changed = program.rename_at(name, place, "zz_new")
            if not isinstance(changed, dict):
                refused.add(word.group())
                continue
            done += 1
            for file in sorted({"main.flet", *changed}):
                wrong = program.errors_now(file)
                if wrong != []:
                    broken.append((name, place["line"] + 1, word.group(), file, wrong))
            for file in changed:
                program.edit(file, kept[file])
    c.check("every name of a program renamed in turn (%d): it compiles each time" % done, done > 100 and broken == [], broken[:6])
    c.check("the names of C, of Rust and of the library are the ones refused", {"step", "Vec2", "GRAVITY", "most_used", "word", "print", "Float"} <= refused
            and not {"Shape", "size", "by", "scale", "total", "Custom", "File", "power", "exponent", "grow", "c"} & refused, sorted(refused))
    program.client.stop()


def check_long_header(c, frog, work):
    """The time of an answer and of an edit with a header of 10,000 lines."""
    rows = ["#include <stdint.h>"]
    count = 0
    while len(rows) < 10000:
        rows += ["/** Thing %d: what it holds. */" % count, "typedef struct { double x; int count; const char *name; } Thing%d;" % count, "",
                 "typedef struct Holder%d Holder%d;" % (count, count), "#define LIMIT_%d %d" % (count, count), "/** Makes thing %d," % count, " *  in steps.",
                 " *  @param at where", " *  @return the thing */", "Thing%d make_thing_%d(int at, const char *name);" % (count, count),
                 "int holder_%d_add(Holder%d *holder, Thing%d thing, double weight);" % (count, count, count), "Holder%d *holder_%d_new(void);" % (count, count),
                 "void holder_%d_free(Holder%d *holder);" % (count, count), "enum Mode%d { MODE%d_ON, MODE%d_OFF = 7 };" % (count, count, count), ""]
        count += 1
    main = 'using interop.c;\n\nimport big.{make_thing_3, LIMIT_4}\n\nprint(make_thing_3(1, "a").x);\nprint(LIMIT_4);\n'
    files = {"big.h": "\n".join(rows) + "\n", "main.flet": main}

    def server(edits):
        """A server that opens the program, answers a hover and checks it, then each edit: what it said, how long the hover and
        each edit took, and what it took of the processor from its start to its end, in ms (0 on Windows, which does not tell)."""
        before = os.times()
        program = Program(frog, work, "long", files)
        began = time.perf_counter()
        since = program.open("main.flet")
        said = program.hover("main.flet", "make_thing_3(", 0, 1)
        first = (time.perf_counter() - began) * 1000
        found = program.errors("main.flet", since)
        times = []
        for i in range(edits):
            began = time.perf_counter()
            program.errors("main.flet", program.edit("main.flet", main + "\n" * (i % 2) + "// %d\n" % i))
            times.append((time.perf_counter() - began) * 1000)
        items = program.complete("main.flet", "import big.{make_thing_4|}") if edits > 0 else []
        program.client.stop()
        after = os.times()
        used = (after.children_user + after.children_system - before.children_user - before.children_system) * 1000
        return said, found, items, first, sorted(times), used

    said, found, _, first, _, opened = server(0)
    _, _, items, again, times, edited = server(20)
    used = (edited - opened) / 20
    print("     a header of %d lines, %d names: first answer %.0f ms, an edit to its diagnostics %.0f ms (median; best %.0f, worst %.0f); of the processor, %.0f ms from the start to the first diagnostics, %.0f ms for an edit" %
          (len(rows), count * 8, min(first, again), times[len(times) // 2], times[0], times[-1], opened, used), flush=True)
    c.check("a header of 10,000 lines: hover and diagnostics are right", "in steps" in said and found == [], (said, found))
    # The processor's time, which another program that runs lengthens less than the clock's.
    c.check("a header of 10,000 lines: the first check takes less than 1.5 s of the processor, an edit less than 150 ms", opened < 1500 and used < 150, (opened, used))
    c.check("a long list is cut to the names that hold what is typed", labels(items)[:1] == ["make_thing_4"] and len(items) < 200, len(items))


def memory_of(pid):
    """(resident bytes, private bytes) of a process: the working set and private usage on Windows, VmRSS and
    RssAnon on Linux; on a Mac, the resident size for both."""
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
    if sys.platform == "darwin":
        resident = subprocess.run(["ps", "-o", "rss=", "-p", str(pid)], capture_output=True, text=True).stdout.strip()
        return (int(resident or 0) * 1024,) * 2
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
    # A file of a language with a grammar, read and lowered again at each edit.
    dialogue_path = os.path.join(repo, "Editors", "Languages", "dialogue", "corpus", "tavern.dlg")
    dialogue_text = read_text(dialogue_path)
    dialogue_uri = uri_of(dialogue_path)
    client.notify("textDocument/didOpen", {"textDocument": {"uri": dialogue_uri, "languageId": "dialogue", "version": 1, "text": dialogue_text}})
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
        since = client.mark()
        client.notify("textDocument/didChange", {"textDocument": {"uri": dialogue_uri, "version": edit + 1},
                                                 "contentChanges": [{"text": dialogue_text.replace("{gold}", "{gond}") if edit % 2 else dialogue_text}]})
        client.diagnostics(dialogue_uri, since)
        client.request("textDocument/completion", {"textDocument": {"uri": dialogue_uri}, "position": position_of(dialogue_text, "-> bar", 0, 3)})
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
