#!/usr/bin/env node
// compare.mjs: shoots every screen of the frogpkg site on two running servers (an old build and a new one, each
// serving its own COPY of the same fixture store, made by make-fixture.mjs) and compares the two shots pixel by
// pixel. For each screen, width and theme it writes old.png, new.png and diff.png (differing pixels red over a faded
// old image), then compare.json and a table. The two shots of a pair are taken one right after the other, so the
// relative times ("12 minutes ago") read the same on both sides.
//
//   node compare.mjs --old <url> --new <url> --fixture <fixture.json> --out <folder>
//                    [--only <screen,screen…>] [--retries 1] [--chrome <chrome.exe>]
//
// Exit code: 0 when every pair is identical (0 differing pixels, same size, same HTTP status), 1 otherwise.
// Needs playwright-core and pngjs: next to this script, in the current folder's node_modules, or in the folder named
// by FROGPKG_UI_MODULES. The browser is Playwright's Chromium (--chrome, CHROME, or the default path below).

import fs from "node:fs";
import { createRequire } from "node:module";
import path from "node:path";

const DEFAULT_CHROME = "C:\\Users\\Alexandre\\AppData\\Local\\ms-playwright\\chromium-1228\\chrome-win64\\chrome.exe";

/**
 * The Chromium to launch. Run from inside the Claude desktop app (an MSIX package), %LOCALAPPDATA% is virtualized:
 * the default path exists for this process, but Windows' side-by-side loader resolves chrome.exe's manifest on the
 * real disk and refuses to start it ("side-by-side configuration is incorrect", spawn UNKNOWN). The same file under
 * Packages\Claude_*\LocalCache is the real one, and starts.
 */
function defaultChrome() {
  const local = process.env.LOCALAPPDATA ?? "C:\\Users\\Alexandre\\AppData\\Local";
  const relative = path.relative(local, DEFAULT_CHROME);
  try {
    for (const entry of fs.readdirSync(path.join(local, "Packages"))) {
      if (!/^Claude_/.test(entry)) continue;
      const real = path.join(local, "Packages", entry, "LocalCache", "Local", relative);
      if (fs.existsSync(real)) return real;
    }
  } catch { /* no Packages folder */ }
  return DEFAULT_CHROME;
}

const WIDE = 1280;
const NARROW = 390;
const VIEWPORT_HEIGHT = 800;

// ───────────────────────────── modules ─────────────────────────────

function load(name) {
  const bases = [import.meta.url, path.join(process.cwd(), "noop.js")];
  if (process.env.FROGPKG_UI_MODULES) bases.push(path.join(path.resolve(process.env.FROGPKG_UI_MODULES), "noop.js"));
  for (const base of bases) {
    try {
      return createRequire(base)(name);
    } catch (error) {
      if (error?.code !== "MODULE_NOT_FOUND") throw error;
    }
  }
  throw new Error(`cannot find '${name}': run from the folder where it is installed, or set FROGPKG_UI_MODULES to that folder`);
}

// ───────────────────────────── command line ─────────────────────────────

function parseArgs(argv) {
  const options = { retries: 1 };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const value = () => {
      if (i + 1 >= argv.length) throw new Error(`${arg} needs a value`);
      return argv[++i];
    };
    switch (arg) {
      case "--old": options.old = value().replace(/\/+$/, ""); break;
      case "--new": options.new = value().replace(/\/+$/, ""); break;
      case "--fixture": options.fixture = value(); break;
      case "--out": options.out = value(); break;
      case "--only": options.only = value().split(",").map((s) => s.trim()).filter(Boolean); break;
      case "--retries": options.retries = Number.parseInt(value(), 10); break;
      case "--chrome": options.chrome = value(); break;
      case "-h": case "--help": options.help = true; break;
      default: throw new Error(`unknown argument ${arg}`);
    }
  }
  return options;
}

const USAGE = "usage: node compare.mjs --old <url> --new <url> --fixture <fixture.json> --out <folder> " +
  "[--only <screen,…>] [--retries 1] [--chrome <chrome.exe>]";

// ───────────────────────────── the screens ─────────────────────────────

/**
 * Every screen: a name (also its folder), a path, and what else it is shot with. `signedIn` shoots it signed in as
 * frogengine; `narrow` adds the 390 px width; `media` adds the dark theme taken from prefers-color-scheme instead
 * of the reader's stored choice.
 */
function screens(s) {
  const p = (name) => `/packages/${name}`;
  const docs = `/docs/${s.docsPackage}/${s.docsVersion}`;
  const code = (file) => `?tab=code&file=${encodeURIComponent(file)}`;
  return [
    { name: "home", path: "/", narrow: true, media: true },
    { name: "search-hits", path: `/search?q=${encodeURIComponent(s.searchHits)}` },
    { name: "search-none", path: `/search?q=${encodeURIComponent(s.searchNone)}` },
    { name: "package-readme", path: p(s.package), narrow: true, media: true },
    { name: "package-code-flet", path: p(s.package) + code(s.flet), narrow: true },
    { name: "package-code-nested-flet", path: p(s.deepPackage) + code(s.deepFlet) },
    { name: "package-code-binary", path: p(s.package) + code(s.binary) },
    { name: "package-versions", path: p(s.package) + "?tab=versions" },
    { name: "package-dependencies", path: p(s.package) + "?tab=dependencies" },
    { name: "package-dependents", path: p(s.package) + "?tab=dependents" },
    { name: "package-many-dependencies", path: p("paged_map") + "?tab=dependencies" },
    { name: "package-many-dependents", path: p("block_storage") + "?tab=dependents" },
    { name: "version-older", path: `${p(s.package)}/${s.olderVersion}` },
    { name: "version-yanked", path: `${p(s.package)}/${s.yankedVersion}`, narrow: true },
    { name: "readme-code-blocks", path: p(s.readmeWithCode) },
    { name: "package-unsigned", path: p(s.unsignedPackage) },
    { name: "docs-first-page", path: `${docs}/`, narrow: true },
    { name: "docs-api-index", path: `${docs}/api` },
    { name: "docs-api-module", path: `${docs}/api/${encodeURIComponent(s.docsModule)}` },
    { name: "docs-examples", path: `${docs}/examples` },
    { name: "docs-search", path: `${docs}/search?q=${encodeURIComponent(s.docsSearch)}` },
    { name: "docs-versions", path: `/docs/${s.package}/versions.html` },
    { name: "publisher-verified", path: `/users/${s.verifiedPublisher}` },
    { name: "publisher-other", path: `/users/${s.otherPublisher}` },
    { name: "sign-in", path: "/login", narrow: true },
    { name: "register", path: "/register" },
    { name: "not-found-package", path: p("no_such_package") },
    { name: "not-found-route", path: "/no/such/page" },
    { name: "account", path: "/account", signedIn: true, narrow: true },
    { name: "package-settings", path: `${p(s.settingsPackage)}/settings`, signedIn: true },
    { name: "package-readme-signed-in", path: p(s.settingsPackage), signedIn: true },
  ];
}

/** The theme variants: the reader's stored choice (as the toggle stores it), or the system's. */
const THEMES = {
  light: { storage: "light", colorScheme: "light" },
  dark: { storage: "dark", colorScheme: "light" },
  "dark-media": { storage: null, colorScheme: "dark" },
};

// Stable shots: no animation, no transition, no caret, no smooth scrolling (the CSP is bypassed for this sheet only).
const STABLE_CSS = `*, *::before, *::after {
  animation: none !important; transition: none !important; caret-color: transparent !important;
  scroll-behavior: auto !important; }`;

// ───────────────────────────── browser ─────────────────────────────

class Side {
  constructor(label, base, browser, account) {
    this.label = label;
    this.base = base;
    this.browser = browser;
    this.account = account;
    this.pages = new Map();
    this.cookies = null;
  }

  /** Signs in once through the form, as a reader would; later contexts reuse the session cookie. */
  async signIn() {
    const context = await this.browser.newContext({ viewport: { width: WIDE, height: VIEWPORT_HEIGHT } });
    try {
      const page = await context.newPage();
      await page.goto(this.base + "/login", { waitUntil: "networkidle" });
      await page.fill('input[name="name"]', this.account.name);
      await page.fill('input[name="password"]', this.account.password);
      await Promise.all([page.waitForURL(/\/account$/, { timeout: 15_000 }), page.click('button[type="submit"]')]);
      this.cookies = (await context.cookies()).filter((cookie) => /frogpkg_session$/.test(cookie.name));
      if (this.cookies.length === 0) throw new Error(`${this.label}: signed in, but no session cookie`);
    } finally {
      await context.close();
    }
  }

  async page(theme, signedIn) {
    const key = `${theme}|${signedIn}`;
    if (this.pages.has(key)) return this.pages.get(key);
    const variant = THEMES[theme];
    const context = await this.browser.newContext({
      viewport: { width: WIDE, height: VIEWPORT_HEIGHT },
      deviceScaleFactor: 1,
      colorScheme: variant.colorScheme,
      reducedMotion: "reduce",
      locale: "en-US",
      timezoneId: "UTC",
      bypassCSP: true,
      storageState: signedIn ? { cookies: this.cookies, origins: [] } : undefined,
    });
    await context.addInitScript((stored) => {
      try {
        if (stored) localStorage.setItem("frogpkg-theme", stored);
        else localStorage.removeItem("frogpkg-theme");
      } catch { /* storage refused */ }
    }, variant.storage);
    const page = await context.newPage();
    this.pages.set(key, page);
    return page;
  }

  /** Loads a path and takes a full-page shot; returns the PNG bytes, the HTTP status and the theme the page shows. */
  async shoot(urlPath, width, theme, signedIn) {
    const page = await this.page(theme, signedIn);
    await page.setViewportSize({ width, height: VIEWPORT_HEIGHT });
    const response = await page.goto(this.base + urlPath, { waitUntil: "networkidle", timeout: 60_000 });
    await page.addStyleTag({ content: STABLE_CSS });
    const shown = await page.evaluate(async () => {
      await document.fonts.ready;
      document.activeElement?.blur?.();
      window.scrollTo(0, 0);
      const root = document.documentElement;
      const dark = root.getAttribute("data-theme") === "dark" ||
        (!root.hasAttribute("data-theme") && matchMedia("(prefers-color-scheme: dark)").matches);
      return { dark, url: location.pathname + location.search };
    });
    await page.mouse.move(0, 0);
    // Chromium now and then rasterizes a line of text a subpixel off in one capture (seen: a keyword pill's label).
    // Capture until two consecutive captures are the same bytes, as Playwright's toHaveScreenshot does.
    const capture = async () => {
      await page.evaluate(() => new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve))));
      return page.screenshot({ fullPage: true, animations: "disabled", caret: "hide", scale: "css", type: "png" });
    };
    let png = await capture();
    let captures = 1;
    let stable = false;
    while (!stable && captures < 5) {
      const next = await capture();
      captures++;
      stable = next.equals(png);
      png = next;
    }
    return { png, captures, stable, status: response?.status() ?? 0, dark: shown.dark, finalUrl: shown.url };
  }
}

// ───────────────────────────── images ─────────────────────────────

/** Compares two PNGs; writes a diff image: differing pixels red, the rest the old image faded toward white. */
function compareImages(PNG, oldBytes, newBytes) {
  const a = PNG.sync.read(oldBytes);
  const b = PNG.sync.read(newBytes);
  const width = Math.max(a.width, b.width);
  const height = Math.max(a.height, b.height);
  const diff = new PNG({ width, height });
  let differing = 0;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const o = (y * width + x) * 4;
      const inA = x < a.width && y < a.height;
      const inB = x < b.width && y < b.height;
      const ia = (y * a.width + x) * 4;
      const ib = (y * b.width + x) * 4;
      const same = inA && inB &&
        a.data[ia] === b.data[ib] && a.data[ia + 1] === b.data[ib + 1] &&
        a.data[ia + 2] === b.data[ib + 2] && a.data[ia + 3] === b.data[ib + 3];
      if (same) {
        for (let c = 0; c < 3; c++) diff.data[o + c] = 255 - Math.round((255 - a.data[ia + c]) * 0.25);
        diff.data[o + 3] = 255;
      } else {
        differing++;
        diff.data[o] = 255;
        diff.data[o + 1] = 0;
        diff.data[o + 2] = 0;
        diff.data[o + 3] = 255;
      }
    }
  }
  return {
    differing,
    total: width * height,
    oldSize: [a.width, a.height],
    newSize: [b.width, b.height],
    sizeMismatch: a.width !== b.width || a.height !== b.height,
    diffPng: PNG.sync.write(diff),
  };
}

const percent = (r) => (r.total === 0 ? 0 : (100 * r.differing) / r.total).toFixed(2) + " %";

function table(rows) {
  const header = ["screen", "theme", "width", "differing", "pixels", "note"];
  const lines = rows.map((r) => [
    r.screen, r.theme, String(r.width), r.error ? "error" : percent(r), r.error ? "" : String(r.differing),
    [
      r.sizeMismatch ? `size ${r.oldSize.join("x")} vs ${r.newSize.join("x")}` : "",
      r.status && r.status.old !== r.status.new ? `status ${r.status.old} vs ${r.status.new}` : "",
      r.themeCheck === false ? "theme not applied" : "",
      r.attempts > 1 ? `${r.attempts} attempts` : "",
      r.stableCapture === false ? "capture never settled" : "",
      r.captures && Math.max(r.captures.old, r.captures.new) > 2 ? `${Math.max(r.captures.old, r.captures.new)} captures` : "",
      r.error ?? "",
    ].filter(Boolean).join("; "),
  ]);
  const widths = header.map((h, i) => Math.max(h.length, ...lines.map((l) => l[i].length)));
  const format = (cells) => cells.map((c, i) => (i === 3 || i === 4 ? c.padStart(widths[i]) : c.padEnd(widths[i]))).join("  ").trimEnd();
  return [format(header), widths.map((w) => "-".repeat(w)).join("  "), ...lines.map(format)].join("\n");
}

// ───────────────────────────── main ─────────────────────────────

async function main() {
  const options = parseArgs(process.argv.slice(2));
  if (options.help || !options.old || !options.new || !options.fixture || !options.out) {
    console.log(USAGE);
    return options.help ? 0 : 64;
  }
  const { chromium } = load("playwright-core");
  const { PNG } = load("pngjs");
  const fixture = JSON.parse(fs.readFileSync(options.fixture, "utf8"));
  const subjects = fixture.subjects;
  const signer = { name: subjects.verifiedPublisher, password: fixture.accounts[subjects.verifiedPublisher].password };
  const out = path.resolve(options.out);
  fs.mkdirSync(out, { recursive: true });

  let list = screens(subjects);
  if (options.only) {
    const unknown = options.only.filter((name) => !list.some((s) => s.name === name));
    if (unknown.length) throw new Error(`unknown screen(s): ${unknown.join(", ")}`);
    list = list.filter((s) => options.only.includes(s.name));
  }

  const browser = await chromium.launch({
    executablePath: options.chrome ?? process.env.CHROME ?? defaultChrome(),
    headless: true,
    args: ["--font-render-hinting=none", "--disable-lcd-text", "--force-color-profile=srgb", "--hide-scrollbars"],
  });
  const results = [];
  try {
    const oldSide = new Side("old", options.old, browser, signer);
    const newSide = new Side("new", options.new, browser, signer);
    if (list.some((s) => s.signedIn)) {
      await oldSide.signIn();
      await newSide.signIn();
    }
    for (const screen of list) {
      const widths = screen.narrow ? [WIDE, NARROW] : [WIDE];
      const themes = screen.media ? ["light", "dark", "dark-media"] : ["light", "dark"];
      for (const width of widths) {
        for (const theme of themes) {
          const folder = path.join(out, screen.name, `${width}-${theme}`);
          fs.mkdirSync(folder, { recursive: true });
          const result = { screen: screen.name, path: screen.path, theme, width, signedIn: !!screen.signedIn, attempts: 0 };
          try {
            let shots;
            let compared;
            do {
              result.attempts++;
              // The pair back to back: old, then new at once.
              const a = await oldSide.shoot(screen.path, width, theme, !!screen.signedIn);
              const b = await newSide.shoot(screen.path, width, theme, !!screen.signedIn);
              shots = { a, b };
              compared = compareImages(PNG, a.png, b.png);
              if (compared.differing > 0 && result.attempts <= options.retries) {
                // Kept, so a pair that only differed once can be looked at: was it the page or the harness?
                const tag = `attempt${result.attempts}`;
                fs.writeFileSync(path.join(folder, `old.${tag}.png`), a.png);
                fs.writeFileSync(path.join(folder, `new.${tag}.png`), b.png);
                fs.writeFileSync(path.join(folder, `diff.${tag}.png`), compared.diffPng);
                (result.earlierAttempts ??= []).push({ differing: compared.differing, oldSize: compared.oldSize, newSize: compared.newSize });
              }
            } while ((compared.differing > 0 || shots.a.status !== shots.b.status) && result.attempts <= options.retries);
            fs.writeFileSync(path.join(folder, "old.png"), shots.a.png);
            fs.writeFileSync(path.join(folder, "new.png"), shots.b.png);
            fs.writeFileSync(path.join(folder, "diff.png"), compared.diffPng);
            const wantDark = theme !== "light";
            Object.assign(result, {
              differing: compared.differing,
              total: compared.total,
              share: Number(((100 * compared.differing) / compared.total).toFixed(6)),
              sizeMismatch: compared.sizeMismatch,
              oldSize: compared.oldSize,
              newSize: compared.newSize,
              status: { old: shots.a.status, new: shots.b.status },
              finalUrl: { old: shots.a.finalUrl, new: shots.b.finalUrl },
              themeCheck: shots.a.dark === wantDark && shots.b.dark === wantDark,
              captures: { old: shots.a.captures, new: shots.b.captures },
              stableCapture: shots.a.stable && shots.b.stable,
              files: { old: path.join(folder, "old.png"), new: path.join(folder, "new.png"), diff: path.join(folder, "diff.png") },
            });
          } catch (error) {
            result.error = String(error?.message ?? error).split("\n")[0];
          }
          results.push(result);
          process.stdout.write(`${screen.name} ${width} ${theme}: ${result.error ? "error: " + result.error : percent(result)}\n`);
        }
      }
    }
  } finally {
    await browser.close();
  }

  const failed = results.filter((r) => r.error || r.differing > 0 || r.sizeMismatch || r.status.old !== r.status.new || !r.themeCheck);
  fs.writeFileSync(path.join(out, "compare.json"), JSON.stringify({
    old: options.old,
    new: options.new,
    fixture: path.resolve(options.fixture),
    at: new Date().toISOString(),
    identical: failed.length === 0,
    results,
  }, null, 2) + "\n");
  console.log("\n" + table(results));
  console.log(`\n${results.length - failed.length} of ${results.length} identical. Images and compare.json in ${out}`);
  return failed.length === 0 ? 0 : 1;
}

main().then((code) => { process.exitCode = code; }, (error) => {
  console.error("compare: " + (error?.stack ?? error));
  process.exitCode = 1;
});
