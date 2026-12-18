#!/usr/bin/env bash
# capture_screen.sh: builds a project's screen for the web and writes one PNG per form of device and per theme, then
# one per scripted action (step U1.2 of Tools/FrogletEvals/DESIGN-INTERFACES.md).
#
#   capture_screen.sh [--frog "<command>"] [--browser <path>] <project dir> <out dir> [actions.json]
#
# The project holds a .fletx screen (and its .moss styles) at its top, or in a folder `site/` under it. The script
# copies the sources to a temporary folder, runs `frog build --target web`, serves the result on 127.0.0.1 (a free
# port) and drives a headless Chromium over its DevTools pipe, from Python's standard library. Nothing is installed
# and no network is used.
#
# Forms: `mobile` (390x844) and `desktop` (1280x800), plus `tablet` (820x1180) when a .moss file says @tablet or a
# file is named *.tablet.fletx. Themes: `light`, plus `dark` when a .moss file says @dark or @light. A form is
# emulated as the page reads it: touch and a coarse pointer for mobile and tablet. A theme is the system's
# preference (prefers-color-scheme).
#
# Files: <form>-<theme>.png, then <form>-<theme>-<NN>[-<name>].png after the action number NN. The same project
# gives the same names on every run. One line is printed per image: "<path> <width>x<height>".
#
# actions.json is a list, run in order on each form and theme, with a capture after each item:
#   [{"click": "#more"}, {"input": "#text", "text": "Buy milk", "name": "typed"}, {"key": "Enter"},
#    {"hover": "li"}, {"wait": 300}]
# "click", "input" and "hover" take a CSS selector; "input" replaces the field's text; "key" is Enter, Tab or
# Escape, sent to the focused element; "name" is added to the file name.
#
# Options
#   --frog "<command>"   the frog to build with (default: frog). Example: --frog "dotnet /path/to/frog.dll"
#   --browser <path>     a headless Chromium (default: $CAPTURE_BROWSER, then chromium, chromium-browser,
#                        google-chrome, chrome-headless-shell on PATH, then Playwright's under ~/.cache/ms-playwright)
#   CAPTURE_BROWSER_LIBS a folder of libraries the browser needs (default: ~/opt/chromium-libs/usr/lib/<arch>
#                        when it exists), put on the browser's LD_LIBRARY_PATH only
#
# Exit codes: 0 done; 1 the build failed; 2 this frog was built without MOSS (FLET1280); 3 no browser found, or it
# did not start; 4 python3 not found; 5 a capture or an action failed; 64 wrong arguments.
set -u

usage() { sed -n '2,34p' "$0" | sed 's/^# \{0,1\}//'; }

frog_command="frog"
browser="${CAPTURE_BROWSER:-}"
positional=()
while [ $# -gt 0 ]; do
    case "$1" in
        --frog)
            [ $# -ge 2 ] || { echo "capture_screen.sh: --frog needs a command" >&2; exit 64; }
            frog_command="$2"; shift 2 ;;
        --browser)
            [ $# -ge 2 ] || { echo "capture_screen.sh: --browser needs a path" >&2; exit 64; }
            browser="$2"; shift 2 ;;
        -h|--help) usage; exit 0 ;;
        -*) echo "capture_screen.sh: unknown option $1" >&2; exit 64 ;;
        *) positional+=("$1"); shift ;;
    esac
done
if [ ${#positional[@]} -lt 2 ] || [ ${#positional[@]} -gt 3 ]; then
    echo "usage: capture_screen.sh [--frog \"<command>\"] [--browser <path>] <project dir> <out dir> [actions.json]" >&2
    exit 64
fi
project="${positional[0]}"
out="${positional[1]}"
actions="${positional[2]:-}"
[ -d "$project" ] || { echo "capture_screen.sh: no project folder $project" >&2; exit 64; }
project="$(cd "$project" && pwd)"
if [ -n "$actions" ]; then
    [ -f "$actions" ] || { echo "capture_screen.sh: no actions file $actions" >&2; exit 64; }
    actions="$(cd "$(dirname "$actions")" && pwd)/$(basename "$actions")"
fi

# ───────────── the browser and Python, before any build ─────────────
if [ -z "$browser" ]; then
    for name in chromium chromium-browser google-chrome chrome-headless-shell; do
        if command -v "$name" >/dev/null 2>&1; then browser="$(command -v "$name")"; break; fi
    done
fi
if [ -z "$browser" ]; then
    for candidate in "$HOME"/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell \
                     "$HOME"/.cache/ms-playwright/chromium-*/chrome-linux64/chrome; do
        if [ -x "$candidate" ]; then browser="$candidate"; break; fi
    done
fi
if [ -z "$browser" ] || [ ! -x "$browser" ]; then
    echo "capture_screen.sh: no headless Chromium found${browser:+ at $browser}; give one with --browser <path>" >&2
    exit 3
fi
libs="${CAPTURE_BROWSER_LIBS:-}"
if [ -z "$libs" ] && [ -d "$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu" ]; then
    libs="$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu"
fi
command -v python3 >/dev/null 2>&1 || { echo "capture_screen.sh: python3 not found (it drives the browser)" >&2; exit 4; }

# ───────────── forms and themes the project declares ─────────────
forms="mobile,desktop"
if grep -qs '@tablet' $(find "$project" -name '*.moss' -not -path '*/web/*' 2>/dev/null) /dev/null ||
   [ -n "$(find "$project" -name '*.tablet.fletx' -not -path '*/web/*' 2>/dev/null | head -n 1)" ]; then
    forms="mobile,tablet,desktop"
fi
themes="light"
if grep -qsE '@dark|@light' $(find "$project" -name '*.moss' -not -path '*/web/*' 2>/dev/null) /dev/null; then
    themes="light,dark"
fi

# ───────────── build ─────────────
work="$(mktemp -d "${TMPDIR:-/tmp}/capture.XXXXXX")" || { echo "capture_screen.sh: cannot make a temporary folder" >&2; exit 1; }
trap 'rm -rf "$work"' EXIT
source_dir="$project"
if [ ! -f "$project/index.html" ] && [ -z "$(find "$project" -maxdepth 1 -name '*.fletx' | head -n 1)" ] &&
   [ -d "$project/site" ]; then
    source_dir="$project/site"
fi
mkdir -p "$work/site"
# The sources only: earlier outputs (web, site, out, build) and tool folders stay behind.
tar -C "$source_dir" --exclude=./web --exclude=./site --exclude=./out --exclude=./build --exclude=./.frog \
    --exclude=./.git -cf - . | tar -C "$work/site" -xf -
if command -v timeout >/dev/null 2>&1; then limit=(timeout 300); else limit=(); fi
# shellcheck disable=SC2086
(cd "$work" && "${limit[@]}" $frog_command build --target web site -o web) > "$work/build.log" 2>&1
status=$?
if [ $status -ne 0 ]; then
    if grep -q FLET1280 "$work/build.log"; then
        echo "capture_screen.sh: this frog was built without MOSS (FLET1280: no provider for .moss files); use a released frog, or one built with LILYFRAME_ROOT" >&2
        exit 2
    fi
    echo "capture_screen.sh: the build failed (exit $status):" >&2
    tail -n 20 "$work/build.log" >&2
    exit 1
fi
page=""
for name in app.html index.html; do
    if [ -f "$work/web/$name" ]; then page="$name"; break; fi
done
if [ -z "$page" ]; then
    page="$(cd "$work/web" && ls -1 *.html 2>/dev/null | head -n 1)"
fi
[ -n "$page" ] || { echo "capture_screen.sh: the build wrote no page: $(ls "$work/web" | tr '\n' ' ')" >&2; exit 1; }
mkdir -p "$out" || { echo "capture_screen.sh: cannot create $out" >&2; exit 64; }
out="$(cd "$out" && pwd)"

# ───────────── capture: Python serves the build and drives the browser over --remote-debugging-pipe ─────────────
cat > "$work/capture.py" <<'PYTHON'
import base64, fcntl, functools, json, os, re, signal, subprocess, sys, threading, time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

web, page, out_dir, forms, themes, actions_path, browser, libs, work = sys.argv[1:10]
SIZES = {"mobile": (390, 844), "tablet": (820, 1180), "desktop": (1280, 800)}
KEYS = {"Enter": (13, "\r"), "Tab": (9, ""), "Escape": (27, "")}
SETTLE = ("new Promise(r => (document.fonts ? document.fonts.ready : Promise.resolve()).then(() => "
          "requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(r, 150)))))")
chrome = None


def fail(code, message):
    sys.stderr.write("capture_screen.sh: " + message + "\n")
    sys.stderr.flush()
    stop_browser()
    os._exit(code)


# The browser is waited for: otherwise it can write its profile again after the temporary folder is removed.
def stop_browser():
    if chrome is None:
        return
    try:
        os.killpg(chrome.pid, signal.SIGKILL)   # the browser and its helper processes
    except OSError:
        pass
    try:
        chrome.wait(timeout=10)
    except subprocess.TimeoutExpired:
        pass


def browser_says():
    try:
        with open(os.path.join(work, "browser.log"), errors="replace") as log:
            lines = [l.strip() for l in log if l.strip()]
        return lines[0] if lines else "no message"
    except OSError:
        return "no message"


actions = []
if actions_path:
    try:
        with open(actions_path, encoding="utf-8") as f:
            actions = json.load(f)
    except (OSError, ValueError) as e:
        fail(64, f"cannot read {actions_path}: {e}")
    if not isinstance(actions, list) or not all(isinstance(a, dict) for a in actions):
        fail(64, "actions.json must hold a list of objects")


class Files(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".js": "text/javascript",
                      ".mjs": "text/javascript", ".wasm": "application/wasm", ".css": "text/css"}

    def log_message(self, *args):
        pass

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


# The browser reads its commands on fd 3 and writes its answers on fd 4, each message ending with a zero byte.
def high(fd):
    moved = fcntl.fcntl(fd, fcntl.F_DUPFD_CLOEXEC, 10)
    os.close(fd)
    return moved


to_r, to_w = (high(fd) for fd in os.pipe())
from_r, from_w = (high(fd) for fd in os.pipe())


def child():
    os.dup2(to_r, 3)
    os.dup2(from_w, 4)


env = dict(os.environ)
if libs:
    env["LD_LIBRARY_PATH"] = libs + (":" + env["LD_LIBRARY_PATH"] if env.get("LD_LIBRARY_PATH") else "")
try:
    chrome = subprocess.Popen(
        [browser, "--headless", "--no-sandbox", "--disable-gpu", "--remote-debugging-pipe",
         "--user-data-dir=" + os.path.join(work, "profile"), "--hide-scrollbars", "--no-first-run",
         "--no-default-browser-check", "--disable-extensions", "--disable-background-networking", "--disable-sync",
         "--mute-audio", "--font-render-hinting=none", "about:blank"],
        env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
        stderr=open(os.path.join(work, "browser.log"), "wb"), close_fds=False, start_new_session=True, preexec_fn=child)
except (OSError, subprocess.SubprocessError) as e:
    fail(3, "the browser did not start: " + str(e))
os.close(to_r)
os.close(from_w)
# The server starts after the browser: no thread runs while the browser's process is forked.
server = ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Files, directory=web))
threading.Thread(target=server.serve_forever, daemon=True).start()


class Gone(Exception):
    pass


class DevTools:
    def __init__(self):
        self.writer = os.fdopen(to_w, "wb")
        self.reader = os.fdopen(from_r, "rb")
        self.next = 1
        self.cond = threading.Condition()
        self.replies = {}
        self.events = []
        self.closed = False
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        buffer = b""
        while True:
            chunk = self.reader.read1(65536)
            if not chunk:
                with self.cond:
                    self.closed = True
                    self.cond.notify_all()
                return
            buffer += chunk
            while b"\0" in buffer:
                raw, _, buffer = buffer.partition(b"\0")
                message = json.loads(raw)
                with self.cond:
                    if "id" in message:
                        self.replies[message["id"]] = message
                    else:
                        self.events.append(message)
                    self.cond.notify_all()

    def send(self, method, params=None, session=None, timeout=30):
        with self.cond:
            number = self.next
            self.next += 1
        message = {"id": number, "method": method, "params": params or {}}
        if session:
            message["sessionId"] = session
        try:
            self.writer.write(json.dumps(message).encode() + b"\0")
            self.writer.flush()
        except OSError:
            raise Gone()
        deadline = time.monotonic() + timeout
        with self.cond:
            while number not in self.replies:
                if self.closed:
                    raise Gone()
                left = deadline - time.monotonic()
                if left <= 0:
                    raise RuntimeError(f"{method}: no answer within {timeout} s")
                self.cond.wait(left)
            reply = self.replies.pop(number)
        if "error" in reply:
            raise RuntimeError(method + ": " + reply["error"].get("message", ""))
        return reply.get("result", {})

    def wait_event(self, method, session, since, timeout):
        deadline = time.monotonic() + timeout
        with self.cond:
            while True:
                for m in self.events[since:]:
                    if m.get("method") == method and m.get("sessionId") == session:
                        return m.get("params", {})
                if self.closed:
                    raise Gone()
                left = deadline - time.monotonic()
                if left <= 0:
                    raise RuntimeError(f"no {method} within {timeout} s")
                self.cond.wait(left)


cdp = DevTools()


def evaluate(expression, s):
    r = cdp.send("Runtime.evaluate", {"expression": expression, "awaitPromise": True, "returnByValue": True}, s)
    if "exceptionDetails" in r:
        d = r["exceptionDetails"]
        raise RuntimeError("page script failed: " + (d.get("exception", {}).get("description") or d.get("text", "")))
    return r.get("result", {}).get("value")


def point(selector, s):
    p = evaluate(f"""(() => {{ const e = document.querySelector({json.dumps(selector)}); if (!e) return null;
        e.scrollIntoView({{ block: "center", inline: "center" }}); const b = e.getBoundingClientRect();
        return {{ x: b.left + b.width / 2, y: b.top + b.height / 2 }}; }})()""", s)
    if not p:
        raise RuntimeError("no element matches " + selector)
    return p["x"], p["y"]


def click(selector, s):
    x, y = point(selector, s)
    cdp.send("Input.dispatchMouseEvent", {"type": "mouseMoved", "x": x, "y": y}, s)
    for kind in ("mousePressed", "mouseReleased"):
        cdp.send("Input.dispatchMouseEvent", {"type": kind, "x": x, "y": y, "button": "left", "clickCount": 1}, s)


def act(step, s):
    if "click" in step:
        click(step["click"], s)
    elif "input" in step:
        click(step["input"], s)
        evaluate(f"""(() => {{ const e = document.querySelector({json.dumps(step["input"])}); e.focus();
            if (e.select) e.select(); }})()""", s)
        cdp.send("Input.insertText", {"text": str(step.get("text", ""))}, s)
    elif "hover" in step:
        x, y = point(step["hover"], s)
        cdp.send("Input.dispatchMouseEvent", {"type": "mouseMoved", "x": x, "y": y}, s)
    elif "key" in step:
        if step["key"] not in KEYS:
            raise RuntimeError(f"unknown key {step['key']} (Enter, Tab or Escape)")
        code, text = KEYS[step["key"]]
        down = {"type": "keyDown", "key": step["key"], "code": step["key"], "windowsVirtualKeyCode": code}
        if text:
            down["text"] = text
        cdp.send("Input.dispatchKeyEvent", down, s)
        cdp.send("Input.dispatchKeyEvent", {"type": "keyUp", "key": step["key"], "code": step["key"],
                                            "windowsVirtualKeyCode": code}, s)
    elif "wait" in step:
        time.sleep(float(step["wait"]) / 1000)
    else:
        raise RuntimeError("unknown action " + json.dumps(step))


def capture(form, theme, url):
    width, height = SIZES[form]
    touch = form != "desktop"
    target = cdp.send("Target.createTarget", {"url": "about:blank"})["targetId"]
    s = cdp.send("Target.attachToTarget", {"targetId": target, "flatten": True})["sessionId"]
    first_event = len(cdp.events)
    cdp.send("Page.enable", {}, s)
    cdp.send("Runtime.enable", {}, s)
    cdp.send("Emulation.setDeviceMetricsOverride", {"width": width, "height": height, "deviceScaleFactor": 1,
             "mobile": touch, "screenWidth": width, "screenHeight": height}, s)
    cdp.send("Emulation.setTouchEmulationEnabled", {"enabled": touch, "maxTouchPoints": 5 if touch else 1}, s)
    cdp.send("Emulation.setEmulatedMedia", {"features": [{"name": "prefers-color-scheme", "value": theme}]}, s)
    since = len(cdp.events)
    cdp.send("Page.navigate", {"url": url}, s)
    cdp.wait_event("Page.loadEventFired", s, since, 20)
    evaluate(SETTLE, s)
    said = evaluate('document.documentElement.getAttribute("data-form-factor")', s)
    if said is not None and said != form:
        sys.stderr.write(f"capture_screen.sh: warning: {form} asked, the page says data-form-factor={said}\n")
    base = f"{form}-{theme}"

    def shoot(name):
        data = cdp.send("Page.captureScreenshot", {"format": "png", "captureBeyondViewport": False}, s)["data"]
        file = os.path.join(out_dir, name + ".png")
        with open(file, "wb") as f:
            f.write(base64.b64decode(data))
        print(f"{file} {width}x{height}", flush=True)

    shoot(base)
    for i, step in enumerate(actions, 1):
        try:
            act(step, s)
            evaluate(SETTLE, s)
        except RuntimeError as e:
            raise RuntimeError(f"{base}, action {i}: {e}")
        suffix = "-" + re.sub(r"[^A-Za-z0-9_.-]+", "-", str(step["name"])) if step.get("name") else ""
        shoot(f"{base}-{i:02d}{suffix}")
    for m in cdp.events[first_event:]:
        if m.get("sessionId") != s:
            continue
        p = m.get("params", {})
        if m.get("method") == "Runtime.exceptionThrown":
            d = p.get("exceptionDetails", {})
            text = d.get("exception", {}).get("description") or d.get("text", "")
        elif m.get("method") == "Runtime.consoleAPICalled" and p.get("type") == "error":
            text = " ".join(str(a.get("value", a.get("description", ""))) for a in p.get("args", []))
        else:
            continue
        sys.stderr.write(f"capture_screen.sh: {base}: the page reported: {text}\n")
    cdp.send("Target.closeTarget", {"targetId": target})


try:
    cdp.send("Browser.getVersion", timeout=20)
except (Gone, RuntimeError):
    fail(3, "the browser did not start: " + browser_says())
url = f"http://127.0.0.1:{server.server_address[1]}/{page}"
try:
    for form in forms.split(","):
        for theme in themes.split(","):
            capture(form, theme, url)
except Gone:
    fail(5, "the browser stopped: " + browser_says())
except RuntimeError as e:
    fail(5, str(e))
try:
    cdp.send("Browser.close", timeout=3)
except (Gone, RuntimeError):
    pass
stop_browser()
server.shutdown()
PYTHON

python3 -I "$work/capture.py" "$work/web" "$page" "$out" "$forms" "$themes" "$actions" "$browser" "$libs" "$work"
exit $?
