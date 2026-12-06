#!/usr/bin/env node
// make-fixture.mjs: builds a frogpkg store from scratch for the pixel comparison of two builds of the site
// (compare.mjs). It runs a built frogpkg.dll and frog.dll, nothing else: accounts, tokens, a signing key, the
// Froglet packages of Packages/ published signed by `frogengine`, one published unsigned by `alice`, three versions
// of lz4_block (one yanked), the docs built. The store is local and throwaway; its passwords and tokens are written
// to <out>/fixture.json for compare.mjs's sign-in.
//
//   node make-fixture.mjs --frogpkg <frogpkg.dll> --frog <frog.dll> --out <folder> [--packages <Packages folder>]
//                         [--force] [--keep-work]
//
// --packages  defaults to the Packages/ folder of the checkout that holds frogpkg.dll.
// --force     deletes <out> first when it is not empty.
// --keep-work keeps <out>/work (the package copies, FROG_HOME, logs) instead of deleting it at the end.
//
// The store is <out>/registry.db (SQLite) and <out>/blobs. Serve a COPY of the whole <out> folder:
//   dotnet frogpkg.dll serve --db sqlite:<copy>/registry.db --blobs file:<copy>/blobs --port <p> --no-worker

import { spawn } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import net from "node:net";
import path from "node:path";
import zlib from "node:zlib";

// ───────────────────────────── command line ─────────────────────────────

function parseArgs(argv) {
  const options = { force: false, keepWork: false };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const value = () => {
      if (i + 1 >= argv.length) throw new Error(`${arg} needs a value`);
      return argv[++i];
    };
    switch (arg) {
      case "--frogpkg": options.frogpkg = value(); break;
      case "--frog": options.frog = value(); break;
      case "--out": options.out = value(); break;
      case "--packages": options.packages = value(); break;
      case "--force": options.force = true; break;
      case "--keep-work": options.keepWork = true; break;
      case "-h": case "--help": options.help = true; break;
      default: throw new Error(`unknown argument ${arg}`);
    }
  }
  return options;
}

const USAGE = "usage: node make-fixture.mjs --frogpkg <frogpkg.dll> --frog <frog.dll> --out <folder> " +
  "[--packages <Packages folder>] [--force] [--keep-work]";

// ───────────────────────────── what the fixture holds ─────────────────────────────

// Published by frogengine, signed, in dependency order (each depends only on packages before it).
const SIGNED_PACKAGES = ["byte_buffer", "lz4_block", "block_storage", "append_log", "paged_list", "paged_map"];
// Published by alice, unsigned (she has no key): a second publisher, an unsigned package, a dependent of block_storage.
const ALICE_PACKAGE = "bounded_cache";
// lz4_block gets two more versions: 0.1.1 (yanked) and 0.2.0, which adds a dependency (the "Since 0.1.1" panel)
// and a non-text file (the Code tab's "Not shown").
const BUMPED = "lz4_block";
const YANKED_VERSION = "0.1.1";
const LATEST_VERSION = "0.2.0";
const BINARY_FILE = "docs/diagram.png";

// A fixed signing key, so the key id is the same in every fixture (the seed is public: this is a test store).
const SIGNING_SEED = createHash("sha256").update("frogpkg-ui fixture: frogengine signing key").digest();

// ───────────────────────────── processes ─────────────────────────────

/** The environment of every child: no FROGPKG_* or FROG_* the caller happens to have set. */
function cleanEnv(extra) {
  const env = {};
  for (const [key, value] of Object.entries(process.env)) {
    if (/^FROGPKG_/i.test(key) || /^FROG_/i.test(key)) continue;
    env[key] = value;
  }
  env.DOTNET_CLI_TELEMETRY_OPTOUT = "1";
  env.DOTNET_NOLOGO = "1";
  return { ...env, ...extra };
}

let logFile = null;

function log(line) {
  console.log(line);
  if (logFile) fs.appendFileSync(logFile, line + "\n");
}

/** Runs `dotnet <dll> args…`; resolves with stdout, rejects with the output when the exit code is not 0. */
function run(dll, args, { cwd, env, allowFail = false } = {}) {
  return new Promise((resolve, reject) => {
    const child = spawn("dotnet", [dll, ...args], { cwd, env: env ?? cleanEnv(), windowsHide: true });
    let stdout = "";
    let stderr = "";
    child.stdout.on("data", (chunk) => { stdout += chunk; });
    child.stderr.on("data", (chunk) => { stderr += chunk; });
    child.on("error", reject);
    child.on("close", (code) => {
      if (logFile) {
        fs.appendFileSync(logFile, `$ dotnet ${path.basename(dll)} ${args.join(" ")}   (in ${cwd ?? process.cwd()}, exit ${code})\n` +
          stdout + (stderr ? "[stderr]\n" + stderr : "") + "\n");
      }
      if (code === 0 || allowFail) resolve({ code, stdout, stderr });
      else reject(new Error(`dotnet ${path.basename(dll)} ${args.join(" ")} exited with ${code}\n${stdout}\n${stderr}`));
    });
  });
}

function freePort() {
  return new Promise((resolve, reject) => {
    const server = net.createServer();
    server.unref();
    server.on("error", reject);
    server.listen(0, "127.0.0.1", () => {
      const { port } = server.address();
      server.close(() => resolve(port));
    });
  });
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitFor(what, check, timeoutMs, everyMs = 500) {
  const end = Date.now() + timeoutMs;
  let last;
  while (Date.now() < end) {
    try {
      const result = await check();
      if (result) return result;
    } catch (error) {
      last = error;
    }
    await sleep(everyMs);
  }
  throw new Error(`timed out waiting for ${what}${last ? ": " + last.message : ""}`);
}

async function getJson(url) {
  const response = await fetch(url);
  if (!response.ok) throw new Error(`${url}: HTTP ${response.status}`);
  return response.json();
}

// ───────────────────────────── files ─────────────────────────────

/** Copies a package folder, without what an install or a build leaves (.frog, frog.lock, build). */
function copyPackage(from, to) {
  fs.rmSync(to, { recursive: true, force: true });
  fs.cpSync(from, to, {
    recursive: true,
    filter: (source) => ![".frog", "frog.lock", "build"].includes(path.basename(source)),
  });
}

function setVersion(folder, version) {
  const manifest = path.join(folder, "froglet.fletproj");
  const text = fs.readFileSync(manifest, "utf8");
  const changed = text.replace(/^version(\s+)\S+/m, `version$1${version}`);
  if (changed === text) throw new Error(`no version line in ${manifest}`);
  fs.writeFileSync(manifest, changed);
}

function addDependency(folder, line) {
  const manifest = path.join(folder, "froglet.fletproj");
  let text = fs.readFileSync(manifest, "utf8");
  if (!text.endsWith("\n")) text += "\n";
  fs.writeFileSync(manifest, text + "\n" + line + "\n");
}

/** A small PNG (a 48×32 green gradient), written without any library: the Code tab's non-text file. */
function writePng(file) {
  const width = 48;
  const height = 32;
  const raw = Buffer.alloc((width * 3 + 1) * height);
  for (let y = 0; y < height; y++) {
    const row = y * (width * 3 + 1);
    raw[row] = 0; // filter: none
    for (let x = 0; x < width; x++) {
      raw[row + 1 + x * 3] = 20 + x * 2;
      raw[row + 2 + x * 3] = 120 + y * 3;
      raw[row + 3 + x * 3] = 60;
    }
  }
  const chunk = (type, data) => {
    const length = Buffer.alloc(4);
    length.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type, "ascii"), data]);
    const crc = Buffer.alloc(4);
    crc.writeUInt32BE(zlib.crc32(body) >>> 0);
    return Buffer.concat([length, body, crc]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0);
  header.writeUInt32BE(height, 4);
  header[8] = 8; // bit depth
  header[9] = 2; // colour type: RGB
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk("IHDR", header),
    chunk("IDAT", zlib.deflateSync(raw, { level: 9 })),
    chunk("IEND", Buffer.alloc(0)),
  ]));
}

/** The Packages/ folder of the checkout holding frogpkg.dll: the first parent with Packages/byte_buffer. */
function findPackages(frogpkg) {
  let folder = path.dirname(path.resolve(frogpkg));
  while (true) {
    const candidate = path.join(folder, "Packages");
    if (fs.existsSync(path.join(candidate, "byte_buffer", "froglet.fletproj"))) return candidate;
    const parent = path.dirname(folder);
    if (parent === folder) return null;
    folder = parent;
  }
}

// ───────────────────────────── main ─────────────────────────────

async function main() {
  const options = parseArgs(process.argv.slice(2));
  if (options.help || !options.frogpkg || !options.frog || !options.out) {
    console.log(USAGE);
    return options.help ? 0 : 64;
  }
  const frogpkg = path.resolve(options.frogpkg);
  const frog = path.resolve(options.frog);
  const out = path.resolve(options.out);
  for (const file of [frogpkg, frog]) {
    if (!fs.existsSync(file)) throw new Error(`${file} does not exist`);
  }
  const packages = path.resolve(options.packages ?? findPackages(frogpkg) ?? "");
  for (const name of [...SIGNED_PACKAGES, ALICE_PACKAGE]) {
    if (!fs.existsSync(path.join(packages, name, "froglet.fletproj")))
      throw new Error(`${path.join(packages, name)} is not a package (pass --packages <Packages folder>)`);
  }
  if (fs.existsSync(out) && fs.readdirSync(out).length > 0) {
    if (!options.force) throw new Error(`${out} is not empty (pass --force to delete it first)`);
    fs.rmSync(out, { recursive: true, force: true });
  }
  const work = path.join(out, "work");
  const frogHome = path.join(work, "frog-home");
  const keyFile = path.join(out, "keys", "frogengine.ed25519");
  fs.mkdirSync(frogHome, { recursive: true });
  fs.mkdirSync(path.dirname(keyFile), { recursive: true });
  logFile = path.join(out, "make-fixture.log");
  fs.writeFileSync(logFile, "");

  const store = ["--db", `sqlite:${path.join(out, "registry.db")}`, "--blobs", `file:${path.join(out, "blobs")}`];
  const admin = (...args) => run(frogpkg, ["admin", ...args, ...store], { cwd: out });

  // Accounts, in a fixed order (their ids follow it).
  log("accounts…");
  const accounts = {};
  for (const [name, flags] of [["admin", ["--admin"]], ["frogengine", []], ["alice", []]]) {
    const { stdout } = await admin("user", "add", name, ...flags);
    const match = /One-time password[^:]*:\s*(\S+)/.exec(stdout);
    if (!match) throw new Error(`no password in: ${stdout}`);
    accounts[name] = { password: match[1], admin: flags.includes("--admin"), verified: false };
  }
  await admin("verify", "frogengine");
  accounts.frogengine.verified = true;
  accounts.frogengine.token = (await admin("token", "add", "frogengine", "--scopes", "publish,yank,keys", "--label", "fixture-cli"))
    .stdout.trim().split(/\r?\n/).pop();
  accounts.alice.token = (await admin("token", "add", "alice", "--scopes", "publish", "--label", "fixture-cli"))
    .stdout.trim().split(/\r?\n/).pop();

  // The registry, on a free loopback port, for frog to talk to.
  const port = await freePort();
  const url = `http://127.0.0.1:${port}`;
  log(`frogpkg serve on ${url}…`);
  const server = spawn("dotnet", [frogpkg, "serve", ...store, "--host", "127.0.0.1", "--port", String(port)],
    { cwd: out, env: cleanEnv(), windowsHide: true });
  const serverLog = fs.createWriteStream(path.join(out, "serve.log"));
  server.stdout.pipe(serverLog);
  server.stderr.pipe(serverLog);
  let serverExited = false;
  server.on("exit", () => { serverExited = true; });
  try {
    await waitFor("the registry to answer /healthz", async () => {
      if (serverExited) throw new Error("frogpkg serve exited; see serve.log");
      return (await fetch(url + "/healthz")).ok;
    }, 60_000);

    const frogEnv = (account, signed) => cleanEnv({
      FROG_HOME: frogHome,
      FROG_REGISTRY: url,
      FROG_TOKEN: accounts[account].token,
      ...(signed ? { FROG_SIGNING_KEY: keyFile } : {}),
    });
    const frogIn = (folder, account, signed, ...args) => run(frog, [...args], { cwd: folder, env: frogEnv(account, signed) });

    // frogengine's signing key: a fixed seed, in the file format frog key generate writes, then registered.
    fs.writeFileSync(keyFile, "frog-ed25519-private-v1 " + SIGNING_SEED.toString("base64") + "\n");
    await frogIn(out, "frogengine", true, "key", "register", "--label", "fixture", "--plain");
    const keyId = (await frogIn(out, "frogengine", true, "key", "show", "--plain")).stdout;

    const publish = async (name, folder, account, signed) => {
      const manifest = fs.readFileSync(path.join(folder, "froglet.fletproj"), "utf8");
      if (/^dependency\s/m.test(manifest)) await frogIn(folder, account, signed, "install", "--plain", "--allow-new");
      await frogIn(folder, account, signed, "publish", "--plain", ...(signed ? [] : ["--no-sign"]));
      const version = /^version\s+(\S+)/m.exec(manifest)[1];
      log(`  published ${name} ${version} as ${account}${signed ? ", signed" : ", unsigned"}`);
      return version;
    };

    log("packages…");
    const published = [];
    for (const name of SIGNED_PACKAGES) {
      const folder = path.join(work, name);
      copyPackage(path.join(packages, name), folder);
      published.push({ name, version: await publish(name, folder, "frogengine", true), publisher: "frogengine", signed: true });
    }
    {
      const folder = path.join(work, ALICE_PACKAGE);
      copyPackage(path.join(packages, ALICE_PACKAGE), folder);
      published.push({ name: ALICE_PACKAGE, version: await publish(ALICE_PACKAGE, folder, "alice", false), publisher: "alice", signed: false });
    }
    {
      const folder = path.join(work, `${BUMPED}-${YANKED_VERSION}`);
      copyPackage(path.join(packages, BUMPED), folder);
      setVersion(folder, YANKED_VERSION);
      published.push({ name: BUMPED, version: await publish(BUMPED, folder, "frogengine", true), publisher: "frogengine", signed: true });
    }
    {
      const folder = path.join(work, `${BUMPED}-${LATEST_VERSION}`);
      copyPackage(path.join(packages, BUMPED), folder);
      setVersion(folder, LATEST_VERSION);
      addDependency(folder, "dependency byte_buffer ^0.1.0");
      writePng(path.join(folder, ...BINARY_FILE.split("/")));
      published.push({ name: BUMPED, version: await publish(BUMPED, folder, "frogengine", true), publisher: "frogengine", signed: true });
    }
    await frogIn(out, "frogengine", true, "yank", `${BUMPED}@${YANKED_VERSION}`, "--plain");
    log(`  yanked ${BUMPED} ${YANKED_VERSION}`);

    // The serving node builds the docs and writes the download counts (every 30 s): wait for both.
    log("waiting for the docs and the download counts…");
    const names = [...new Set(published.map((p) => p.name))];
    await waitFor("every version's docs", async () => {
      for (const name of names) {
        const details = await getJson(`${url}/api/v2/packages/${name}`);
        if (details.versions.some((v) => v.docs === "pending")) return false;
      }
      return true;
    }, 300_000, 1000);
    await waitFor("the download counts", async () => (await getJson(`${url}/api/v2/packages/byte_buffer`)).downloads > 0, 90_000, 1000);

    // Facts compare.mjs needs: an API module page of paged_list, the files of the Code tab.
    const docsApi = await (await fetch(`${url}/docs/paged_list/0.1.0/api`)).text();
    const modules = [...docsApi.matchAll(/href="\/docs\/paged_list\/0\.1\.0\/api\/([^"#?]+)"/g)].map((m) => decodeURIComponent(m[1]));
    const apiModule = modules.find((m) => m !== "paged_list") ?? modules[0];
    if (!apiModule) throw new Error("no API module listed on /docs/paged_list/0.1.0/api");
    const codePage = await (await fetch(`${url}/packages/${BUMPED}?tab=code&file=${encodeURIComponent(BINARY_FILE)}`)).text();
    if (!codePage.includes("This file is not text")) throw new Error(`${BINARY_FILE} is not in the archive of ${BUMPED} ${LATEST_VERSION}`);

    const details = {};
    for (const name of names) details[name] = await getJson(`${url}/api/v2/packages/${name}`);

    // Stop the node; then run what is left of the jobs, as an operator would.
    server.kill();
    await waitFor("frogpkg serve to stop", () => serverExited, 20_000, 200);
    const jobs = await admin("jobs");
    log("  " + jobs.stdout.trim());

    const fixture = {
      format: "frogpkg-ui-fixture/1",
      createdAt: new Date().toISOString(),
      note: "A throwaway local store for compare.mjs. Serve a copy of this folder, never this folder itself.",
      built: { frogpkg, frog, packages },
      store: { db: "registry.db", blobs: "blobs" },
      accounts,
      signingKey: { file: path.relative(out, keyFile).split(path.sep).join("/"), id: keyId.trim().split(/\s+/).find((w) => w.startsWith("ed25519:")) ?? keyId.trim() },
      packages: published,
      subjects: {
        package: BUMPED,
        latestVersion: LATEST_VERSION,
        olderVersion: "0.1.0",
        yankedVersion: YANKED_VERSION,
        flet: "lz4_block.flet",
        binary: BINARY_FILE,
        deepPackage: "paged_list",
        deepFlet: "paged_list/codecs.flet",
        readmeWithCode: "append_log",
        unsignedPackage: ALICE_PACKAGE,
        docsPackage: "paged_list",
        docsVersion: "0.1.0",
        docsModule: apiModule,
        docsSearch: "page",
        settingsPackage: BUMPED,
        verifiedPublisher: "frogengine",
        otherPublisher: "alice",
        searchHits: "storage",
        searchNone: "zzqxnothing",
      },
      versions: Object.fromEntries(Object.entries(details).map(([name, d]) =>
        [name, d.versions.map((v) => ({ version: v.version, yanked: v.yanked, docs: v.docs, signer: v.signer, downloads: v.downloads }))])),
    };
    fs.writeFileSync(path.join(out, "fixture.json"), JSON.stringify(fixture, null, 2) + "\n");
    if (!options.keepWork) fs.rmSync(work, { recursive: true, force: true });
    log(`fixture written to ${out} (fixture.json, registry.db, blobs/)`);
    return 0;
  } finally {
    if (!serverExited) server.kill();
  }
}

main().then((code) => { process.exitCode = code; }, (error) => {
  console.error("make-fixture: " + (error?.stack ?? error));
  process.exitCode = 1;
});
