#!/usr/bin/env node
"use strict";

// A stand-in for `pond view --serve --json` (Editors/PondEmbed/protocol-v1/README.md), for the extension's tests and
// its end-to-end run. FAKE_POND_MODE picks what it does:
//   serve (default)  listens on 127.0.0.1, prints the serve line, serves /embed, stops when stdin reaches EOF;
//   error            prints {"pond":1,"error":FAKE_POND_ERROR or "native-consent",…} and exits 3;
//   garbage          prints a log line on stdout instead of JSON, then waits;
//   silent           prints nothing and waits;
//   die              writes to stderr and exits 1.
// In serve mode the page speaks the protocol like Tadpole's embed: `ready` once loaded, and every message it receives
// written to stderr as `RECEIVED <payload>`. FAKE_POND_OPEN="file:line" makes it send one `open` after `hello`.
// The arguments it got are written to stderr as `ARGS <json>`.

const crypto = require("crypto");
const fs = require("fs");
const http = require("http");

const mode = process.env.FAKE_POND_MODE || "serve";
// FAKE_POND_RECORD: a file where every line below is appended too, for an end-to-end test to read.
const record = (line) => {
  process.stderr.write(`${line}\n`);
  if (process.env.FAKE_POND_RECORD) fs.appendFileSync(process.env.FAKE_POND_RECORD, `${line}\n`);
};
record(`ARGS ${JSON.stringify(process.argv.slice(2))}`);
const project = (() => {
  const at = process.argv.indexOf("--project");
  return at > 0 ? process.argv[at + 1] : process.cwd();
})();

if (mode === "error") {
  const error = process.env.FAKE_POND_ERROR || "native-consent";
  process.stdout.write(`${JSON.stringify({ pond: 1, error, message: `fake pond: ${error}`, command: "frog x pond view" })}\n`);
  process.exit(3);
}
if (mode === "die") {
  process.stderr.write("fake pond: something broke\n");
  process.exit(1);
}
if (mode === "garbage") {
  process.stdout.write("Indexing 42 files...\n");
}
if (mode !== "serve") {
  process.stdin.resume();
  process.stdin.on("end", () => process.exit(0));
  setInterval(() => {}, 1 << 30);
  return;
}

const token = crypto.randomBytes(16).toString("base64url");
const loopback = (value) => /^(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/u.test(value || "");
const allowedHost = (host) => host && (/^vscode-webview:\/\/[A-Za-z0-9-]+$/u.test(host) || host === "http://froglet-host.localhost");

function page(host) {
  const open = process.env.FAKE_POND_OPEN || "";
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>Tadpole (fake)</title>
<style>body{font-family:var(--font,sans-serif);background:var(--bg,#fff);color:var(--fg,#000)}</style></head>
<body><h1>fake Tadpole</h1><p id="state">waiting for hello</p><ul id="log"></ul>
<script>
const host = ${JSON.stringify(host)};
const openOnce = ${JSON.stringify(open)};
let greeted = false;
function send(envelope) {
  parent.postMessage({ froglet: "send", channel: "pond", payload: JSON.stringify(envelope) }, host);
}
function report(payload) {
  fetch("/received", { method: "POST", headers: { "X-Pond-Token": location.hash.slice(7) }, body: payload });
}
window.addEventListener("message", (event) => {
  if (event.origin !== host || !event.data || event.data.froglet !== "message" || event.data.channel !== "pond") return;
  report(event.data.payload);
  const message = JSON.parse(event.data.payload);
  if (message.type === "hello") {
    greeted = true;
    document.getElementById("state").textContent = "hello from " + message.host;
    if (openOnce) {
      const [file, line] = openOnce.split(":");
      send({ pond: 1, type: "open", file, line: Number(line) });
    }
    return;
  }
  if (!greeted) return;
  if (message.type === "theme") {
    document.body.style.setProperty("--bg", message.colors.background);
    document.body.style.setProperty("--fg", message.colors.foreground);
  }
  const item = document.createElement("li");
  item.textContent = event.data.payload;
  document.getElementById("log").appendChild(item);
});
send({ pond: 1, type: "ready", protocol: 1, views: ["file", "module", "map", "symbol"] });
</script></body></html>`;
}

const server = http.createServer((request, response) => {
  const url = new URL(request.url, "http://127.0.0.1");
  if (!loopback(request.headers.host) || (request.headers.origin && !loopback(request.headers.origin.replace(/^https?:\/\//u, "")))) {
    response.writeHead(403).end();
    return;
  }
  if (request.method === "GET" && url.pathname === "/embed") {
    const host = url.searchParams.get("host");
    if (!allowedHost(host)) {
      response.writeHead(400).end("bad host");
      return;
    }
    response.writeHead(200, {
      "Content-Type": "text/html; charset=utf-8",
      "Content-Security-Policy": "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'self' vscode-webview: vscode-file://vscode-app http://froglet-host.localhost",
    });
    response.end(page(host));
    return;
  }
  if (request.method === "POST" && url.pathname === "/received") {
    if (request.headers["x-pond-token"] !== token) {
      response.writeHead(401).end();
      return;
    }
    let body = "";
    request.on("data", (chunk) => { body += chunk; });
    request.on("end", () => {
      record(`RECEIVED ${body}`);
      response.writeHead(204).end();
    });
    return;
  }
  response.writeHead(404).end();
});

server.listen(0, "127.0.0.1", () => {
  const port = server.address().port;
  process.stdout.write(`${JSON.stringify({ pond: 1, url: `http://127.0.0.1:${port}/embed#token=${token}`, port, token, project })}\n`);
});
process.stdin.resume();
process.stdin.on("end", () => {
  record("STOPPED stdin closed");
  server.close();
  process.exit(0);
});
