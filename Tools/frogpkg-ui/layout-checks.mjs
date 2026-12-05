#!/usr/bin/env node
// Checks of the site's layout that a pixel comparison cannot make: where things are drawn, measured in Chromium on a
// running registry. Each check prints "ok" or what is wrong; the script exits 1 if any fails.
//
//   node layout-checks.mjs --url http://127.0.0.1:18792 [--only <check,…>] [--chrome <chrome.exe>]
//
// Modules (playwright-core) and the browser are found as compare.mjs finds them (browser.mjs).
import { launch } from "./browser.mjs";

const WIDTHS = [1280, 390];

function parse(argv) {
  const options = { only: null, url: null, chrome: null };
  for (let i = 0; i < argv.length; i++) {
    const value = () => argv[++i];
    switch (argv[i]) {
      case "--url": options.url = value().replace(/\/$/, ""); break;
      case "--only": options.only = value().split(","); break;
      case "--chrome": options.chrome = value(); break;
      default: throw new Error(`unknown option ${argv[i]}`);
    }
  }
  if (!options.url) throw new Error("usage: layout-checks.mjs --url <registry> [--only <check,…>] [--chrome <chrome.exe>]");
  return options;
}

/**
 * The header's search box: the text a reader types (and the placeholder) starts right of the magnifier, and ends left
 * of the "/" key where it is shown, on every page width.
 */
async function headerSearch(page, url) {
  const problems = [];
  for (const width of WIDTHS) {
    await page.setViewportSize({ width, height: 800 });
    for (const path of ["/", "/search?q=" + encodeURIComponent("a fairly long query typed in the box")]) {
      await page.goto(url + path);
      const box = await page.evaluate(() => {
        const form = document.querySelector('header form[role="search"]');
        const input = form.querySelector("input");
        const icon = form.querySelector("svg").getBoundingClientRect();
        const key = form.querySelector("kbd");
        const style = getComputedStyle(input);
        const field = input.getBoundingClientRect();
        const keyBox = key && getComputedStyle(key).display !== "none" ? key.getBoundingClientRect() : null;
        return {
          textStart: field.left + parseFloat(style.borderLeftWidth) + parseFloat(style.paddingLeft),
          textEnd: field.right - parseFloat(style.borderRightWidth) - parseFloat(style.paddingRight),
          iconRight: icon.right,
          keyLeft: keyBox ? keyBox.left : null,
        };
      });
      if (box.textStart < box.iconRight + 4)
        problems.push(`${width} px ${path}: the text starts at ${box.textStart.toFixed(1)}, the magnifier ends at ${box.iconRight.toFixed(1)}`);
      if (box.keyLeft !== null && box.textEnd > box.keyLeft - 4)
        problems.push(`${width} px ${path}: the text ends at ${box.textEnd.toFixed(1)}, the / key starts at ${box.keyLeft.toFixed(1)}`);
    }
  }
  return problems;
}

/**
 * The suggestions under both search boxes (app.js): typing "lz" lists lz4_block under the box, as wide as the box and
 * inside the page; the arrows select it (aria-selected, aria-activedescendant), Enter opens its page, Escape closes the
 * list; and the page's policy lets the request through (no CSP report in the console). Needs the fixture's packages.
 */
async function searchSuggest(page, url) {
  const problems = [];
  const refused = [];
  page.on("console", (message) => { if (/Content Security Policy|Refused to connect/i.test(message.text())) refused.push(message.text()); });
  for (const width of WIDTHS) {
    await page.setViewportSize({ width, height: 800 });
    for (const box of ["site-search", "hero-search"]) {
      const where = `${width} px #${box}`;
      await page.goto(url + "/");
      const input = page.locator("#" + box);
      await input.click();
      await input.pressSequentially("lz", { delay: 30 });
      const list = page.locator(`#${box}-list`);
      try {
        await list.locator('[role="option"]').first().waitFor({ state: "visible", timeout: 5000 });
      } catch {
        problems.push(`${where}: no suggestion shown for "lz"`);
        continue;
      }
      const shown = await page.evaluate((id) => {
        const input = document.getElementById(id);
        const list = document.getElementById(id + "-list");
        const field = input.getBoundingClientRect();
        const box = list.getBoundingClientRect();
        const first = list.querySelector('[role="option"]');
        return {
          names: [...list.querySelectorAll('[role="option"] [data-name]')].map((name) => name.textContent),
          href: first.querySelector("a").getAttribute("href"),
          expanded: input.getAttribute("aria-expanded"),
          field: { left: field.left, right: field.right, bottom: field.bottom },
          box: { left: box.left, right: box.right, top: box.top },
          inside: box.left >= 0 && box.right <= document.documentElement.clientWidth,
          onTop: document.elementFromPoint(box.left + box.width / 2, box.top + 12)?.closest("#" + id + "-list") !== null,
        };
      }, box);
      if (shown.names[0] !== "lz4_block") problems.push(`${where}: the first suggestion is ${JSON.stringify(shown.names[0])}, not lz4_block`);
      if (shown.href !== "/packages/lz4_block") problems.push(`${where}: the first suggestion links to ${shown.href}`);
      if (shown.expanded !== "true") problems.push(`${where}: aria-expanded is ${shown.expanded} with the list shown`);
      if (shown.box.top < shown.field.bottom) problems.push(`${where}: the list starts at ${shown.box.top}, over the box (bottom ${shown.field.bottom})`);
      if (Math.abs(shown.box.left - shown.field.left) > 1 || Math.abs(shown.box.right - shown.field.right) > 1)
        problems.push(`${where}: the list spans ${shown.box.left}–${shown.box.right}, the box ${shown.field.left}–${shown.field.right}`);
      if (!shown.inside) problems.push(`${where}: the list leaves the page (${shown.box.left}–${shown.box.right})`);
      if (!shown.onTop) problems.push(`${where}: something is drawn over the list`);

      await input.press("ArrowDown");
      const chosen = await page.evaluate((id) => {
        const input = document.getElementById(id);
        const first = document.querySelector(`#${id}-list [role="option"]`);
        return { selected: first.getAttribute("aria-selected"), active: input.getAttribute("aria-activedescendant"), id: first.id };
      }, box);
      if (chosen.selected !== "true" || chosen.active !== chosen.id)
        problems.push(`${where}: ArrowDown left aria-selected ${chosen.selected}, aria-activedescendant ${chosen.active} (option ${chosen.id})`);

      await input.press("Escape");
      if (await list.isVisible()) problems.push(`${where}: Escape left the list shown`);
      if ((await input.inputValue()) !== "lz") problems.push(`${where}: Escape changed the box's text`);

      // Closed, the first ArrowDown opens the list on its first option.
      await input.press("ArrowDown");
      await Promise.all([page.waitForURL(url + "/packages/lz4_block", { timeout: 5000 }).catch(() => {}), input.press("Enter")]);
      if (new URL(page.url()).pathname !== "/packages/lz4_block") problems.push(`${where}: Enter on the first suggestion went to ${page.url()}`);
    }
  }
  if (refused.length > 0) problems.push(`the page's policy refused: ${refused[0]}`);
  return problems;
}

const CHECKS = { "header-search": headerSearch, "search-suggest": searchSuggest };

async function main() {
  const options = parse(process.argv.slice(2));
  const names = options.only ?? Object.keys(CHECKS);
  const browser = await launch(options.chrome);
  let failed = 0;
  try {
    const page = await browser.newPage();
    for (const name of names) {
      const check = CHECKS[name];
      if (!check) throw new Error(`unknown check ${name}`);
      const problems = await check(page, options.url);
      console.log(problems.length === 0 ? `${name}: ok` : `${name}: FAILED\n  ${problems.join("\n  ")}`);
      if (problems.length > 0) failed++;
    }
  } finally {
    await browser.close();
  }
  process.exit(failed > 0 ? 1 : 0);
}

main().catch((error) => {
  console.error(error);
  process.exit(2);
});
