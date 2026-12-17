"""Grades a screen (.fletx), a style sheet (.moss) or a plain page (.html) for frog-evals: the grader of the
froglet-screens, froglet-styles and html-screens suites.

    screen_grade.py [--browser <path>] [--build frog|none] <candidate> <task folder>

The task folder holds `given/` (the files the model did not write: the style sheet, the screen, the CSS) and
`checks.json`. A temporary project is made of the given files plus the candidate, saved as `app<extension>`
(`app.fletx`, `app.moss`, `app.html`). `checks.json` is either the list of steps, or an object
{"file": "<name>", "build": "frog"|"none", "checks": [...]} that names another file or the build.

1. The build. "frog" (the default): `frog build --target web` of the project. `frog check` takes `.flet` files
   only (it answers "is not a Froglet file" on a `.fletx`), so the web build is the check: its diagnostics are
   printed as the frog prints them, less the temporary folder, with one `code: FLETxxxx` (or `code: LFxxxx`)
   line per code. Exit 2. "none" (--build none, or "build": "none"): the project is served as it is.
2. The page (`app.html`) in a headless Chromium (driven over its DevTools pipe, Python's standard library only),
   served on 127.0.0.1, 1280x800, light theme. The steps run in order, actions and expectations:

       {"click": "#more"}  {"input": "#name", "text": "Ada"}  {"key": "Enter"}  {"hover": "#tab-b"}
       {"text": "#count", "equals": "3"}            {"text": "#echo", "contains": "HELLO"}
       {"count": "#items li", "equals": 2}          {"exists": "#panel"}
       {"visible": "#panel", "equals": false}       (absent, display:none or no box: not visible)
       {"style": "#card", "property": "display", "equals": "flex"}   (the computed style)

   A text is the element's textContent with runs of white space made one space and trimmed. An expectation is
   tried again for up to its "limit" in milliseconds (default 1500) before it counts as wrong. "input" replaces
   the field's text (it selects it, then types), as a person does.

Exit codes, as frog-evals' CommandGrader reads them: 0 passes; 2 does not compile (or the candidate is empty, or
uses a file outside its project); 3 the page throws (code: PageError); 4 a check or the build does not end
(code: Timeout); 1 a wrong value (code: WrongText, WrongStyle, MissingElement, WrongCount, WrongVisibility).
64 wrong arguments or a malformed checks.json; 70 the tools are missing (no frog with MOSS, no browser).

The frog is the command in FROG_SCREEN_FROG (default: frog). The browser: --browser, then CAPTURE_BROWSER, then
chromium, chromium-browser, google-chrome or chrome-headless-shell on PATH, then Playwright's under
~/.cache/ms-playwright (as capture_screen.sh finds it); CAPTURE_BROWSER_LIBS (default
~/opt/chromium-libs/usr/lib/<arch>-linux-gnu when it exists) goes on the browser's LD_LIBRARY_PATH only. The
temporary folder is always removed and the browser stopped by the PID it was started with. Standard library only.
"""

import fcntl
import functools
import glob
import json
import os
import platform
import re
import shlex
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

BUILD_LIMIT_SECONDS = 60
DEFAULT_CHECK_LIMIT_MS = 1500
RETRY_SECONDS = 0.05
LOAD_LIMIT_SECONDS = 10
KEYS = {"Enter": (13, "\r"), "Tab": (9, ""), "Escape": (27, ""), "Backspace": (8, "")}
ACTIONS = ("click", "input", "key", "hover")
EXPECTATIONS = ("text", "count", "exists", "visible", "style")
BUILDS = ("frog", "none")
SETTLE = "new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(r, 30))))"
PAUSE = threading.Event()   # never set: PAUSE.wait(t) waits t seconds between two tries of an expectation


class Refused(Exception):
    """The candidate or the task cannot be graded: an exit code and a message."""

    def __init__(self, code, message):
        super().__init__(message)
        self.code = code


# ───────────── the task: its checks and its project ─────────────

def describe(step):
    """One action or expectation in words, for the feedback."""
    if "input" in step:
        return f"type {json.dumps(step.get('text', ''))} into {step['input']}"
    if "click" in step:
        return f"click {step['click']}"
    if "key" in step:
        return f"press {step['key']}"
    if "hover" in step:
        return f"hover {step['hover']}"
    if "text" in step:
        how = "equal" if "equals" in step else "contain"
        return f"the text of {step['text']} should {how} {json.dumps(step.get('equals', step.get('contains')))}"
    if "count" in step:
        return f"{step['count']} should match {step['equals']} element(s)"
    if "exists" in step:
        return f"{step['exists']} should exist"
    if "visible" in step:
        return f"{step['visible']} should be {'visible' if step['equals'] else 'hidden or absent'}"
    if "style" in step:
        return f"the computed {step['property']} of {step['style']} should be {json.dumps(step['equals'])}"
    return json.dumps(step)


def parse_checks(data):
    """A task's checks.json, parsed: (file name or None, build or None, steps). Raises Refused (64)."""
    file_name = None
    build = None
    if isinstance(data, dict):
        file_name = data.get("file")
        build = data.get("build")
        data = data.get("checks")
        if file_name is not None and (not isinstance(file_name, str) or not safe_name(file_name)):
            raise Refused(64, "checks.json: \"file\" must be a plain file name")
        if build is not None and build not in BUILDS:
            raise Refused(64, "checks.json: \"build\" is \"frog\" or \"none\"")
    if not isinstance(data, list) or not data:
        raise Refused(64, "checks.json must hold a non-empty list of steps")
    steps = []
    for i, step in enumerate(data, 1):
        if not isinstance(step, dict):
            raise Refused(64, f"checks.json, step {i}: not an object")
        # "text" is also the text an "input" types.
        kinds = [k for k in ACTIONS + EXPECTATIONS if k in step and not (k == "text" and "input" in step)]
        if len(kinds) != 1:
            raise Refused(64, f"checks.json, step {i}: name exactly one of {', '.join(ACTIONS + EXPECTATIONS)}")
        kind = kinds[0]
        if not isinstance(step[kind], str) or not step[kind]:
            raise Refused(64, f"checks.json, step {i}: \"{kind}\" takes a selector (or a key name)")
        if kind == "key" and step["key"] not in KEYS:
            raise Refused(64, f"checks.json, step {i}: unknown key {step['key']} ({', '.join(KEYS)})")
        if kind == "input" and not isinstance(step.get("text"), str):
            raise Refused(64, f"checks.json, step {i}: \"input\" needs a \"text\"")
        if kind == "text" and (("equals" in step) == ("contains" in step)
                               or not isinstance(step.get("equals", step.get("contains")), str)):
            raise Refused(64, f"checks.json, step {i}: \"text\" needs one string \"equals\" or \"contains\"")
        if kind == "count" and (not isinstance(step.get("equals"), int) or isinstance(step.get("equals"), bool)):
            raise Refused(64, f"checks.json, step {i}: \"count\" needs an integer \"equals\"")
        if kind == "visible" and not isinstance(step.get("equals"), bool):
            raise Refused(64, f"checks.json, step {i}: \"visible\" needs \"equals\": true or false")
        if kind == "style" and not (isinstance(step.get("property"), str) and isinstance(step.get("equals"), str)):
            raise Refused(64, f"checks.json, step {i}: \"style\" needs a \"property\" and a string \"equals\"")
        if "limit" in step and (not isinstance(step["limit"], int) or isinstance(step["limit"], bool)
                                or step["limit"] <= 0):
            raise Refused(64, f"checks.json, step {i}: \"limit\" is a number of milliseconds")
        steps.append(dict(step, kind=kind))
    return file_name, build, steps


def safe_name(name):
    return bool(name) and "/" not in name and "\\" not in name and name not in (".", "..") and ":" not in name


# A quoted path after include, import, @import or use (Froglet, MOSS, CSS); a src, an href or a url() in a page.
INCLUDE = re.compile(r"""^\s*(?:@?import|include|use)\b[^\n"']*["']([^"'\n]*)["']""", re.MULTILINE)
LINKED = re.compile(r"""\b(?:src|href)\s*=\s*["']([^"'\n]*)["']|url\(\s*["']?([^"')\n]*)""", re.IGNORECASE)


def outside_files(candidate, project_files, linked=False):
    """The paths a candidate includes or imports (and with `linked`, links) that its project does not hold."""
    paths = [m.group(1) for m in INCLUDE.finditer(candidate)]
    if linked:
        paths += [m.group(1) if m.group(1) is not None else m.group(2) for m in LINKED.finditer(candidate)]
    bad = []
    for original in paths:
        path = original.strip().replace("\\", "/")
        if path == "" or path.startswith(("#", "data:")):
            continue
        parts = [p for p in path.split("/") if p not in ("", ".")]
        if (re.match(r"^[A-Za-z][A-Za-z0-9+.-]*:", path) or path.startswith(("/", "~")) or ".." in parts
                or "/".join(parts) not in project_files):
            bad.append(original)
    return bad


def given_files(task):
    """The relative paths (with /) of the task's given files."""
    root = os.path.join(task, "given")
    found = []
    for folder, _, files in os.walk(root):
        for name in files:
            found.append(os.path.relpath(os.path.join(folder, name), root).replace(os.sep, "/"))
    return sorted(found)


def compose(task, candidate, file_name, project):
    """Writes the given files and the candidate into the folder `project`. Raises Refused (2)."""
    if not candidate.strip():
        raise Refused(2, f"The file is empty: write the whole {file_name}.")
    files = given_files(task)
    known = set(files) | {file_name}
    bad = outside_files(candidate, known, linked=file_name.endswith((".html", ".css")))
    if bad:
        raise Refused(2, "The file uses a file outside its project: " + ", ".join(bad)
                      + ". It may use only " + ", ".join(sorted(known)) + ".")
    for rel in files:
        target = os.path.join(project, *rel.split("/"))
        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copyfile(os.path.join(task, "given", *rel.split("/")), target)
    with open(os.path.join(project, file_name), "w", encoding="utf-8", newline="\n") as f:
        f.write(candidate)


DIAGNOSTIC = re.compile(r"^\s*(?:error|warning)\s*\[?((?:FLET|LF)[A-Z]*\d+)\]?", re.MULTILINE)


def diagnostics(output, project):
    """The build's output less the temporary folder, and the codes of its errors, in order of appearance."""
    text = output.replace("\r\n", "\n")
    for prefix in (project + os.sep, project + "/", project):
        text = text.replace(prefix, "")
    codes = []
    for code in DIAGNOSTIC.findall(text):
        if code not in codes:
            codes.append(code)
    return text.strip(), codes


# ───────────── the browser ─────────────

def find_browser(given):
    if given:
        return given
    if os.environ.get("CAPTURE_BROWSER"):
        return os.environ["CAPTURE_BROWSER"]
    for name in ("chromium", "chromium-browser", "google-chrome", "chrome-headless-shell"):
        path = shutil.which(name)
        if path:
            return path
    home = os.path.expanduser("~")
    for pattern in (home + "/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell",
                    home + "/.cache/ms-playwright/chromium-*/chrome-linux64/chrome"):
        for path in sorted(glob.glob(pattern)):
            if os.access(path, os.X_OK):
                return path
    return None


def browser_libs():
    libs = os.environ.get("CAPTURE_BROWSER_LIBS", "")
    if not libs:
        candidate = os.path.expanduser(f"~/opt/chromium-libs/usr/lib/{platform.machine()}-linux-gnu")
        if os.path.isdir(candidate):
            libs = candidate
    return libs


class Gone(Exception):
    """The browser closed its pipe."""


class Slow(Exception):
    """The browser or the page did not answer in time."""


class Files(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".js": "text/javascript",
                      ".mjs": "text/javascript", ".wasm": "application/wasm", ".css": "text/css"}

    def log_message(self, *args):
        pass

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


def high(fd):
    moved = fcntl.fcntl(fd, fcntl.F_DUPFD_CLOEXEC, 10)
    os.close(fd)
    return moved


class Browser:
    """A headless Chromium over --remote-debugging-pipe: commands on its fd 3, answers on its fd 4."""

    def __init__(self, path, profile, log_path):
        self.process = None
        to_r, to_w = (high(fd) for fd in os.pipe())
        from_r, from_w = (high(fd) for fd in os.pipe())

        def child():
            os.dup2(to_r, 3)
            os.dup2(from_w, 4)

        env = dict(os.environ)
        libs = browser_libs()
        if libs:
            env["LD_LIBRARY_PATH"] = libs + (":" + env["LD_LIBRARY_PATH"] if env.get("LD_LIBRARY_PATH") else "")
        try:
            with open(log_path, "wb") as log:
                self.process = subprocess.Popen(
                    [path, "--headless", "--no-sandbox", "--disable-gpu", "--remote-debugging-pipe",
                     "--user-data-dir=" + profile, "--hide-scrollbars", "--no-first-run",
                     "--no-default-browser-check", "--disable-extensions", "--disable-background-networking",
                     "--disable-sync", "--mute-audio", "--font-render-hinting=none",
                     # A candidate's script must not reach the network: every request but one to the loopback
                     # address, where the page is served, goes to a proxy that does not exist.
                     "--proxy-server=127.0.0.1:1", "about:blank"],
                    env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=log, close_fds=False,
                    start_new_session=True, preexec_fn=child)
        finally:
            os.close(to_r)
            os.close(from_w)
        self.writer = os.fdopen(to_w, "wb")
        self.reader = os.fdopen(from_r, "rb")
        self.next = 1
        self.cond = threading.Condition()
        self.replies = {}
        self.events = []
        self.closed = False
        threading.Thread(target=self.pump, daemon=True).start()

    def pump(self):
        buffer = b""
        for chunk in iter(self.chunk, b""):
            buffer += chunk
            raw, sep, rest = buffer.partition(b"\0")
            while sep:
                message = json.loads(raw)
                with self.cond:
                    if "id" in message:
                        self.replies[message["id"]] = message
                    else:
                        self.events.append(message)
                    self.cond.notify_all()
                buffer = rest
                raw, sep, rest = buffer.partition(b"\0")
        with self.cond:
            self.closed = True
            self.cond.notify_all()

    def chunk(self):
        try:
            return self.reader.read1(65536)
        except (OSError, ValueError):
            return b""

    def send(self, method, params=None, session=None, timeout=10.0):
        with self.cond:
            number = self.next
            self.next += 1
        message = {"id": number, "method": method, "params": params or {}}
        if session:
            message["sessionId"] = session
        try:
            self.writer.write(json.dumps(message).encode() + b"\0")
            self.writer.flush()
        except (OSError, ValueError):
            raise Gone()
        with self.cond:
            if not self.cond.wait_for(lambda: number in self.replies or self.closed, timeout):
                raise Slow(f"{method}: no answer within {timeout:g} s")
            if number not in self.replies:
                raise Gone()
            reply = self.replies.pop(number)
        if "error" in reply:
            raise RuntimeError(method + ": " + reply["error"].get("message", ""))
        return reply.get("result", {})

    def loaded(self, session, since, timeout):
        """Returns once the page of `session` fired its load event; raises Slow after `timeout` seconds."""
        def fired():
            return self.closed or any(m.get("method") == "Page.loadEventFired" and m.get("sessionId") == session
                                      for m in self.events[since:])
        with self.cond:
            if not self.cond.wait_for(fired, timeout):
                raise Slow(f"the page did not load within {timeout:g} s")
            if self.closed:
                raise Gone()

    def stop(self):
        """Stops the browser and its helpers: the process group of the PID this object started."""
        if self.process is None:
            return
        try:
            os.killpg(self.process.pid, signal.SIGKILL)
        except OSError:
            pass
        try:
            self.process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            pass
        for stream in (self.writer, self.reader):
            try:
                stream.close()
            except OSError:
                pass
        self.process = None


class Page:
    def __init__(self, browser, session):
        self.b = browser
        self.s = session
        self.first_event = 0

    def evaluate(self, expression, timeout=5.0):
        r = self.b.send("Runtime.evaluate", {"expression": expression, "awaitPromise": True, "returnByValue": True},
                        self.s, timeout)
        if "exceptionDetails" in r:
            d = r["exceptionDetails"]
            raise RuntimeError(d.get("exception", {}).get("description") or d.get("text", ""))
        return r.get("result", {}).get("value")

    def errors(self):
        """What the page threw, or logged as an error, so far."""
        found = []
        for m in list(self.b.events[self.first_event:]):
            if m.get("sessionId") != self.s:
                continue
            p = m.get("params", {})
            if m.get("method") == "Runtime.exceptionThrown":
                d = p.get("exceptionDetails", {})
                found.append(d.get("exception", {}).get("description") or d.get("text", "uncaught exception"))
            elif m.get("method") == "Runtime.consoleAPICalled" and p.get("type") == "error":
                found.append(" ".join(str(a.get("value", a.get("description", ""))) for a in p.get("args", [])))
        return found

    def point(self, selector):
        return self.evaluate(f"""(() => {{ const e = document.querySelector({json.dumps(selector)}); if (!e) return null;
            e.scrollIntoView({{ block: "center", inline: "center" }}); const b = e.getBoundingClientRect();
            return {{ x: b.left + b.width / 2, y: b.top + b.height / 2, w: b.width, h: b.height }}; }})()""")

    def act(self, step):
        """Does an action; returns why it could not be done, or None."""
        kind = step["kind"]
        if kind == "key":
            self.press(step["key"])
            return None
        p = self.point(step[kind])
        if not p:
            return f"no element matches {step[kind]}"
        if p["w"] == 0 and p["h"] == 0:
            return f"{step[kind]} is not visible, so it cannot be used"
        x, y = p["x"], p["y"]
        self.b.send("Input.dispatchMouseEvent", {"type": "mouseMoved", "x": x, "y": y}, self.s)
        if kind == "hover":
            return None
        for event in ("mousePressed", "mouseReleased"):
            self.b.send("Input.dispatchMouseEvent",
                        {"type": event, "x": x, "y": y, "button": "left", "clickCount": 1}, self.s)
        if kind == "input":
            self.evaluate(f"""(() => {{ const e = document.querySelector({json.dumps(step['input'])});
                e.focus(); if (e.select) e.select(); }})()""")
            if step["text"]:
                self.b.send("Input.insertText", {"text": step["text"]}, self.s)
            else:
                self.press("Backspace")
        return None

    def press(self, key):
        code, text = KEYS[key]
        down = {"type": "keyDown", "key": key, "code": key, "windowsVirtualKeyCode": code}
        if text:
            down["text"] = text
        self.b.send("Input.dispatchKeyEvent", down, self.s)
        self.b.send("Input.dispatchKeyEvent", {"type": "keyUp", "key": key, "code": key,
                                               "windowsVirtualKeyCode": code}, self.s)

    def observe(self, step):
        """What the page shows for an expectation: (found, matches); found is None when no element matches."""
        kind = step["kind"]
        sel = json.dumps(step[kind])
        if kind == "count":
            found = self.evaluate(f"document.querySelectorAll({sel}).length")
            return found, found == step["equals"]
        if kind == "exists":
            found = self.evaluate(f"document.querySelector({sel}) !== null")
            return (True if found else None), bool(found)
        if kind == "visible":
            found = self.evaluate(f"""(() => {{ const e = document.querySelector({sel}); if (!e) return null;
                const b = e.getBoundingClientRect(); const c = getComputedStyle(e);
                return b.width > 0 && b.height > 0 && c.visibility !== "hidden"; }})()""")
            return found, bool(found) == step["equals"]
        if kind == "text":
            found = self.evaluate(f"""(() => {{ const e = document.querySelector({sel}); if (!e) return null;
                return e.textContent.replace(/\\s+/g, " ").trim(); }})()""")
            if found is None:
                return None, False
            return found, (found == step["equals"]) if "equals" in step else (step["contains"] in found)
        found = self.evaluate(f"""(() => {{ const e = document.querySelector({sel}); if (!e) return null;
            return getComputedStyle(e).getPropertyValue({json.dumps(step['property'])}); }})()""")
        return found, found == step["equals"]


WRONG_CODES = {"text": "WrongText", "count": "WrongCount", "visible": "WrongVisibility", "style": "WrongStyle",
               "exists": "MissingElement"}


def verdict(step, found):
    """The code and the words of a failed expectation."""
    kind = step["kind"]
    if found is None and kind != "count" and not (kind == "visible" and step["equals"] is False):
        return "MissingElement", "no element matches " + step[kind]
    if kind == "visible":
        return WRONG_CODES[kind], "visible" if found else "hidden"
    return WRONG_CODES[kind], json.dumps(found)


def run_checks(browser, url, steps):
    """Loads the page and runs the steps. Returns (exit code, lines to print)."""
    target = browser.send("Target.createTarget", {"url": "about:blank"})["targetId"]
    session = browser.send("Target.attachToTarget", {"targetId": target, "flatten": True})["sessionId"]
    page = Page(browser, session)
    page.first_event = len(browser.events)
    browser.send("Page.enable", {}, session)
    browser.send("Runtime.enable", {}, session)
    browser.send("Emulation.setDeviceMetricsOverride", {"width": 1280, "height": 800, "deviceScaleFactor": 1,
                 "mobile": False}, session)
    browser.send("Emulation.setEmulatedMedia", {"features": [{"name": "prefers-color-scheme", "value": "light"}]},
                 session)
    since = len(browser.events)
    browser.send("Page.navigate", {"url": url}, session)
    browser.loaded(session, since, LOAD_LIMIT_SECONDS)
    page.evaluate(SETTLE)
    done = []

    def where():
        return "when the page opens" if not done else "after: " + "; ".join(done)

    def thrown():
        errors = page.errors()
        if errors:
            return 3, ["code: PageError", f"The page throws {where()}:", *("  " + e.strip()[:600] for e in errors[:3])]
        return None

    for number, step in enumerate(steps, 1):
        if thrown():
            return thrown()
        if step["kind"] in ACTIONS:
            problem = page.act(step)
            if problem:
                return 1, ["code: MissingElement", f"Step {number} of {len(steps)} ({describe(step)}): {problem}",
                           f"  ({where()})"]
            page.evaluate(SETTLE)
            done.append(describe(step))
            continue
        deadline = time.monotonic() + step.get("limit", DEFAULT_CHECK_LIMIT_MS) / 1000
        found, ok = page.observe(step)
        while not ok and time.monotonic() < deadline:
            PAUSE.wait(RETRY_SECONDS)
            found, ok = page.observe(step)
        if not ok:
            if thrown():
                return thrown()
            code, shown = verdict(step, found)
            return 1, [f"code: {code}", f"Check {number} of {len(steps)} fails {where()}:",
                       f"  expected: {describe(step)}", f"  found:    {shown}"]
    return thrown() or (0, [])


# ───────────── the whole grade ─────────────

def build_frog(project, out, work):
    """Runs the frog's web build. Returns None when it built, or (exit code, text)."""
    frog = shlex.split(os.environ.get("FROG_SCREEN_FROG", "frog"))
    try:
        built = subprocess.run(frog + ["build", "--target", "web", ".", "-o", out], cwd=project,
                               capture_output=True, text=True, encoding="utf-8", errors="replace",
                               timeout=BUILD_LIMIT_SECONDS, stdin=subprocess.DEVNULL)
    except FileNotFoundError:
        return 70, f"no frog: {' '.join(frog)} (set FROG_SCREEN_FROG to a frog with MOSS)"
    except subprocess.TimeoutExpired:
        return 4, f"code: Timeout\nThe build did not end within {BUILD_LIMIT_SECONDS} s."
    text, codes = diagnostics(built.stdout + built.stderr, project)
    if "FLET1280" in codes:
        return 70, "This frog was built without MOSS (FLET1280): set FROG_SCREEN_FROG to a frog with MOSS.\n" + text
    if built.returncode != 0:
        return 2, "\n".join([text] + [f"code: {c}" for c in codes])
    return None


def grade(candidate_path, task, browser_path=None, build=None):
    """Grades one candidate. Returns (exit code, text to print)."""
    try:
        with open(os.path.join(task, "checks.json"), encoding="utf-8") as f:
            file_name, task_build, steps = parse_checks(json.load(f))
    except (OSError, ValueError) as e:
        return 64, f"cannot load {os.path.join(task, 'checks.json')}: {e}"
    except Refused as e:
        return e.code, str(e)
    build = build or task_build or "frog"
    try:
        with open(candidate_path, encoding="utf-8") as f:
            candidate = f.read().replace("\r\n", "\n")
    except (OSError, UnicodeDecodeError) as e:
        return 64, f"cannot load the candidate: {e}"
    if file_name is None:
        file_name = "app" + os.path.splitext(candidate_path)[1]

    work = tempfile.mkdtemp(prefix="screen-grade-")
    browser = None
    server = None
    try:
        project = os.path.join(work, "project")
        os.makedirs(project)
        try:
            compose(task, candidate, file_name, project)
        except Refused as e:
            return e.code, "code: Refused\n" + str(e)
        if build == "frog":
            out = os.path.join(work, "web")
            failed = build_frog(project, out, work)
            if failed:
                return failed
        else:
            out = project
        pages = sorted(n for n in os.listdir(out) if n.endswith(".html")) if os.path.isdir(out) else []
        if not pages:
            return 2, "code: NoPage\nThe build wrote no page: does the screen export fun App(): Node?"
        page = "app.html" if "app.html" in pages else pages[0]

        path = find_browser(browser_path)
        if not path or not os.access(path, os.X_OK):
            return 70, "no headless Chromium found; give one with --browser <path>"
        server = ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Files, directory=out))
        try:
            browser = Browser(path, os.path.join(work, "profile"), os.path.join(work, "browser.log"))
        except (OSError, subprocess.SubprocessError) as e:
            return 70, "the browser did not start: " + str(e)
        # The server's thread starts after the browser's fork: no thread runs while the process forks.
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            browser.send("Browser.getVersion", timeout=15)
        except (Gone, Slow, RuntimeError) as e:
            return 70, "the browser did not start: " + str(e)
        url = f"http://127.0.0.1:{server.server_address[1]}/{page}"
        try:
            code, lines = run_checks(browser, url, steps)
        except Slow as e:
            return 4, f"code: Timeout\nThe page did not answer: {e} (a loop that does not end?)"
        except Gone:
            return 3, "code: PageError\nThe browser stopped while running the page."
        except RuntimeError as e:
            return 3, f"code: PageError\nThe page could not be checked: {e}"
        return code, "\n".join(lines)
    finally:
        if browser is not None:
            browser.stop()
        if server is not None:
            server.shutdown()
            server.server_close()
        shutil.rmtree(work, ignore_errors=True)


class Stopped(Exception):
    """SIGTERM: the harness stops the grade; the browser and the folder are cleaned up on the way out."""


def stopped(signum, frame):
    raise Stopped()


def main(arguments):
    browser = None
    build = None
    while len(arguments) >= 2 and arguments[0] in ("--browser", "--build"):
        if arguments[0] == "--browser":
            browser = arguments[1]
        elif arguments[1] in BUILDS:
            build = arguments[1]
        else:
            print("screen_grade.py: --build is frog or none")
            return 64
        arguments = arguments[2:]
    if len(arguments) != 2:
        print("usage: screen_grade.py [--browser <path>] [--build frog|none] <candidate> <task folder>")
        return 64
    signal.signal(signal.SIGTERM, stopped)
    try:
        code, text = grade(arguments[0], arguments[1], browser, build)
    except Stopped:
        return 4
    if text:
        print(text)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
