# Opens a file in `frog lsp` and prints what the server first says of it.
import json, pathlib, subprocess, sys

frog, name = sys.argv[1], pathlib.Path(sys.argv[2]).resolve()
server = subprocess.Popen([frog, "lsp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)


def send(message):
    data = json.dumps({"jsonrpc": "2.0", **message}).encode()
    server.stdin.write(b"Content-Length: %d\r\n\r\n" % len(data) + data)
    server.stdin.flush()


send({"id": 1, "method": "initialize", "params": {"rootUri": name.parent.as_uri(), "capabilities": {}}})
send({"method": "initialized", "params": {}})
send({"method": "textDocument/didOpen", "params": {"textDocument": {"uri": name.as_uri(), "languageId": "froglet", "version": 1, "text": name.read_text()}}})
while True:
    length = 0
    while (line := server.stdout.readline().strip()):
        if line.lower().startswith(b"content-length:"):
            length = int(line.split(b":")[1])
    if length == 0:
        break
    message = json.loads(server.stdout.read(length))
    if message.get("method") == "textDocument/publishDiagnostics" and message["params"]["uri"] == name.as_uri():
        found = message["params"]["diagnostics"]
        print("\n".join(f"{one.get('code')} {one['message']}" for one in found) or "no error")
        break
server.kill()
