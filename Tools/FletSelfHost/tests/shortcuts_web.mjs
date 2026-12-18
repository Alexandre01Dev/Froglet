// node shortcuts_web.mjs <bundle.js>: runs a `frog build --target web` bundle (tests/shortcuts.sh) with the little of a page
// its start-up touches.
const element = { setAttribute() {}, getAttribute() { return null; }, appendChild() {}, addEventListener() {}, style: {} };
globalThis.document = { documentElement: element, body: element, head: element, addEventListener() {},
    createElement() { return { ...element }; }, querySelector() { return null; } };
globalThis.window = globalThis;
globalThis.addEventListener = () => {};
globalThis.matchMedia = () => ({ matches: false, addEventListener() {} });
const { pathToFileURL } = await import("node:url");
await import(pathToFileURL(process.argv[2]).href);
