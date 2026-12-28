// The page and its server together, in a browser without a window. Node 22 or later, no package:
//
//   node tests/page.mjs <the folder that holds shared-list and out>
//
// The program is copied to a folder of its own, so what is tested is also that it can be moved.
import { spawn } from "node:child_process";
import { cpSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { openBrowser } from "../measure/browser.mjs";

const from = process.argv[2];
if (!from) { console.error("usage: node tests/page.mjs <folder>"); process.exit(2); }
const home = mkdtempSync(path.join(os.tmpdir(), "shared-list-test-")), port = Number(process.env.PORT ?? 8849), address = `http://localhost:${port}/`;
for (const name of ["shared-list", "out"]) cpSync(path.join(from, name), path.join(home, name), { recursive: true });

let failed = 0;
const check = (what, fine, came = "") => { failed += !fine; console.log(`${fine ? "ok   " : "FAIL "} ${what}${fine ? "" : `\n      ${came}`}`); };
const wait = (ms) => new Promise((done) => setTimeout(done, ms));
let server;
const start = async () => {
    server = spawn(path.join(home, "shared-list"), [], { cwd: "/", env: { ...process.env, SHARED_LIST_PORT: String(port) }, stdio: "ignore" });
    for (let i = 0; i < 200; i++) { try { await fetch(address); return; } catch { await wait(25); } }
    throw new Error("the server does not start");
};
const stop = () => new Promise((done) => { server.on("exit", done); server.kill("SIGTERM"); });

await start();
const browser = await openBrowser();
try {
    const open = async () => {
        const page = await browser.page();
        const until = async (what, expression) => {
            for (let i = 0; i < 400; i++) { if (await page.run(`(() => { try { return Boolean(${expression}); } catch { return false; } })()`)) return true; await wait(10); }
            check(what, false, await page.run("document.body.innerText")); return false;
        };
        const is = async (what, expression) => { if (await until(what, expression)) check(what, true); };
        const press = (text) => page.run(`[...document.querySelectorAll("button")].find((b) => b.innerText === ${JSON.stringify(text)}).click()`);
        const add = async (name) => { await page.run(`document.getElementById("name").value = ${JSON.stringify(name)}`); await press("Add"); };
        return { ...page, is, press, add };
    };
    const names = `[...document.querySelectorAll("[data-part=item] label span:last-child")].map((e) => e.innerText).join()`;
    const where = `document.querySelector("[data-part=where]").innerText`, box = (i) => `document.querySelectorAll("[data-part=item] input")[${i}]`;
    const one = await open(), two = await open();
    await one.go(address); await two.go(address + "#Moss");
    await one.is("a page from the server begins with the server's list", `${where}.startsWith("You see the list of localhost:${port}")`);
    await one.add("Bread");
    await one.is("an item that is added is shown", `${names} === "Bread"`);
    await two.is("and somebody else sees it", `${names} === "Bread"`);
    await two.press("+"); await two.add("Paper <b>lanterns</b>");
    await one.is("with its words as they were typed", `${names} === "Bread,Paper <b>lanterns</b>"`);

    // The page shows its own click before the server has answered.
    await one.on("Network.emulateNetworkConditions", { offline: false, latency: 600, downloadThroughput: -1, uploadThroughput: -1 });
    const took = await one.run(`new Promise((done) => {
        const at = performance.now(), look = () => { if (document.querySelector("[data-part=item] label").innerText.includes("✓") || performance.now() - at > 3000) done(performance.now() - at); else setTimeout(look, 1); };
        ${box(0)}.click(); look();
    })`);
    check("a check is drawn at once, though the server answers 600 ms later", took < 300, `${took} ms`);
    console.log(`      after ${took.toFixed(1)} ms`);
    await two.is("the other page hears of it", `${box(0)}.checked`);
    await one.on("Network.emulateNetworkConditions", { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
    await wait(700);
    check("and it stays", await one.run(`${box(0)}.checked`));

    // The server goes, and comes back with what it kept.
    await stop();
    await one.is("the page says that the server does not answer", `${where}.includes("does not answer. Trying again.")`);
    await one.run(`${box(1)}.click()`);
    await one.is("a check that the server never got is taken back, and it says why", `!${box(1)}.checked && document.querySelector("[role=alert]").innerText === "The server does not answer."`);
    await start();
    await one.is("the server is back: the page finds it by itself", `${where}.startsWith("You see the list of")`);
    check("the list was kept beside the program", JSON.parse(readFileSync(path.join(home, "data/list.json"), "utf8")).items.length === 2);

    // This device's own list.
    await one.press("On this device");
    await one.is("this device's list is another one, and is empty", `${where}.startsWith("You see the list of this device") && ${names} === ""`);
    await one.add("Candles");
    await one.is("it takes items", `${names} === "Candles"`);
    await wait(100);
    check("which the server never hears of", !(await two.run(names)).includes("Candles"));
    await one.go(address);
    await one.is("the choice and the list are kept when the page opens again", `${where}.startsWith("You see the list of this device") && ${names} === "Candles"`);
    await stop();
    await one.run(`${box(0)}.click()`);
    await one.is("it needs no server", `${box(0)}.checked && document.querySelector("[role=alert]").innerText === ""`);
    await start();
    await one.press("On my server");
    await one.is("back to the server's list, which has not changed", `${names} === "Bread,Paper <b>lanterns</b>"`);
    const use = async (typed) => { await one.run(`document.getElementById("address").value = ${JSON.stringify(typed)}`); await one.press("Use it"); };
    await use("not an address");
    await one.is("what is no address is refused", `document.querySelector("[role=alert]").innerText.startsWith("Write the address")`);
    await use("localhost:1");
    await one.is("an address where nobody answers is said to be so, and shows no list", `${where}.startsWith("localhost:1 does not answer") && ${names} === ""`);
    await use(` localhost:${port}/ `);
    await one.is("and the right one brings the list back", `${names} === "Bread,Paper <b>lanterns</b>"`);

    // What was sent.
    const kinds = [...two.requests.values()].filter((r) => r.url.includes("/call/changes"));
    check("nobody asks again and again", kinds.length === 0, String(kinds.length));
    for (const [name, headers, packed] of [["gzip", "gzip, deflate, br", true], ["no gzip", "identity", false], ["gzip refused", "gzip;q=0", false]]) {
        const got = await new Promise((done) => {
            const asked = spawn("curl", ["-s", "-D", "-", "-o", path.join(home, "got"), "-H", `Accept-Encoding: ${headers}`, `${address}app.js`]);
            let head = ""; asked.stdout.on("data", (t) => { head += t; }); asked.on("exit", () => done(head));
        });
        const kept = readFileSync(path.join(home, packed ? "out/app.js.gz" : "out/app.js"));
        check(`a browser that says "${headers}": ${name}`, /Content-Encoding: gzip/.test(got) === packed && readFileSync(path.join(home, "got")).equals(kept) && /Content-Type: text\/javascript/.test(got), got);
    }
} finally { await browser.close(); await stop(); rmSync(home, { recursive: true, force: true }); }
console.log(failed ? `${failed} failed` : "all of it");
process.exit(failed ? 1 : 0);
