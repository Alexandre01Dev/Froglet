"""An application, for Embed.sh: a page or a script made by `frog embed`, opened from its bytecode (the runner
libfletvm_dom) or its native library, with a small document written here as the host of std.dom's table
(Docs/froglet/c-abi.md, "Pages"). It keeps what the program sends and answers what it asks at once.

    p = open_program(root, "hud", runner)          the bytecode; without `runner`, the native library
    p.post("lf:set", ["health", 73]); p.take()     [("lf:value", ["health", 73])]
"""
import ctypes as C
import json
import os
import sys
from html.parser import HTMLParser


class Call(C.Structure):
    _fields_ = [("op", C.c_uint32), ("reserved", C.c_uint32), ("node", C.c_int64), ("other", C.c_int64), ("number", C.c_int64),
                ("text", C.POINTER(C.c_char)), ("text_length", C.c_size_t), ("text2", C.POINTER(C.c_char)), ("text2_length", C.c_size_t)]


class Result(C.Structure):
    _fields_ = [("status", C.c_int32), ("has_text", C.c_int32), ("value", C.c_int64), ("text", C.c_char_p), ("text_length", C.c_size_t),
                ("nodes", C.POINTER(C.c_int64)), ("node_count", C.c_size_t)]


class Text(C.Structure):
    _fields_ = [("utf8", C.c_void_p), ("length", C.c_size_t)]


HOST = C.CFUNCTYPE(None, C.c_void_p, C.POINTER(Call), C.POINTER(Result))
VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"}


class Node:
    def __init__(self, tag, text=""):
        self.tag, self.text, self.up = tag, text, None
        self.attributes, self.style, self.children, self.listeners = {}, {}, [], []

    def put(self, child, at=None):
        for one in list(child.children) if child.tag == "#fragment" else [child]:
            if one.up:
                one.up.children.remove(one)
            one.up = self
            if at is None:
                self.children.append(one)
            else:
                self.children.insert(at, one)
                at += 1

    def drop(self):
        if self.up:
            self.up.children.remove(self)
            self.up = None

    def copy(self):
        made = Node(self.tag, self.text)
        made.attributes = dict(self.attributes)
        for child in self.children:
            made.put(child.copy())
        return made

    def elements(self):
        return [c for c in self.children if not c.tag.startswith("#")]

    def all(self):
        """What is under it in the document: what a template holds is not in it."""
        for child in self.children if self.tag != "template" else []:
            yield child
            yield from child.all()

    def words(self):
        return self.text if self.tag == "#text" else "".join(c.words() for c in self.children)

    def fits(self, selector):
        if selector.startswith("#"):
            return self.attributes.get("id") == selector[1:]
        if selector.startswith("."):
            return selector[1:] in self.attributes.get("class", "").split()
        if selector.startswith("["):
            name, _, value = selector[1:-1].partition("=")
            return name in self.attributes and (not value or self.attributes[name] == value.strip("\"'"))
        return self.tag == selector


class Reader(HTMLParser):
    def __init__(self, root):
        super().__init__(convert_charrefs=True)
        self.at = root

    def handle_starttag(self, tag, attributes):
        node = Node(tag)
        node.attributes = {k: v or "" for k, v in attributes}
        self.at.put(node)
        if tag not in VOID:
            self.at = node

    def handle_startendtag(self, tag, attributes):
        self.handle_starttag(tag, attributes)
        if tag not in VOID:
            self.at = self.at.up

    def handle_endtag(self, tag):
        at = self.at
        while at.up and at.tag != tag:
            at = at.up
        if at.up:
            self.at = at.up

    def handle_data(self, data):
        self.at.put(Node("#text", data))

    def handle_comment(self, data):
        self.at.put(Node("#comment", data))


class Program:
    def __init__(self, library, prefix, bytecode, html, answers):
        self.nodes, self.answers = [None], answers or {}
        self.document = Node("#document")
        Reader(self.document).feed(html)
        root = next((n for n in self.document.elements() if n.tag == "html"), None)
        if root is None:
            root = Node("html")
            self.document.put(root)
        for name in ("head", "body"):
            if not any(n.tag == name for n in root.elements()):
                root.put(Node(name))
        self.root, self.body = root, next(n for n in root.elements() if n.tag == "body")
        self.sent, self.logged, self.receivers, self.timers, self.events = [], [], [], [], {}
        self.asked, self.keep = [], []
        self.library, self.prefix = C.CDLL(library), prefix
        self.call = HOST(self.host)
        self.runtime = C.c_void_p()
        self.need(self.f("runtime_create")(C.byref(self.runtime)), "runtime_create")
        if bytecode:
            why = Text()
            path = bytecode.encode()
            self.need(self.f("open")(self.runtime, path, C.c_size_t(len(path)), C.byref(why)), "open")
            text = C.string_at(why.utf8, why.length).decode()
            if text:
                raise RuntimeError("open: " + text)
        self.need(self.f("dom_attach")(self.runtime, self.call, None), "dom_attach")
        self.need(self.f("start")(self.runtime), "start")

    def f(self, name):
        return getattr(self.library, self.prefix + "_" + name)

    def error(self):
        code, message = self.f("error_code"), self.f("error_message")
        code.restype = message.restype = C.c_char_p
        return "%s: %s" % ((code(self.runtime) or b"").decode(), (message(self.runtime) or b"").decode())

    def need(self, status, what):
        if status:
            raise RuntimeError("%s: %s" % (what, self.error() if self.runtime else status))

    # What an application does.
    def post(self, channel, payload):
        """Every receiver hears it, and the timers due run; the errors of the program, in words."""
        payload = (payload if isinstance(payload, str) else json.dumps(payload, ensure_ascii=False)).encode()
        errors = []
        for receiver in list(self.receivers):
            if self.f("dom_message")(self.runtime, C.c_int64(receiver), channel.encode(), C.c_size_t(len(channel.encode())), payload, C.c_size_t(len(payload))):
                errors.append(self.error())
        return errors + self.settle()

    def settle(self, turns=4):
        errors = []
        for _ in range(turns):
            due, self.timers = self.timers, [t for t in self.timers if t[2]]
            for number, listener, again in due:
                if self.f("dom_dispatch")(self.runtime, C.c_int64(listener), C.c_int64(0)):
                    errors.append(self.error())
        return errors

    def fire(self, node, kind):
        errors, at = [], node
        self.nodes.append({"type": kind, "target": node})
        event = len(self.nodes) - 1
        while at is not None:
            for name, listener in list(at.listeners):
                if name == kind and self.f("dom_dispatch")(self.runtime, C.c_int64(listener), C.c_int64(event)):
                    errors.append(self.error())
            at = at.up
        return errors + self.settle()

    def take(self):
        """What the program sent since the last time, its payload read when it is JSON."""
        sent, self.sent = self.sent, []
        return sent

    def find(self, selector):
        return next((n for n in self.root.all() if n.fits(selector)), None)

    # What a page's host does.
    def number(self, node):
        if node is None:
            return 0
        if node not in self.nodes:
            self.nodes.append(node)
        return self.nodes.index(node)

    def host(self, _, call, result):
        call, result = call.contents, result.contents
        C.memset(C.byref(result), 0, C.sizeof(Result))
        first = call.text[:call.text_length].decode() if call.text else ""
        second = call.text2[:call.text2_length].decode() if call.text2 else ""
        try:
            self.answer(call.op, self.nodes[call.node] if call.node < len(self.nodes) else None, call.other, call.number, first, second, result)
        except Exception as error:  # A host answers a refusal, it does not fall.
            result.status = 1
            self.say(result, "%s in operation %d" % (error or type(error).__name__, call.op))

    def say(self, result, text):
        self.keep = [text.encode()]
        result.text, result.text_length, result.has_text = self.keep[0], len(self.keep[0]), 1

    def answer(self, op, node, other, number, first, second, result):
        node = self.document if node is None else node
        if op in (1, 7, 200, 201):
            result.value = self.number(self.document)
        elif op in (2, 3):
            self.timers.append((len(self.timers) + 1, other, op == 3))
            result.value = len(self.timers)
        elif op == 4:
            self.timers = [t for t in self.timers if t[0] != number]
        elif op == 5:
            try:
                self.sent.append((first, json.loads(second)))
            except ValueError:
                self.sent.append((first, second))
        elif op == 6:
            self.receivers.append(other)
        elif op in (10, 11, 60):
            selector = "#" + first if op == 10 else first
            result.value = self.number(next((n for n in node.all() if n.fits(selector)), None))
        elif op in (12, 61, 65):
            found = node.elements() if op == 65 else [n for n in node.all() if n.fits(first)]
            self.keep = [(C.c_int64 * max(1, len(found)))(*[self.number(n) for n in found])]
            result.nodes, result.node_count = self.keep[0], len(found)
        elif op in (13, 19, 20):
            result.value = self.number(Node(first) if op == 13 else Node("#text", first) if op == 19 else Node("#fragment"))
        elif op in (14, 15):
            result.value = self.number(self.body if op == 14 else self.root)
        elif op == 30:
            node.listeners.append((first, other))
        elif op == 31:
            node.listeners = [l for l in node.listeners if l != (first, other)]
        elif op == 40:
            self.say(result, node.words())
        elif op == 41:
            if node.tag == "#text":
                node.text = first
            else:
                for child in list(node.children):
                    child.drop()
                node.put(Node("#text", first))
        elif op in (42, 44, 73):
            self.say(result, node.attributes.get({42: "id", 44: "class", 73: "value"}[op], ""))
        elif op in (43, 45, 74):
            node.attributes[{43: "id", 45: "class", 74: "value"}[op]] = first
        elif op == 46:
            self.say(result, node.tag.upper())
        elif op == 47:
            if first.startswith("lf:app "):
                self.at_once(json.loads(first[7:]), result)
            elif first in node.attributes:
                self.say(result, node.attributes[first])
        elif op == 48:
            node.attributes[first] = second
        elif op == 49:
            node.attributes.pop(first, None)
        elif op in (50, 63):
            result.value = first in node.attributes if op == 50 else node.fits(first)
        elif op in (52, 53):
            child = self.nodes[other] if other else Node("#text", first)
            node.put(child, None if op == 52 else 0)
            result.value = other
        elif op in (160, 161):
            node.put(Node("#text", first), None if op == 160 else 0)
        elif op == 54:
            node.drop()
        elif op == 55:
            for child in list(node.children):
                child.drop()
        elif op == 56:
            before = self.nodes[number] if number else None
            node.put(self.nodes[other], node.children.index(before) if before else None)
            result.value = other
        elif op in (57, 58, 59):
            at = node.up.children.index(node)
            node.up.put(self.nodes[other], at + (op == 59))
            if op == 57:
                node.drop()
        elif op == 64:
            result.value = self.number(node.up if node.up and not node.up.tag.startswith("#") else None)
        elif op in (66, 67):
            found = node.elements()
            result.value = self.number(found[0 if op == 66 else -1] if found else None)
        elif op in (68, 69):
            beside = node.up.elements()
            at = beside.index(node) + (1 if op == 68 else -1)
            result.value = self.number(beside[at] if 0 <= at < len(beside) else None)
        elif op == 70:
            result.value = len(node.elements())
        elif op == 71:
            result.value = self.number(node.copy() if number else Node(node.tag))
        elif op == 72:
            held = Node("#fragment")
            for child in node.children:
                held.put(child.copy())
            result.value = self.number(held)
        elif op in (100, 101, 102, 103):
            names = node.attributes.get("class", "").split()
            there = first in names
            if op != 103:
                want = {100: True, 101: False, 102: not there if number < 0 else bool(number)}[op]
                names = [n for n in names if n != first] + ([first] if want else [])
                node.attributes["class"] = " ".join(names)
                there = want
            result.value = there
        elif op == 110:
            node.style[first] = second
        elif op == 111:
            self.say(result, node.style.pop(first, ""))
        elif op == 112:
            self.say(result, node.style.get(first, ""))
        elif op == 120:
            self.say(result, node["type"])
        elif op in (121, 122):
            result.value = self.number(node["target"])
        elif op in (133, 134):
            pass
        elif op in (150, 151):
            self.logged.append(("log" if op == 150 else "error", first))
        else:
            raise ValueError("the document of the test has no such thing")

    def at_once(self, question, result):
        name, given = question
        self.asked.append((name, given))
        if name not in self.answers:
            return
        try:
            self.say(result, "=" + json.dumps(self.answers[name](*given), ensure_ascii=False))
        except Exception as error:
            self.say(result, "!" + str(error))

    def close(self):
        self.f("runtime_destroy")(self.runtime)


def open_program(root, name, runner=None, answers=None):
    with open(os.path.join(root, ".lily", "embed", name + ".json")) as file:
        about = json.load(file)
    html = open(os.path.join(root, about["page"])).read() if about["kind"] == "page" else ""
    if runner:
        made = Program(runner, "fletvm_dom", os.path.join(root, about["bytecode"]), html, answers)
    else:
        made = Program(os.path.join(root, next(iter(about["native"].values()))), about["prefix"], None, html, answers)
    made.about = about
    return made
