#!/usr/bin/env bash
# The weight of the pages `frog build --target web` writes: a fixed set of pages built by <frog>, then, per page, one
# line per file written and their total, in bytes raw, with gzip -9 and with brotli quality 11 (tests/page_size.mjs,
# Node's zlib: only for measuring). Then each page is opened in headless Chromium (as Html.sh's click.py opens one,
# from a server on 127.0.0.1, every other host unreachable) and must show what it shows after a click or a key. Each
# page is built twice, as built by default (cut to what it uses) and with --keep-all, and a summary puts both totals
# side by side.
#
#   bash Tools/FrogCliSelfHost/tests/PageSize.sh <frog> <work folder>
#
# <frog> is a native frog of this tree (selfcompile.sh's frog-next) or tests/frog-hosted.sh (then every page is built
# by one hosted frog, `--batch`). <work folder> is made if missing; out/<page>/ holds each build, out/<page>.log its
# output. PAGE_SIZE_EXTRA="<name>|<input>|<page>|<actions>|<selector>|<text>" adds one page to the set (see PAGES below).
# Exit 1, with a line "FAIL <page>: ..." each, when a page does not build or does not show what it must.
set -u
usage="usage: PageSize.sh <frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work/out"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root

# The set: <name>|<input, from the repository root>|<the page the build writes>|<actions>|<CSS selector>|<its text after
# the actions>. An action is - (none), click:<selector> (the mouse on that element) or input:<selector>=<text> (the field's value set, then
# an input event).
PAGES=(
    "counter|Examples/Froglet/web_weight/counter/app.fletx|app.html|click:#plus click:#plus|#value|2"
    "filter|Examples/Froglet/web_weight/filter/app.fletx|app.html|input:#search=an|#matches|2 matches"
    "include-html|Examples/Froglet/web_one_runtime/main.flet|cart.html|click:#add click:#add|#total|2 x 2.5 = 5 (half: 2.5, pairs: 1)"
    "shared-store|Examples/Froglet/fletx/shared-store/app.fletx|app.html|-|p|Selected: "
)
if [ -n "${PAGE_SIZE_EXTRA:-}" ]; then PAGES+=("$PAGE_SIZE_EXTRA"); fi

field() { printf '%s' "$1" | cut -d'|' -f"$2"; }
absolute() { case "$1" in /*) printf '%s' "$1" ;; *) printf '%s' "$root/$1" ;; esac; }

# Each page is built twice: as `frog build --target web` writes it (the runtime and the module cut to what the page
# uses) and with --keep-all (everything, as before the cut), into out/<page> and out/<page>--keep-all.
BUILDS=()
for page in "${PAGES[@]}"; do
    BUILDS+=("$page|")
    BUILDS+=("$(field "$page" 1)--keep-all|$(printf '%s' "$page" | cut -d'|' -f2-6)|--keep-all")
done
PAGES=("${BUILDS[@]}")

# The builds.
: > "$work/batch.txt"
for page in "${PAGES[@]}"; do
    name=$(field "$page" 1)
    out="$work/out/$name"
    mkdir -p "$out"
    find "$out" -mindepth 1 -delete
    rm -f "$work/out/$name.log" "$work/out/$name.code"
    flag=$(field "$page" 7)
    printf 'build\t--target\tweb\t%s\t-o\t%s%s\n' "$(absolute "$(field "$page" 2)")" "$out" "${flag:+$'\t'$flag}" >> "$work/batch.txt"
done
if [ "$(basename "$frog")" = "frog-hosted.sh" ]; then
    bash "$frog" --batch "$work/batch.txt" > "$work/batch.log" 2>&1
    if ! grep -q "^frog-hosted-batch-done$" "$work/batch.log"; then
        # frog-hosted.sh drops what comes before the first run: a frog whose sources do not compile says nothing here.
        echo "FAIL  the hosted frog did not finish its batch (do its sources compile? run frog-hosted.sh build ... alone to see)"
    fi
    i=0
    for page in "${PAGES[@]}"; do
        name=$(field "$page" 1)
        awk -v i="$i" '$0 == "frog-hosted-run " i {on=1; next} on && $0 ~ "^frog-hosted-exit " i " " {exit} on' \
            "$work/batch.log" > "$work/out/$name.log"
        sed -n "s/^frog-hosted-exit $i \\(-\\{0,1\\}[0-9]*\\)\$/\\1/p" "$work/batch.log" > "$work/out/$name.code"
        i=$((i + 1))
    done
else
    for page in "${PAGES[@]}"; do
        name=$(field "$page" 1)
        input=$(absolute "$(field "$page" 2)")
        flag=$(field "$page" 7)
        (cd "$(dirname "$input")" && timeout 600 "$frog" build --target web "$input" -o "$work/out/$name" $flag) \
            > "$work/out/$name.log" 2>&1
        echo $? > "$work/out/$name.code"
    done
fi

failures=0
built=()
for page in "${PAGES[@]}"; do
    name=$(field "$page" 1)
    code=$(cat "$work/out/$name.code")
    if [ "$code" = "0" ] && [ -f "$work/out/$name/$(field "$page" 3)" ]; then
        built+=("$page")
        continue
    fi
    why=$(grep -m1 -i -E 'error|exception|fail' "$work/out/$name.log" || head -1 "$work/out/$name.log")
    echo "FAIL  $name: frog build --target web $(field "$page" 2) $(field "$page" 7) exited ${code:-without a code} and wrote no $(field "$page" 3): ${why:-no output}"
    failures=$((failures + 1))
done

# The sizes.
for page in "${built[@]}"; do
    name=$(field "$page" 1)
    echo "page $name ($(field "$page" 2) $(field "$page" 7))"
    node "$here/page_size.mjs" "$work/out/$name" | tee "$work/out/$name.size"
done
# Both totals side by side: the page as built, and with --keep-all.
echo "summary (bytes raw / gzip -9 / brotli 11)          as built                --keep-all"
for page in "${built[@]}"; do
    name=$(field "$page" 1)
    case "$name" in *--keep-all) continue ;; esac
    cut=$(awk '$1 == "total" {print $2 " / " $3 " / " $4}' "$work/out/$name.size" 2>/dev/null)
    all=$(awk '$1 == "total" {print $2 " / " $3 " / " $4}' "$work/out/$name--keep-all.size" 2>/dev/null)
    printf '  %-16s %28s %28s\n' "$name" "$cut" "${all:--}"
done

# The pages in a browser.
browser="${CAPTURE_BROWSER:-}"
if [ -z "$browser" ]; then
    for candidate in "$HOME"/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell \
                     "$HOME"/.cache/ms-playwright/chromium-*/chrome-linux64/chrome; do
        if [ -x "$candidate" ]; then browser="$candidate"; break; fi
    done
fi
libs="${CAPTURE_BROWSER_LIBS:-}"
if [ -z "$libs" ] && [ -d "$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu" ]; then
    libs="$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu"
fi
if [ -z "$browser" ] || ! command -v python3 > /dev/null 2>&1; then
    echo "skip  no headless Chromium or no python3: the pages are not opened"
else
    cat > "$work/open.py" <<'PYTHON'
# open.py <browser> <folder> <page> <selector> <actions...>: serves the folder on 127.0.0.1, opens the page in headless
# Chromium over its DevTools pipe (any other host unreachable: a dead proxy, no name resolved), does the actions,
# prints "text: <text of the element>", then the page's exceptions and the requests that left 127.0.0.1.
import fcntl, functools, json, os, shutil, signal, subprocess, sys, tempfile, threading, time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

browser, web, page, text_id = sys.argv[1:5]
actions = sys.argv[5:]
work = tempfile.mkdtemp(prefix="page-size.")


class Files(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".js": "text/javascript", ".css": "text/css"}

    def log_message(self, *args):
        pass


def high(fd):
    moved = fcntl.fcntl(fd, fcntl.F_DUPFD_CLOEXEC, 10)
    os.close(fd)
    return moved


to_r, to_w = (high(fd) for fd in os.pipe())
from_r, from_w = (high(fd) for fd in os.pipe())


def child():
    os.dup2(to_r, 3)
    os.dup2(from_w, 4)


chrome = subprocess.Popen(
    [browser, "--headless", "--no-sandbox", "--disable-gpu", "--remote-debugging-pipe",
     "--user-data-dir=" + os.path.join(work, "profile"), "--no-first-run", "--disable-extensions",
     "--proxy-server=http://127.0.0.1:9", "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
     "--disable-background-networking", "about:blank"],
    stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=False,
    start_new_session=True, preexec_fn=child)
os.close(to_r)
os.close(from_w)
server = ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Files, directory=web))
threading.Thread(target=server.serve_forever, daemon=True).start()
origin = "http://127.0.0.1:%d/" % server.server_address[1]
writer = os.fdopen(to_w, "wb")
reader = os.fdopen(from_r, "rb")
cond = threading.Condition()
replies, events, counter = {}, [], [0]


def read():
    buffer = b""
    while True:
        chunk = reader.read1(65536)
        if not chunk:
            return
        buffer += chunk
        while b"\0" in buffer:
            raw, _, buffer = buffer.partition(b"\0")
            message = json.loads(raw)
            with cond:
                (replies.__setitem__(message["id"], message) if "id" in message else events.append(message))
                cond.notify_all()


threading.Thread(target=read, daemon=True).start()


def send(method, params=None, session=None):
    counter[0] += 1
    number = counter[0]
    message = {"id": number, "method": method, "params": params or {}}
    if session:
        message["sessionId"] = session
    writer.write(json.dumps(message).encode() + b"\0")
    writer.flush()
    deadline = time.monotonic() + 20
    with cond:
        while number not in replies:
            if time.monotonic() > deadline:
                raise RuntimeError(method + ": no answer")
            cond.wait(1)
        reply = replies.pop(number)
    if "error" in reply:
        raise RuntimeError(method + ": " + reply["error"].get("message", ""))
    return reply.get("result", {})


def evaluate(session, expression):
    result = send("Runtime.evaluate", {"expression": expression, "returnByValue": True}, session)
    return result.get("result", {}).get("value")


code = 0
try:
    target = send("Target.createTarget", {"url": "about:blank"})["targetId"]
    session = send("Target.attachToTarget", {"targetId": target, "flatten": True})["sessionId"]
    send("Runtime.enable", None, session)
    send("Network.enable", None, session)
    send("Page.navigate", {"url": origin + page}, session)
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline and evaluate(session, "document.readyState") != "complete":
        time.sleep(0.1)
    time.sleep(1.0)
    for action in actions:
        kind, _, rest = action.partition(":")
        if kind == "click":
            box = evaluate(session, "(() => { const r = document.querySelector(%s).getBoundingClientRect(); "
                                    "return [r.x + r.width / 2, r.y + r.height / 2]; })()" % json.dumps(rest))
            for event in ("mouseMoved", "mousePressed", "mouseReleased"):
                send("Input.dispatchMouseEvent", {"type": event, "x": box[0], "y": box[1], "button": "left", "clickCount": 1}, session)
        elif kind == "input":
            element, _, value = rest.partition("=")
            evaluate(session, "(() => { const e = document.querySelector(%s); e.focus(); e.value = %s; "
                              "e.dispatchEvent(new Event('input', {bubbles: true})); })()" % (json.dumps(element), json.dumps(value)))
        time.sleep(0.2)
    print("text: " + str(evaluate(session, "document.querySelector(%s)?.textContent" % json.dumps(text_id))))
except Exception as e:
    print("failed: " + str(e))
    code = 5
with cond:
    for event in events:
        if event.get("method") == "Runtime.exceptionThrown":
            details = event["params"]["exceptionDetails"]
            print("exception: " + str(details.get("exception", {}).get("description", details.get("text"))))
        elif event.get("method") == "Network.requestWillBeSent":
            url = event["params"]["request"]["url"]
            if not url.startswith(origin) and not url.startswith("data:"):
                print("outside: " + url)
try:
    os.killpg(chrome.pid, signal.SIGKILL)
except OSError:
    pass
server.shutdown()
shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
PYTHON
    for page in "${built[@]}"; do
        name=$(field "$page" 1)
        id=$(field "$page" 5)
        want=$(field "$page" 6)
        read -r -a actions <<< "$(field "$page" 4)"
        LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/open.py" "$browser" \
            "$work/out/$name" "$(field "$page" 3)" "$id" "${actions[@]}" > "$work/out/$name.browser" 2>&1
        got=$(sed -n 's/^text: //p' "$work/out/$name.browser" | head -1)
        if [ "$got" = "$want" ] && ! grep -q -E '^(exception|outside|failed): ' "$work/out/$name.browser"; then
            echo "pass  $name opens: $id reads \"$got\" after: $(field "$page" 4)"
        else
            echo "FAIL  $name opens: $id reads \"$got\", not \"$want\": $(grep -m2 -E '^(exception|outside|failed): ' "$work/out/$name.browser" | tr '\n' ' ')"
            failures=$((failures + 1))
        fi
    done
fi

if [ "$failures" -gt 0 ]; then
    echo "$failures failure(s): see $work/out/<page>.log and <page>.browser"
    exit 1
fi
echo "all ${#PAGES[@]} pages built and showed what they must"
