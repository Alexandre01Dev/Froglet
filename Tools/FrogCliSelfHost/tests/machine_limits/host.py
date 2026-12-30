"""Drives FletVm's embedding library (Tools/FletVm/Embed.flet) and its page runner through their C ABI, for
MachineLimits.sh. One process runs one thing, so that a crash is seen by the shell.

    host.py limits <libfletvm_embed> <guest.fletbc> <thread stack in KB>
    host.py free <libfletvm_embed> <guest.fletbc>
    host.py run <libfletvm_embed> <file.fletbc>      (what its top level prints)
    host.py mutate <libfletvm_embed or libfletvm_dom> <file.fletbc> <first seed> <count> <work folder>
    host.py forged <libfletvm_embed> <folder of forge.py's files>
    host.py page <libfletvm_dom> <page.fletbc>...
    host.py pair <libfletvm_dom> <keeping.fletbc> <work folder>
    host.py weight <libfletvm_dom> <keeping.fletbc> <work folder>      (macOS: what each copy takes)
"""
import ctypes
import os
import random
import re
import shutil
import subprocess
import sys
import threading
import time


class Text(ctypes.Structure):
    _fields_ = [("utf8", ctypes.c_void_p), ("length", ctypes.c_size_t)]


class Library:
    """One library opened, with its one runtime."""

    def __init__(self, path, name=None):
        """`name` is what its functions begin with, when the file was renamed."""
        self.name = name or os.path.basename(path).split(".")[0].removeprefix("lib")
        self.library = ctypes.CDLL(os.path.abspath(path))
        self.runtime = ctypes.c_void_p()
        self.raw("runtime_create", ctypes.byref(self.runtime))

    def raw(self, name, *arguments):
        function = getattr(self.library, f"{self.name}_{name}")
        function.restype = ctypes.c_int32
        return function(*arguments)

    def last_error(self):
        parts = []
        for part in ("error_code", "error_message"):
            function = getattr(self.library, f"{self.name}_{part}")
            function.restype = ctypes.c_char_p
            parts.append((function(self.runtime) or b"").decode("utf-8", "replace"))
        return ": ".join(parts)

    def call(self, name, *arguments, answer=ctypes.c_int64):
        """An export: its result, or a RuntimeError with the runtime's failure."""
        sent = []
        for argument in arguments:
            if isinstance(argument, str):
                data = argument.encode()
                sent += [ctypes.c_char_p(data), ctypes.c_size_t(len(data))]
            else:
                sent.append(ctypes.c_int64(argument))
        slot = answer() if answer else None
        status = self.raw(name, self.runtime, *sent, *([ctypes.byref(slot)] if answer else []))
        if status != 0:
            raise RuntimeError(self.last_error())
        if answer is None:
            return None
        if answer is Text:
            text = ctypes.string_at(slot.utf8, slot.length).decode("utf-8", "replace") if slot.utf8 else ""
            self.library[f"{self.name}_string_free"](ctypes.byref(slot))
            return text
        return slot.value


class Guest:
    """A module opened by the embedding library."""

    def __init__(self, library, path):
        self.library = library
        self.module = library.call("load", path)
        if self.module == 0:
            raise RuntimeError(self.failure())

    def failure(self):
        library = self.library
        place = ""
        if library.call("errorFile", answer=Text) != "":
            place = " @%s:%d:%d" % (os.path.basename(library.call("errorFile", answer=Text)),
                                    library.call("errorLine"), library.call("errorColumn"))
        return library.call("errorCode", answer=Text) + ": " + library.call("errorMessage", answer=Text) + place

    def run(self, function):
        library = self.library
        if library.call("invoke", self.module, library.call("lookup", self.module, function)) == 0:
            return self.failure()
        kind = library.call("resultKind")
        if kind == 2:
            return str(library.call("resultInt"))
        if kind == 3:
            return str(library.call("resultFloat", answer=ctypes.c_double))
        if kind == 4:
            return library.call("resultString", answer=Text)
        return "kind %d" % kind


def on_thread(kilobytes, work):
    """`work` on a thread of that stack: what a host's thread has. Python's own calls take a few KB of it."""
    threading.stack_size(kilobytes * 1024)
    outcome = []

    def run():
        try:
            work()
        except Exception as error:  # told by the main thread
            outcome.append(error)

    thread = threading.Thread(target=run)
    thread.start()
    thread.join()
    if outcome:
        raise outcome[0]


ENDLESS = ["spin", "spinCounting", "spinInFor", "spinOnCalls", "spinOnMembers", "spinOnConcat", "spinInCatch",
           "spinCaught", "spinInHash", "spinInSort", "spinInNatives", "spinInNames"]
BOUNDLESS = ["growList", "growMap", "doubleText", "repeatText", "padText", "joinTexts", "replaceText", "chainObjects",
             "readMore", "keep"]
BOTTOMLESS = ["recurse", "recurseInSort", "recurseInHash", "compareDeep"]


def limits(library_path, guest_path, kilobytes):
    library = Library(library_path)

    def work():
        guest = Guest(library, guest_path)
        problems = 0

        def expect(function, code, before):
            nonlocal problems
            start = time.monotonic()
            answer = guest.run(function)
            seconds = time.monotonic() - start
            again = guest.run("good")
            right = answer.startswith(code) and " @guest.flet:" in answer and again == "42" and seconds < 20
            problems += not right
            print(f"{'ok   ' if right else 'WRONG'} {before} {function}: {answer.splitlines()[0][:150]}"
                  + ("" if again == "42" else f" THEN good: {again}") + ("" if seconds < 20 else f" ({seconds:.0f} s)"))

        def told(function, code):
            nonlocal problems
            got = guest.run(function)
            right = got == f"{code} told after 999"
            problems += not right
            print(f"{'ok   ' if right else 'WRONG'} a catch can tell the host, {function}: {got[:150]}")

        library.call("limits", 200000, 0, answer=None)
        for function in ENDLESS:
            expect(function, "FLET5006: ", "steps")
        for function in ("tells", "tellsInSort"):
            told(function, "FLET5006")
        library.call("limits", 0, 64 << 20, answer=None)
        told("tellsMemory", "FLET5007")
        for function in BOUNDLESS:
            expect(function, "FLET5007: ", "memory")
            if function == "keep":
                guest.run("letGo")
        library.call("limits", 0, 0, answer=None)
        for function in BOTTOMLESS:
            expect(function, "FLET5003: ", "stack")
        library.call("limits", 50000000, 256 << 20, answer=None)
        for function in BOTTOMLESS:
            expect(function, "FLET5003: ", "stack, with limits")
        for function, answer in (("deep", "20000"), ("showDeep", None)):
            got = guest.run(function)
            right = got == answer if answer else got.isdigit()
            problems += not right
            print(f"{'ok   ' if right else 'WRONG'} runs {function}: {got[:150]}")
        for function, answer in (("mistake", "FLET2"), ("thrown", "GUEST2: on purpose @guest.flet:")):
            got = guest.run(function)
            right = got.startswith(answer) and " @guest.flet:" in got
            problems += not right
            print(f"{'ok   ' if right else 'WRONG'} place {function}: {got[:150]}")
        print("problems:", problems)

    on_thread(kilobytes, work)


def free(library_path, guest_path):
    """What a program in the sandbox reaches, and one outside of it."""
    library = Library(library_path)
    open_guest = Guest(library, guest_path)
    open_guest.run("time")
    time.sleep(0.03)
    print("before: speak", open_guest.run("speak"), "| wait", open_guest.run("wait"),
          "| time", "goes on" if float(open_guest.run("time")) >= 0.02 else "stands")
    sys.stdout.flush()
    library.call("sandbox", answer=None)
    for guest in (open_guest, Guest(library, guest_path)):
        print("in: speak", guest.run("speak"), "| printed", repr(library.call("printed", answer=Text)),
              "| time", guest.run("time"), "| wait", guest.run("wait")[:60], "| good", guest.run("good"))


def mutated(data, random_source):
    """The file with a few bytes changed, or cut, or with a piece of itself moved: seven kinds."""
    kind = random_source.randrange(7)
    data = bytearray(data)
    if kind == 0:
        return data[:random_source.randrange(len(data))]
    if kind == 1:
        at, size = random_source.randrange(len(data)), random_source.randrange(1, 40)
        piece = data[random_source.randrange(len(data)):][:size]
        data[at:at + len(piece)] = piece
        return data
    if kind == 2:
        at = random_source.randrange(len(data))
        del data[at:at + random_source.randrange(1, 8)]
        return data
    for _ in range(random_source.choice((1, 1, 1, 2, 3, 8))):
        at = random_source.randrange(12, len(data))
        if kind == 3:
            data[at] = random_source.randrange(256)
        elif kind == 4:
            data[at] ^= 1 << random_source.randrange(8)
        else:
            # A number keeps its length: the file stays well formed more often, and its meaning goes.
            data[at] = data[at] & 128 | random_source.randrange(128)
    return data


def run_functions(library, path):
    """The guest's functions called in the module of `path`: how many failed and answered, or None when it is refused."""
    module = library.call("load", path)
    if module == 0:
        return None
    failed = ran = 0
    for name in ENDLESS[:4] + BOUNDLESS[:3] + ["recurse", "recurseInSort", "deep", "showDeep", "mistake", "good", "speak"]:
        function = library.call("lookup", module, name)
        if function >= 0 and library.call("invoke", module, function) == 0:
            failed += 1
        else:
            ran += 1
    library.call("unload", module, answer=None)
    return failed, ran


def run_page(library, path):
    """The same for a page: its start, then messages to it."""
    try:
        page = Page(library, path)
    except Refused:
        return None
    except RuntimeError:
        return 1, 0
    if page.listener == 0:
        return 0, 1
    answers = [page.send_to("a", "one"), page.send_to("a", "two"), page.send_to("spin", "")]
    return answers.count(False), answers.count(True) + 1


def mutate(library_path, file_path, first, count, folder):
    library = Library(library_path)
    run = run_page if library.name == "fletvm_dom" else run_functions
    library.call("limits", 20000, 24 << 20, answer=None)
    library.call("sandbox", answer=None)
    with open(file_path, "rb") as file:
        good = file.read()
    marker = os.path.join(folder, "seed")
    refused = failed = ran = 0
    for seed in range(first, first + count):
        with open(marker, "w") as file:
            file.write(str(seed))
        path = os.path.join(folder, "mutated.fletbc")
        with open(path, "wb") as file:
            file.write(mutated(good, random.Random(seed)))
        start = time.monotonic()
        try:
            calls = run(library, path)
            if calls is None:
                refused += 1
            else:
                failed += calls[0]
                ran += calls[1]
        except RuntimeError as error:
            print(f"WRONG seed {seed}: {error}")
        seconds = time.monotonic() - start
        if seconds > 20:
            print(f"WRONG seed {seed}: {seconds:.0f} s")
    print(f"{count} files from seed {first}: {refused} refused, {count - refused} opened; calls: {failed} failed, {ran} answered")


def forged(library_path, folder):
    """forge.py's files: each answers or fails with words, and a guest opened before them still runs."""
    library = Library(library_path)
    library.call("limits", 200000, 512 << 20, answer=None)
    names = sorted(os.listdir(folder))
    for name in names:
        start = time.monotonic()
        try:
            guest = Guest(library, os.path.join(folder, name))
            answer = guest.run("callForged" if name.startswith("long-call") else "forged")
            again = guest.run("good")
        except RuntimeError as error:
            answer, again = f"not opened, {error}", "42"
        seconds = time.monotonic() - start
        print(f"{'ok   ' if again == '42' and seconds < 20 else 'WRONG'} {name.split('.')[0]}: {answer[:110]}"
              + ("" if seconds < 20 else f" ({seconds:.0f} s)"))


def page(library_path, *pages):
    """Pages run by the std.dom runner, whose limits come from the environment. No page is attached."""
    library = Library(library_path)
    for path in pages:
        answer = library.call("open", path, answer=Text)
        if answer == "":
            try:
                library.call("start", answer=None)
                answer = "started"
            except RuntimeError as error:
                answer = f"start: {error}"
        print(f"{os.path.basename(path)}: {answer} @{library.call('errorLine')}")


class DomCall(ctypes.Structure):
    _fields_ = [("op", ctypes.c_uint32), ("reserved", ctypes.c_uint32), ("node", ctypes.c_int64),
                ("other", ctypes.c_int64), ("number", ctypes.c_int64), ("text", ctypes.c_void_p),
                ("text_length", ctypes.c_size_t), ("text2", ctypes.c_void_p), ("text2_length", ctypes.c_size_t)]


class DomResult(ctypes.Structure):
    _fields_ = [("status", ctypes.c_int32), ("has_text", ctypes.c_int32), ("value", ctypes.c_int64),
                ("text", ctypes.c_char_p), ("text_length", ctypes.c_size_t), ("nodes", ctypes.c_void_p),
                ("node_count", ctypes.c_size_t)]


HOST = ctypes.CFUNCTYPE(None, ctypes.c_void_p, ctypes.POINTER(DomCall), ctypes.POINTER(DomResult))
SEND, ON_MESSAGE = 5, 6


class Refused(RuntimeError):
    """A page the runner did not open."""


class Page:
    """A page opened in a library of its own, attached to a host that keeps what it sends."""

    def __init__(self, library, page_path):
        self.library = library
        self.heard, self.listener = [], 0
        self.host = HOST(self.answer)
        said = self.library.call("open", page_path, answer=Text)
        if said:
            raise Refused(said)
        self.library.raw("dom_attach", self.library.runtime, self.host, None)
        self.library.call("start", answer=None)

    def answer(self, _, call, result):
        asked = call.contents
        if asked.op == ON_MESSAGE:
            self.listener = asked.other
        elif asked.op == SEND:
            self.heard.append(ctypes.string_at(asked.text2, asked.text2_length).decode())
        result.contents.value = 1

    def send_to(self, channel, payload):
        """A message to the page: whether it took it."""
        return self.library.raw("dom_message", self.library.runtime, ctypes.c_int64(self.listener),
                                channel.encode(), ctypes.c_size_t(len(channel)),
                                payload.encode(), ctypes.c_size_t(len(payload))) == 0

    def tell(self, channel, payload):
        """The last thing the page answered to a message, or its failure."""
        return self.heard[-1] if self.send_to(channel, payload) else self.library.last_error()


def copies(library_path, folder, count):
    """The library under other names. Its functions keep theirs: a host asks each copy for its own (dlsym)."""
    made = [library_path]
    for number in range(2, count + 1):
        end = os.path.splitext(library_path)[1]
        made.append(os.path.join(folder, f"libfletvm_dom_{number}{end}"))
        shutil.copyfile(library_path, made[-1])
    return made


def pair(library_path, page_path, folder):
    """Two pages at once, each in its own copy of the library: neither sees the other's globals, calls or failures."""
    first, second = (Page(Library(path, "fletvm_dom"), page_path) for path in copies(library_path, folder, 2))
    # (A runtime's handle is a number of its own library's table: two copies may give the same one.)
    places = [ctypes.cast(page.library.library.fletvm_dom_runtime_create, ctypes.c_void_p).value for page in (first, second)]
    print("two runtimes:", places[0] != places[1])
    same = True
    for turn in range(1, 501):
        same &= first.tell("a", f"a{turn}") == f"{turn} a1 a{turn}" and second.tell("b", f"b{turn}") == f"{turn} b1 b{turn}"
    print("calls in turn:", same)

    def work(page, letter, wrong):
        for turn in range(501, 5501):
            if page.tell(letter, f"{letter}{turn}") != f"{turn} {letter}1 {letter}{turn}":
                wrong.append(turn)

    # Python lets the other thread run while a library works.
    wrong = []
    threads = [threading.Thread(target=work, args=(page, letter, wrong)) for page, letter in ((first, "a"), (second, "b"))]
    for thread in threads:
        thread.start()
    for thread in threads:
        thread.join()
    print("on two threads:", not wrong)

    first.library.call("limits", 100000, 0, answer=None)
    print("one ends:", first.tell("spin", "").split(":")[0], "| the other:", second.tell("b", "last"))
    first.library.library["fletvm_dom_runtime_destroy"](first.library.runtime)
    print("one is gone, the other:", second.tell("b", "alone"))


def footprint():
    """This process's memory as the system counts it (dirty and compressed pages), in KB."""
    said = subprocess.run(["/usr/bin/footprint", "-f", "bytes", "-p", str(os.getpid())], capture_output=True, text=True).stdout
    return int(re.search(r"Footprint: (\d+) B", said).group(1)) // 1024


def pages_of(name):
    """What the pages of a loaded library take, by vmmap: resident, and dirty (its own to this process), in KB."""
    said = subprocess.run(["/usr/bin/vmmap", str(os.getpid())], capture_output=True, text=True).stdout
    resident = dirty = 0.0
    for line in said.splitlines():
        sizes = re.search(r"\[ *[\d.]+[KM] +([\d.]+)([KM]) +([\d.]+)([KM])", line)
        if sizes and line.rstrip().endswith(name):
            resident += float(sizes[1]) * (1024 if sizes[2] == "M" else 1)
            dirty += float(sizes[3]) * (1024 if sizes[4] == "M" else 1)
    return f"{resident:.0f} KB of the file resident, {dirty:.0f} KB of them dirty"


def weight(library_path, page_path, folder):
    kept, before = [], footprint()
    for path in copies(library_path, folder, 3):
        library = Library(path, "fletvm_dom")
        empty = footprint()
        page = Page(library, page_path)
        page.tell("a", "hello")
        full = footprint()
        kept += [library, page]
        name = os.path.basename(path)
        print(f"{name}: a runtime {empty - before} KB, its page {full - empty} KB more; {pages_of(name)}")
        before = footprint()


if __name__ == "__main__":
    what, *rest = sys.argv[1:]
    if what == "limits":
        limits(rest[0], rest[1], int(rest[2]))
    elif what == "free":
        free(*rest)
    elif what == "run":
        Guest(Library(rest[0]), rest[1])
    elif what == "mutate":
        mutate(rest[0], rest[1], int(rest[2]), int(rest[3]), rest[4])
    elif what == "forged":
        forged(*rest)
    elif what == "page":
        page(*rest)
    elif what == "pair":
        pair(*rest)
    elif what == "weight":
        weight(*rest)
    else:
        sys.exit(__doc__)
