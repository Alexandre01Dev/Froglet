// What the scripts of this folder share: the modules they load (playwright-core, pngjs) and the Chromium they launch.
import fs from "node:fs";
import { createRequire } from "node:module";
import os from "node:os";
import path from "node:path";

const LOCAL = process.env.LOCALAPPDATA ?? path.join(os.homedir(), "AppData", "Local");
const DEFAULT_CHROME = path.join(LOCAL, "ms-playwright", "chromium-1228", "chrome-win64", "chrome.exe");

/**
 * The Chromium to launch. Run from inside the Claude desktop app (an MSIX package), %LOCALAPPDATA% is virtualized:
 * the default path exists for this process, but Windows' side-by-side loader resolves chrome.exe's manifest on the
 * real disk and refuses to start it ("side-by-side configuration is incorrect", spawn UNKNOWN). The same file under
 * Packages\Claude_*\LocalCache is the real one, and starts.
 */
export function defaultChrome() {
  const local = LOCAL;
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

// ───────────────────────────── modules ─────────────────────────────

export function load(name) {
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

/** Playwright's Chromium, headless, drawing text the same way on every run. */
export async function launch(chrome) {
  const { chromium } = load("playwright-core");
  return chromium.launch({
    executablePath: chrome ?? process.env.CHROME ?? defaultChrome(),
    headless: true,
    args: ["--font-render-hinting=none", "--disable-lcd-text", "--force-color-profile=srgb", "--hide-scrollbars"],
  });
}
