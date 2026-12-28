"""The visitors of http_events/server.flet: requests.py <the server's address> <its process>. One line a check."""
import os, re, resource, signal, socket, sys, time

port, process = int(sys.argv[1].rsplit(":", 1)[1]), int(sys.argv[2])
resource.setrlimit(resource.RLIMIT_NOFILE, (4096, resource.getrlimit(resource.RLIMIT_NOFILE)[1]))
failures = 0


def check(what, wanted, came):
    global failures
    fine = wanted == came
    failures += not fine
    print(("ok    " if fine else "FAIL  ") + what)
    if not fine:
        print("      expected: %.600r\n      came:     %.600r" % (wanted, came))
    sys.stdout.flush()


def connect(small=False):
    link = socket.socket()
    if small:
        link.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 4096)
    link.settimeout(20)
    link.connect(("127.0.0.1", port))
    return link


def request(method, path, body=b""):
    return b"%s %s HTTP/1.1\r\nHost: x\r\nContent-Length: %d\r\n\r\n%s" % (method.encode(), path.encode(), len(body), body)


def until(link, end):
    """What comes until `end`, or until the server closes when it is None."""
    came = b""
    while end is None or not came.endswith(end):
        some = link.recv(65536)
        if not some:
            return came if end is None else came + b"<closed>"
        came += some
    return came


def ask(method, path, body=b"", link=None):
    link = link or connect()
    link.sendall(request(method, path, body))
    head = until(link, b"\r\n\r\n") if False else b""
    while b"\r\n\r\n" not in head:
        head += link.recv(65536)
    head, _, rest = head.partition(b"\r\n\r\n")
    length = int(re.search(rb"Content-Length: (\d+)", head).group(1)) if method != "HEAD" else 0
    while len(rest) < length:
        rest += link.recv(65536)
    return head, rest


def follow(path="/follow", first=b"data: hello\n\n", small=False):
    link = connect(small)
    link.sendall(request("GET", path))
    return link, until(link, first)


# The head, and the event that the handler sent before it ended.
one, came = follow()
head, _, said = came.partition(b"\r\n\r\n")
check("the head says what it is, and no length", [b"HTTP/1.1 200 OK", b"X-Frog: 1", b"Content-Type: text/event-stream",
    b"Cache-Control: no-cache", b"Date", b"Server: Froglet", b"X-Content-Type-Options: nosniff", b"Connection: close"],
    [re.sub(rb"^Date.*", b"Date", line) for line in head.split(b"\r\n")])
check("what the handler sends comes with it", b"data: hello\n\n", said)
two, _ = follow()
check("a call of somebody else sends to both", b"2 2", ask("POST", "/say", "é 🐸".encode())[1])
check("the first hears it", "data: é 🐸\n\n".encode(), until(one, b"\n\n"))
check("the second hears it", "data: é 🐸\n\n".encode(), until(two, b"\n\n"))
ask("POST", "/say?event=news", b"a\nb\r\nc\rd\n")
wanted = b"event: news\ndata: a\ndata: b\ndata: c\ndata: d\ndata: \n\n"
check("an event has its name, and its lines", wanted, until(one, b"\n\n"))
until(two, b"\n\n")
ask("POST", "/say", b"")
check("an event without data", b"data: \n\n", until(one, b"\n\n"))
until(two, b"\n\n")
link = connect()
check("a HEAD has the head alone, and its connection goes on", [False, b"plain"],
    [b"Content-Length" in ask("HEAD", "/follow", link=link)[0], ask("GET", "/plain", link=link)[1]])

# Time: an event goes when it is sent, and an open answer holds nobody.
took = []
for _ in range(50):
    start = time.perf_counter()
    writer = connect()
    writer.sendall(request("POST", "/say", b"now"))
    until(one, b"data: now\n\n")
    took.append((time.perf_counter() - start) * 1000)
    until(two, b"data: now\n\n")
    writer.close()
took.sort()
print("      an event, from the call to the other visitor: median %.2f ms, longest %.2f ms" % (took[25], took[-1]))

# Somebody leaves.
two.close()
time.sleep(0.2)
check("one who left hears nothing, and is let go", b"1 1", ask("POST", "/say", b"left")[1])
until(one, b"data: left\n\n")

# One who takes nothing: the others hear everything, at once, and this one is let go.
slow, _ = follow(small=True)
big, longest, heard = b"x" * 100000, 0, b""
for turn in range(60):
    start = time.perf_counter()
    heard = ask("POST", "/say", big)[1]
    longest = max(longest, time.perf_counter() - start)
    until(one, b"\n\n")
    if heard == b"1 1":
        break
check("one who takes nothing is let go once too much waits", b"1 1", heard)
check("and has held nobody", True, longest < 2)
slow.close()

# Ends.
check("close() ends them, and nothing is sent after", b"0 false", ask("POST", "/close")[1])
check("once what waited has gone out", b"data: bye\n\n", until(one, None))
one.close()
check("one that the program keeps nowhere ends by itself", True, follow("/dropped", b"data: only this\n\n")[1].endswith(b"only this\n\n"))
link, _ = follow("/dropped", b"data: only this\n\n")
check("and closes", b"", until(link, None))
link = connect()
link.sendall(request("GET", "/fails"))
check("a handler that fails after its head ends it", True, until(link, None).endswith(b"\r\n\r\ndata: before\n\n"))
link = connect()
link.sendall(request("GET", "/after"))
late = b"data: FLET3002 This response is open for events: its status and its headers have gone, and it has no other body.\n\n"
check("the rest of the response is refused after events(), and a wrong event too", late * 3 + b"data: the same\n\ndata: true\n\n" +
    b"data: FLET3002 An event's name must be one line.\n\ndata: FLET3002 An event has 1048576 bytes at most.\n\n",
    until(link, None).partition(b"\r\n\r\n")[2])

# Bytes.
head, body = ask("GET", "/bytes")
check("a body in bytes comes as it is", bytes(range(256)), body)
check("with its type and its headers", [True, True, True], [line in head for line in
    (b"Content-Type: image/png\r\n", b"Content-Encoding: identity\r\n", b"Content-Length: 256\r\n")])
head, body = ask("GET", "/nothing")
check("and may be empty", [b"HTTP/1.1 201 Created", b""], [head.split(b"\r\n")[0], body])
check("what is no byte, and what is no type, is refused",
    "\n".join(["FLET3002 The type of the response's bytes must be visible ASCII characters, such as image/png."] * 3 +
    ["FLET3002 The response's bytes must be from 0 to 255."] * 3 + ["FLET3002 The response's bytes must be a List<UInt8>."]).encode(),
    ask("GET", "/wrong")[1])

# The bound of open answers, which are nobody else's connections. (One of the server's is kept by /fails.)
links, refused = [], b""
start = time.perf_counter()
while len(links) < 1100 and not refused:
    link = connect()
    link.sendall(request("GET", "/many"))
    came = link.recv(65536)
    if came.startswith(b"HTTP/1.1 200"):
        links.append(link)
    else:
        refused = came
check("1024 answers stay open", 1024, len(links))
check("the next one is refused", [b"HTTP/1.1 503 Service Unavailable", b"Too many visitors follow this server.\n"],
    [refused.split(b"\r\n")[0], refused.partition(b"\r\n\r\n")[2]])
start = time.perf_counter()
check("and anybody else is answered", [b"plain"] * 200, [ask("GET", "/plain")[1] for _ in range(200)])
print("      200 of them, each with its own connection, in %.0f ms" % ((time.perf_counter() - start) * 1000))
links.pop().close()
time.sleep(0.2)
check("one who leaves gives the place back", True, follow("/many", b"\r\n\r\n")[1].startswith(b"HTTP/1.1 200"))

# Long without an event: a comment says that the answer is alive.
start = time.perf_counter()
check("nothing sent for 15 seconds: a comment comes", b":\n\n", until(links[-1], b"\n\n"))
print("      after %.1f s" % (time.perf_counter() - start))

# The end.
start = time.perf_counter()
os.kill(process, signal.SIGTERM)
check("told to stop, the server ends them all", {b""}, {until(link, None).replace(b":\n\n", b"") for link in links})
print("      in %.0f ms" % ((time.perf_counter() - start) * 1000))
sys.exit(failures > 0)
