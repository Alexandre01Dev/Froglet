"""Starts a program that serves, talks to it in raw bytes, stops it, and prints all that was said: what each connection
answered, what the program printed, how it ended.

    requests.py <cases> <a command that runs the program>...

<cases>: the name of a list below, or of an example (EXAMPLES). TERMINAL gives the program a terminal, and presses Ctrl+C.
The date, the port, the times and the place of a failure are masked: they are never the same.
"""
import os, pty, re, signal, socket, subprocess, sys, threading, time

END = b" HTTP/1.1\r\nHost: a\r\nConnection: close\r\n\r\n"
HOST = b" HTTP/1.1\r\nHost: a\r\n"
FORM = b"Content-Type: application/x-www-form-urlencoded\r\n"


def get(target, *headers):
    return b"GET " + target + HOST + b"".join(h + b"\r\n" for h in headers) + b"Connection: close\r\n\r\n"


def post(target, body, *headers, method=b"POST"):
    return method + b" " + target + HOST + b"".join(h + b"\r\n" for h in headers) + b"Connection: close\r\nContent-Length: %d\r\n\r\n" % len(body) + body


# A case is what a connection sends: bytes, a number of seconds to wait, "shut" to close the sending side, "read" to wait
# for a whole answer.
ANSWERS = [
    [get(b"/")], [get(b"/count")], [get(b"/nothing")], [get(b"/hello/Ann")], [get(b"/hello/%C3%A9%2Fb+c")], [get(b"/hello/")], [get(b"/hello")],
    [get(b"/hello/a/b")], [get(b"//hello//a")], [get(b"/a/b/c/d")], [get(b"/a/b/c/d/")], [get(b"/%C3%A9t%C3%A9/%F0%9F%90%B8")],
    [get(b"/%68ello/x")], [get(b"/Hello/x")], [get(b"/request?a=1&b=2&a=3&c&=d&&e=%C3%A9+%2B%26&f=g=h&%61=9", b"X-One: 1", b"x-one:  2\t", b"X-Two: \xe9", b"Empty:")],
    [get(b"/request?")], [get(b"/request??a=?")], [get(b"/any")], [b"* /any" + END], [b"get /any" + END],
    [post(b"/request", b"a=1&b=2+3&a=4&%C3%A9=%F0%9F%90%B8", FORM[:-2])], [post(b"/request?q=1", b"a=1", FORM[:-2] + b"; charset=utf-8")],
    [post(b"/request", b"a=1")], [post(b"/request", b"a=%ZZ", FORM[:-2])], [post(b"/request", b"a=\xff&b", FORM[:-2])], [post(b"/request", b"", FORM[:-2])],
    [post(b"/request", b"a=1", FORM[:-2], FORM[:-2])], [post(b"/request", b"a=1", b"Content-Type: APPLICATION/X-WWW-FORM-URLENCODED ;x")],
    [post(b"/request", "é🐸\0é".encode(), method=b"PUT")], [post(b"/request", b"\xff\xfe\xc3", method=b"PATCH")], [b"DELETE /request" + END],
    [post(b"/size", b"x" * 1048576)], [get(b"/json")], [get(b"/headers")], [get(b"/type")],
    [get(b"/status/204")], [get(b"/status/304")], [get(b"/status/299")], [get(b"/status/307")], [get(b"/status/418")], [get(b"/status/422")], [get(b"/status/599")], [get(b"/status/600")],
    [get(b"/index")], [get(b"/throw")], [get(b"/throw/%0A%1b%5B1m%C3%A9")], [get(b"/async")], [get(b"/later")], [get(b"/laterfail")], [get(b"/shown")], [get(b"/keep")], [get(b"/kept")], [get(b"/print")],
    [get(b"/nowhere")], [post(b"/nowhere", b"x")], [post(b"/hello/a", b"x")], [b"PUT /any" + END], [b"OPTIONS /request" + END],
    [b"HEAD /" + END], [b"HEAD /request" + END], [b"HEAD /nowhere" + END], [b"HEAD /size" + END], [b"HEAD /index" + END],
    # What follows a request, and when the connection stays.
    [b"GET /count" + HOST + b"\r\n", "read", b"GET /count" + HOST + b"\r\n", "read", get(b"/count")],
    [(b"GET /count" + HOST + b"\r\n") * 5 + get(b"/count")],
    [b"POST /size" + HOST + b"Content-Length: 5\r\n\r\nhello" + get(b"/count")],
    [b"POST /size" + HOST + b"Content-Length: 5\r\n\r\nhelloX" + get(b"/count")],
    [b"HEAD /count" + HOST + b"\r\n" + get(b"/count")], [b"GET /status/204" + HOST + b"\r\n" + get(b"/count")],
    [b"GET /count HTTP/1.0\r\n\r\n"], [b"GET /count HTTP/1.0\r\nConnection: keep-alive\r\n\r\n" + get(b"/count")],
    [b"GET /count" + HOST + b"Connection: Keep-Alive, CLOSE\r\n\r\n" + get(b"/count")], [b"\r\n\r\n" + get(b"/count")], [b"\n" + get(b"/count")],
    [b"GET /index" + HOST + b"\r\n" + get(b"/count")], [b"GET /nowhere" + HOST + b"\r\n" + get(b"/count")],
    # In pieces.
    [b"GET /cou", 0.1, b"nt HT", 0.1, b"TP/1.1\r", 0.1, b"\nHost: a\r\nConnection: close\r\n\r", 0.1, b"\n"],
    [b"POST /size" + HOST + b"Connection: close\r\nContent-Length: 10\r\n\r\nhel", 0.1, b"lo", 0.1, b"world"],
    [b"POST /size" + HOST + b"Connection: close\r\nExpect: 100-continue\r\nContent-Length: 5\r\n\r\n", 0.2, b"hello"],
    [b"POST /size" + HOST + b"Connection: close\r\nExpect: 100-Continue\r\n\r\n"], [b"POST /size HTTP/1.0\r\nExpect: 100-continue\r\nContent-Length: 5\r\n\r\n", 0.2, b"hello"],
    # A client that closes its side.
    ["shut"], [b"GET /cou", "shut"], [b"POST /size" + HOST + b"Content-Length: 5\r\n\r\nhel", "shut"], [b"GET /count" + HOST + b"\r\n", "shut"],
]

REFUSED = [
    [b"GET /\r\n\r\n"], [b"GET / HTTP/1.1\r\n\r\n"], [b"GET / HTTP/1.1\r\nHost: a\r\nHost: b\r\n\r\n"], [b"GET / HTTP/1.1\r\nhost:\r\nConnection: close\r\n\r\n"], [b"GET  /" + END], [b"GET / HTTP/1.1 \r\nHost: a\r\n\r\n"], [b" GET /" + END],
    [b"GET / HTTP/2.0\r\nHost: a\r\n\r\n"], [b"GET / HTTP/1.2\r\nHost: a\r\n\r\n"], [b"GET / HTTP/0.9\r\n\r\n"], [b"GET / http/1.1\r\nHost: a\r\n\r\n"], [b"GET / HTTP/11\r\nHost: a\r\n\r\n"], [b"GET / HTTP/1.x\r\nHost: a\r\n\r\n"],
    [b"G(T /" + END], [b"GET http://a/" + END], [b"OPTIONS *" + END], [b"GET /#a" + END], [b"GET /\xc3\xa9" + END], [b"GET /\x7f" + END], [b"GET /a\tb" + END],
    [b"GET /%" + END], [b"GET /%4" + END], [b"GET /%G1" + END], [b"GET /%ff" + END], [b"GET /%C0%AF" + END], [b"GET /?a=%" + END], [b"GET /?%ff=1" + END], [b"GET /%00" + END], [b"GET /hello/%2e%2e%2f" + END],
    [get(b"/", b"X : 1")], [get(b"/", b" X: 1")], [get(b"/", b"X: 1", b" folded")], [get(b"/", b"no colon")], [get(b"/", b": 1")], [get(b"/", b"X\xe9: 1")], [get(b"/", b"X: a\0b")], [get(b"/", b"X: a\rb")], [get(b"/", b"X: a\nY: b")], [get(b"/", b"X: a\x7fb")], [get(b"/", b"X: a\tb\xff")],
    [b"GET / HTTP/1.1\nHost: a\n\n", "shut"],
    [post(b"/size", b"hello", b"Content-Length: 5")], [post(b"/size", b"hello", b"Content-Length: 6")], [post(b"/size", b"hello", b"Transfer-Encoding: chunked")], [b"POST /size" + HOST + b"Transfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n"], [b"POST /size" + HOST + b"Transfer-Encoding: identity\r\n\r\n"], [b"POST /size" + HOST + b"transfer-encoding:\r\n\r\n"],
    [b"POST /size" + HOST + b"Content-Length: +5\r\n\r\nhello"],
    [b"POST /size" + HOST + b"Content-Length: -1\r\n\r\n"], [b"POST /size" + HOST + b"Content-Length: 5,5\r\n\r\nhello"], [b"POST /size" + HOST + b"Content-Length: 0x5\r\n\r\nhello"], [b"POST /size" + HOST + b"Content-Length:\r\n\r\n"], [b"POST /size" + HOST + b"Content-Length: 5 5\r\n\r\nhello"],
    [b"POST /size" + HOST + b"Connection: close\r\nContent-Length: 0000000000000000000000000000005\r\n\r\nhello"],
    [b"POST /size" + HOST + b"Content-Length: 1048577\r\n\r\n"], [b"POST /size" + HOST + b"Content-Length: 18446744073709551621\r\n\r\nhello"], [b"POST /size" + HOST + b"Content-Length: 999999999999999999999999999999999999999999\r\n\r\n"], [b"POST /size" + HOST + b"Content-Length: 4294967301\r\n\r\nhello"],
    [b"POST /size" + HOST + b"Expect: 200-ok\r\nContent-Length: 5\r\n\r\nhello"], [b"POST /size" + HOST + b"Expect: 100-continue\r\nExpect: 100-continue\r\nContent-Length: 5\r\n\r\nhello"], [b"POST /size" + HOST + b"Expect: 100-continue\r\nContent-Length: 2000000\r\n\r\n"],
    # The bounds of a head: 16384 bytes, 100 headers.
    [get(b"/size", *[b"X-%d: 1" % i for i in range(98)])], [get(b"/size", *[b"X-%d: 1" % i for i in range(99)])],
    [b"GET /nothing" + HOST + b"Connection: close\r\nX: " + b"a" * (16384 - 12 - 20 - 19 - 3) + b"\r\n\r\n"], [b"GET /nothing" + HOST + b"Connection: close\r\nX: " + b"a" * (16384 - 12 - 20 - 19 - 2) + b"\r\n\r\n"],
    [b"a" * 16388], [b"GET /nothing" + HOST + b"\r\n" + b"GET /" + b"a" * 20000 + HOST + b"\r\n"],
    [b"GET /?" + b"a&" * 8000 + END],
    [get(b"/stop")],
]

# What waits too long: each on its own connection, all at once.
SLOW = [
    [30], [b"\r\n\r\n", 30], [b"GET /hel", 30], [b"GET /hello/a" + HOST + b"\r\n", 30], [b"GET /hello/a" + HOST + b"\r\nGET /", 30], [b"POST /size" + HOST + b"Content-Length: 5\r\n\r\nhel", 45],
]


# The servers that the documentation shows.
EXAMPLES = {
    "std/http/server": [[get(b"/")], [get(b"/api/frogs")], [get(b"/api/frogs?color=blue")], [get(b"/frogs/%3Cb%3E")], [post(b"/echo", b"name=Ann+B", FORM[:-2])], [post(b"/echo", b"x")], [get(b"/none")], [b"PUT /echo" + END]],
    "notes/http/headers": [[get(b"/whoami", b"User-Agent: curl/8", b"Accept-Language: fr")], [get(b"/whoami")]],
    "notes/http/stop-on-request": [[get(b"/")], [get(b"/")]],
    "notes/http/vote-api": [[post(b"/votes/lily", b"")], [post(b"/votes/lily", b"")], [post(b"/votes/dart", b"")], [get(b"/votes")], [b"DELETE /votes" + END], [get(b"/votes")], [get(b"/votes/lily")]],
    "notes/http-server/form": [[get(b"/")], [post(b"/sign", b"name=Ann&text=%3Cb%3Ehi%3C%2Fb%3E", FORM[:-2])], [post(b"/sign", b"name=Ann&text=+", FORM[:-2])], [get(b"/")]],
    "notes/http-server/notes": [[get(b"/notes")], [post(b"/notes", b'{"text":"buy flies"}')], [post(b"/notes", b'{"text":"\\u00e9\\ud83d\\udc38"}')], [post(b"/notes", b"{")], [post(b"/notes", b'{"nope":1}')], [get(b"/notes/2")], [get(b"/notes/x")], [b"DELETE /notes/1" + END], [b"DELETE /notes/1" + END], [get(b"/notes")]],
    "notes/http-server/port": [[get(b"/health")]],
    "notes/http-server/wrap": [[get(b"/hello")], [get(b"/hello?name=Ann")], [get(b"/count")]],
    "notes/web-server/server": [[get(b"/primes?limit=30000")], [get(b"/primes?limit=12x")], [get(b"/primes")], [get(b"/primes?limit=99999999")]],
    "web_server": [[get(b"/")], [get(b"/api/frogs?color=green")], [get(b"/frogs/bullfrog")], [get(b"/frogs/%22%3E")], [post(b"/echo", b"name=Ann&message=%3Cscript%3E%0D%0A", FORM[:-2])], [post(b"/echo", b"plain")], [get(b"/no/%26")], [b"HEAD /" + END]],
}


def heads_end(data):
    """Where a whole answer ends in `data`, or None."""
    end = data.find(b"\r\n\r\n")
    if end < 0:
        return None
    length = re.search(rb"Content-Length: (\d+)", data[:end])
    end += 4 + (int(length.group(1)) if length else 0)
    return end if len(data) >= end else None


def talk(port, steps):
    """What a connection answers, and after how many seconds it closes."""
    try:
        s = socket.create_connection(("127.0.0.1", port))
    except OSError as refused:
        return b"<" + type(refused).__name__.encode() + b">", 0
    s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    got, seen, started = b"", 0, time.time()
    ended = b"<open>"
    try:
        limit = 60
        for step in steps:
            if isinstance(step, bytes):
                s.sendall(step)
            elif step == "shut":
                s.shutdown(socket.SHUT_WR)
            elif step == "read":
                s.settimeout(60)
                while heads_end(got[seen:]) is None:
                    part = s.recv(65536)
                    if not part:
                        break
                    got += part
                seen = len(got)
            elif step < 10:
                time.sleep(step)
            else:
                limit = step
        s.settimeout(limit)
        while True:
            part = s.recv(65536)
            if not part:
                ended = b"<closed>"
                break
            got += part
    except socket.timeout:
        pass
    except (ConnectionResetError, BrokenPipeError):
        ended = b"<reset>"
    s.close()
    return got + ended, time.time() - started


def shown(step):
    text = repr(step)
    return text if len(text) < 200 else text[:150] + "... " + str(len(step))


def masked(said, port):
    said = re.sub(rb"Date: \w{3}, \d\d \w{3} \d{4} \d\d:\d\d:\d\d GMT", b"Date: DATE", said)
    return said.decode("utf-8", "backslashreplace").replace("\r\n", "\n").replace(str(port), "PORT")


def terminal(command):
    """What a terminal shows from the program's first line on, when Ctrl+C is pressed after it has served."""
    pid, screen = pty.fork()
    if pid == 0:
        for name in ("CI", "GITHUB_ACTIONS", "GITLAB_CI", "TF_BUILD", "BUILDKITE", "NO_COLOR"):
            os.environ.pop(name, None)
        os.environ["TERM"] = "xterm"
        os.execvp(command[0], command)
    said, port, told = b"", None, False
    while True:
        try:
            part = os.read(screen, 4000)
        except OSError:
            break
        if not part:
            break
        said += part
        found = re.search(rb"http://[^ ]+:(\d+)\r?\n(?s:.*)Serving until", said)
        if found and port is None:
            port = int(found.group(1))
            talk(port, [get(b"/print")])
        # Ctrl+C throws away what the terminal has not shown yet.
        if b" ms)" in said and not told:
            told = True
            os.write(screen, b"\x03")
    status = os.waitpid(pid, 0)[1]
    said = said[max(said.find(b"http://"), 0):]
    print(repr(re.sub(rb"\(\d+\.\d ms\)", b"(N ms)", said).decode("utf-8", "backslashreplace").replace(str(port), "PORT")))
    print("ended", os.waitstatus_to_exitcode(status))


def main():
    cases, command = sys.argv[1], sys.argv[2:]
    # A script's background ignores Ctrl+C, and so would the program.
    signal.signal(signal.SIGINT, signal.default_int_handler)
    if cases == "TERMINAL":
        return terminal(command)
    program = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    printed, port = [], None
    while port is None:
        line = program.stdout.readline().decode()
        if not line:
            break
        found = re.search(r"http://[^ ]+:(\d+)\b", line)
        port = int(found.group(1)) if found else None
        printed.append(line.replace(f":{port}", ":PORT") if found else line)
    # Read as it comes: a program that prints more than a pipe holds would wait for whoever reads it.
    rest, errors = [], []
    readers = [threading.Thread(target=lambda: rest.append(program.stdout.read())), threading.Thread(target=lambda: errors.append(program.stderr.read()))]
    for reader in readers:
        reader.start()
    if port is not None and cases == "SLOW":
        answers = [None] * len(SLOW)

        def one(i):
            answers[i] = talk(port, SLOW[i])
        threads = [threading.Thread(target=one, args=(i,)) for i in range(len(SLOW))]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join()
        for steps, (said, seconds) in zip(SLOW, answers):
            nearest = min((5, 10, 30), key=lambda wait: abs(seconds - wait))
            print(">>>", ", ".join(map(shown, steps)))
            print(masked(said, port), f"after {nearest} seconds" if nearest - 0.5 <= seconds <= nearest * 1.5 + 2 else f"after {seconds:.1f} seconds")
    elif port is not None:
        for steps in EXAMPLES.get(cases) or globals()[cases]:
            print(">>>", ", ".join(map(shown, steps)))
            print(masked(talk(port, steps)[0], port))
    if port is not None and program.poll() is None:
        # A program whose servers have all stopped ends by itself.
        try:
            program.wait(30 if cases in ("REFUSED", "notes/http/stop-on-request") else 0.5)
        except subprocess.TimeoutExpired:
            program.send_signal(signal.SIGTERM if cases == "SLOW" else signal.SIGINT)
    code = program.wait()
    for reader in readers:
        reader.join()
    out = "".join(printed) + rest[0].decode("utf-8", "backslashreplace")
    out = re.sub(r"\(\d+\.\d ms\)", "(N ms)", out)
    out = re.sub(r"( failed: )\S*/(\w+\.flet:\d+:\d+ )", r"\1\2", out)
    # The one thing said otherwise on purpose: a path's control characters, which the C# frog writes as they are.
    out = out.replace("\n\x1b[1m", "%0A%1B[1m")
    print("--- printed")
    print(out)
    print("--- errors")
    print(errors[0].decode("utf-8", "backslashreplace"))
    print("--- ended", code)


main()
