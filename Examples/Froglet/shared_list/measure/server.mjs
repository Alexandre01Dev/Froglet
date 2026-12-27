// Measures a server of the shared list, whatever it is written in. Node 22 or later, no package.
//
//   node measure/server.mjs <address> <program> [arguments…]      node measure/server.mjs http://127.0.0.1:8830 ./shared-list
//
// The program is started five times. Each time: how long until it answers, its memory at rest, then the load. A connection
// sends its next request when the last answer is whole (HTTP/1.1, kept open). What the program writes goes to /dev/null.
import { spawn, execFileSync } from "node:child_process";
import net from "node:net";
import os from "node:os";

const [address, program, ...rest] = process.argv.slice(2);
if (!program) { console.error("usage: node server.mjs <address> <program> [arguments…]"); process.exit(2); }
const { hostname, port, host } = new URL(address);
const passes = Number(process.env.PASSES ?? 5), seconds = Number(process.env.SECONDS ?? 5);
const wait = (ms) => new Promise((done) => setTimeout(done, ms));

const post = (name, body) => `POST /call/${name} HTTP/1.1\r\nHost: ${host}\r\nContent-Type: application/json\r\nContent-Length: ${Buffer.byteLength(body)}\r\n\r\n${body}`;
const page = `GET / HTTP/1.1\r\nHost: ${host}\r\n\r\n`;

/** One answer to one request: its status, its body, and whether the connection stays open. */
function reader(onAnswer) {
    let held = Buffer.alloc(0);
    return (chunk) => {
        held = held.length ? Buffer.concat([held, chunk]) : chunk;
        for (;;) {
            const end = held.indexOf("\r\n\r\n");
            if (end < 0) return;
            const head = held.toString("latin1", 0, end).toLowerCase(), status = Number(head.slice(9, 12));
            let from = end + 4, to;
            const length = /\r\ncontent-length: *(\d+)/.exec(head);
            if (length) to = from + Number(length[1]);
            else if (status === 204 || status === 304) to = from;
            else if (/\r\ntransfer-encoding: *chunked/.test(head)) {
                const last = held.indexOf("0\r\n\r\n", from); // enough for these texts, which never hold it
                if (last < 0) return;
                to = last + 5;
            } else throw new Error("an answer without a length: " + head);
            if (held.length < to) return;
            const body = held.subarray(from, to);
            held = held.subarray(to);
            onAnswer(status, body, !/\r\nconnection: *close/.test(head));
        }
    };
}

/** Sends `text` once and gives [status, body]. */
const ask = (text) => new Promise((done, failed) => {
    const socket = net.connect(port, hostname, () => socket.write(text));
    socket.on("error", failed).on("data", reader((status, body) => { socket.destroy(); done([status, body.toString()]); }));
});

/** `connections` at once for `seconds`: the requests a second, and the times of the answers in milliseconds. */
async function load(connections, texts) {
    const times = [];
    let wrong = 0, going = true, turn = 0;
    const cpu = process.cpuUsage(), began = performance.now();
    const one = () => new Promise((done) => {
        let sent = 0, socket;
        const send = () => { sent = performance.now(); socket.write(texts[turn++ % texts.length]); };
        const open = () => {
            socket = net.connect(port, hostname, send).setNoDelay(true);
            socket.on("error", () => { wrong++; if (going) setTimeout(open, 10); else done(); });
            socket.on("data", reader((status, body, stays) => {
                times.push(performance.now() - sent);
                if (status !== 200 && status !== 204) wrong++;
                if (!going) { socket.destroy(); done(); } else if (stays) send(); else { socket.destroy(); open(); }
            }));
        };
        open();
    });
    const all = Array.from({ length: connections }, one);
    await wait(seconds * 1000);
    going = false;
    const spent = performance.now() - began, used = process.cpuUsage(cpu);
    await Promise.race([Promise.all(all), wait(3000)]);
    times.sort((a, b) => a - b);
    return { rate: times.length / (spent / 1000), median: times[Math.floor(times.length / 2)], p95: times[Math.floor(times.length * 0.95)], wrong, client: (used.user + used.system) / 1000 / spent };
}

/** The memory of the program and of all it started, in MB (the resident pages `ps` counts). */
function memory(pid) {
    const lines = execFileSync("ps", ["-axo", "pid=,ppid=,rss="], { encoding: "utf8" }).trim().split("\n").map((l) => l.trim().split(/\s+/).map(Number));
    const family = new Set([pid]);
    for (let grown = true; grown;) { grown = false; for (const [id, parent] of lines) if (family.has(parent) && !family.has(id)) { family.add(id); grown = true; } }
    return lines.filter(([id]) => family.has(id)).reduce((sum, [, , rss]) => sum + rss, 0) / 1024;
}

const found = {};
const note = (name, value) => (found[name] ??= []).push(value);
for (let pass = 1; pass <= passes; pass++) {
    note("load of the Mac", os.loadavg()[0]);
    const began = performance.now();
    const child = spawn(program, rest, { stdio: "ignore", detached: true });
    let ended = false;
    child.on("exit", () => { ended = true; });
    for (;;) {
        if (ended) throw new Error("the program ended before it answered");
        try { if ((await ask(page))[0] === 200) break; } catch { await wait(1); }
    }
    note("first answer, ms", performance.now() - began);
    try {
        // Twenty items, the same for every server.
        let list = JSON.parse((await ask(post("changes", "-1")))[1]);
        for (const item of list.items) await ask(post("remove", String(item.id)));
        for (let i = 0; i < 20; i++) list = JSON.parse((await ask(post("add", JSON.stringify({ name: `Paper lantern ${i}`, quantity: i + 1, addedBy: ["Lily", "Mint", "Moss"][i % 3] }))))[1]);
        await wait(2000);
        note("memory at rest, MB", memory(child.pid));
        const id = list.items[0].id;
        const kinds = { "the page": [page], "the list": [post("changes", "-1")], "a check": [post("tick", JSON.stringify({ id, done: true })), post("tick", JSON.stringify({ id, done: false }))] };
        let most = 0;
        for (const kind in kinds) for (const connections of [10, 100]) {
            const watch = setInterval(() => { most = Math.max(most, memory(child.pid)); }, 500);
            const result = await load(connections, kinds[kind]);
            clearInterval(watch);
            const name = `${kind}, ${connections} connections`;
            note(`${name}: requests a second`, result.rate);
            note(`${name}: median, ms`, result.median);
            note(`${name}: 95th percentile, ms`, result.p95);
            note(`${name}: wrong answers`, result.wrong);
            note(`${name}: this client's share of a core`, result.client);
        }
        note("memory under load, MB", most);
    } finally { try { process.kill(-child.pid, "SIGTERM"); } catch { /* it has ended */ } }
    while (!ended) await wait(20);
}
for (const name in found) {
    const sorted = found[name].sort((a, b) => a - b), shown = (n) => n.toFixed(n >= 100 ? 0 : n >= 10 ? 1 : 2);
    console.log(`${name}: ${shown(sorted[Math.floor(sorted.length / 2)])} (${shown(sorted[0])} to ${shown(sorted.at(-1))})`);
}
