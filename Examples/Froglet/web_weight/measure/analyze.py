# analyze.py <browser> <folder> <page> <out.json> <actions...>: opens the page twice in headless Chromium (network
# blocked): once as built, with V8's precise block coverage of froglet-vm.js; once with an instrumented copy of
# froglet-vm.js that counts the Froglet functions, operations, type checks, members and natives run. Scratch tool.
import fcntl, functools, json, os, shutil, signal, subprocess, sys, tempfile, threading, time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

browser, web, page, out_path = sys.argv[1:5]
actions = sys.argv[5:]
work = tempfile.mkdtemp(prefix="ww-an.")
inst = os.path.join(work, "inst")
shutil.copytree(web, inst)
vm = open(os.path.join(inst, "froglet-vm.js")).read()


def patch(text, old, new):
    if old not in text:
        raise SystemExit("patch: not found: " + old)
    return text.replace(old, new, 1)


vm = "const __W=globalThis.__W={functions:{},ops:{},is:{},mem:{},natives:{}};\n" + vm
vm = patch(vm, "const frame=(F,args,cs)=>{", "const frame=(F,args,cs)=>{__W.functions[F.n]=(__W.functions[F.n]||0)+1;")
vm = patch(vm, "const b=C[ip*3+2];ip++;", "const b=C[ip*3+2];ip++;__W.ops[OPS[o]]=(__W.ops[OPS[o]]||0)+1;") if "const b=C[ip*3+2];ip++;" in vm else \
    patch(vm, "b=C[ip*3+2];ip++;", "b=C[ip*3+2];ip++;__W.ops[OPS[o]]=(__W.ops[OPS[o]]||0)+1;")
vm = patch(vm, "const $is=(v,t)=>{", "const $is=(v,t)=>{__W.is[t]=(__W.is[t]||0)+1;")
vm = patch(vm, "const $mem=(o,n,a,prop)=>{", "const $mem=(o,n,a,prop)=>{{const k=$tn(o)+\".\"+n;__W.mem[k]=(__W.mem[k]||0)+1}")
vm = patch(vm, "const FV=[];", "for(const id in M.natives){const g=NT[id],n=M.natives[id];NT[id]=(...a)=>{__W.natives[n]=(__W.natives[n]||0)+1;return g(...a)}}\nconst FV=[];")
open(os.path.join(inst, "froglet-vm.js"), "w").write(vm)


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
     "--proxy-server=http://127.0.0.1:9", "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1", "about:blank"],
    stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=False,
    start_new_session=True, preexec_fn=child)
os.close(to_r)
os.close(from_w)
servers = []
for folder in (web, inst):
    s = ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Files, directory=folder))
    threading.Thread(target=s.serve_forever, daemon=True).start()
    servers.append(s)
writer = os.fdopen(to_w, "wb")
reader = os.fdopen(from_r, "rb")
cond = threading.Condition()
replies, events, counter = {}, [], [0]


def read():
    buffer = b""
    while True:
        chunk = reader.read1(1 << 20)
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
    deadline = time.monotonic() + 30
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


def visit(server, coverage):
    target = send("Target.createTarget", {"url": "about:blank"})["targetId"]
    session = send("Target.attachToTarget", {"targetId": target, "flatten": True})["sessionId"]
    send("Runtime.enable", None, session)
    if coverage:
        send("Profiler.enable", None, session)
        send("Profiler.startPreciseCoverage", {"callCount": True, "detailed": True}, session)
    send("Page.navigate", {"url": "http://127.0.0.1:%d/%s" % (server.server_address[1], page)}, session)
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
    result = {"body": evaluate(session, "document.body.innerText")}
    if coverage:
        cov = send("Profiler.takePreciseCoverage", None, session)["result"]
        result["coverage"] = [s for s in cov if s["url"].endswith("froglet-vm.js") or s["url"].endswith(".js")]
    else:
        result["counts"] = evaluate(session, "JSON.stringify(globalThis.__W)")
    send("Target.closeTarget", {"targetId": target})
    return result


code = 0
out = {}
try:
    out["plain"] = visit(servers[0], True)
    out["instrumented"] = visit(servers[1], False)
except Exception as e:
    print("failed: " + str(e))
    code = 5
with cond:
    out["exceptions"] = [str(ev["params"]["exceptionDetails"].get("exception", {}).get("description", ev["params"]["exceptionDetails"].get("text")))
                         for ev in events if ev.get("method") == "Runtime.exceptionThrown"]
json.dump(out, open(out_path, "w"))
print("body:", (out.get("plain") or {}).get("body", "")[:200].replace("\n", " | "))
print("exceptions:", out["exceptions"])
try:
    os.killpg(chrome.pid, signal.SIGKILL)
except OSError:
    pass
for s in servers:
    s.shutdown()
shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
