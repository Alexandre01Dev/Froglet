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

const CHECKS = { "header-search": headerSearch };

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
