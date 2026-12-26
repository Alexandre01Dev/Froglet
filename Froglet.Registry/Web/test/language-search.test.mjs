// From the repository root: node --test Froglet.Registry/Web/test/language-search.test.mjs
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { Script } from "node:vm";

const app = new Script(readFileSync(new URL("../Assets/app.js", import.meta.url), "utf8"), { filename: "app.js" });
const flush = () => new Promise(resolve => setImmediate(resolve));
const root = "/docs/demo/1.0.0/languages/";
const languages = ["froglet", "froglet-examples", "moss", "receipt", "fgram"];
const example = [["froglet", "flet"], ["receipt", "receipt"]];

// Only the controls and events used by app.js. Each page has its own document,
// clock and fetch queue. A reply can arrive even after its signal was aborted.
function page({ name = "demo", version = "1.0.0", ids = languages, groups = [], storage = new Map() } = {}) {
  class Element {
    children = [];
    listeners = {};
    hidden = false;
    constructor(selector, props = {}) {
      this.selector = selector;
      this.attributes = {};
      Object.assign(this, props);
    }
    add(selector, props) { return this.appendChild(new Element(selector, props)); }
    appendChild(child) {
      child.parent = this;
      this.children.push(child);
      return child;
    }
    replaceChildren() {
      for (const child of this.children) child.parent = null;
      this.children = [];
    }
    cloneNode(deep) {
      const copy = new Element(this.selector, { hidden: this.hidden });
      if (deep) for (const child of this.children) copy.appendChild(child.cloneNode(true));
      return copy;
    }
    setAttribute(key, value) { this.attributes[key] = value; }
    getAttribute(key) { return this.attributes[key] ?? null; }
    hasAttribute(key) { return this.selector === `[${key}]` || key in this.attributes; }
    querySelectorAll(selector) {
      const matches = [];
      function visit(node) {
        for (const child of node.children) {
          if (child.selector === selector) matches.push(child);
          visit(child);
        }
      }
      visit(this);
      return matches;
    }
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
    closest(selectors) {
      return selectors.split(", ").includes(this.selector) ? this : this.parent?.closest(selectors) ?? null;
    }
    contains(other) {
      for (let node = other; node; node = node.parent) if (node === this) return true;
      return false;
    }
    addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
    fire(type, props = {}) {
      const event = { target: this, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; }, ...props };
      for (let node = this; node; node = node.parent) {
        for (const listener of node.listeners[type] ?? []) listener(event);
        if (type === "focus") break;
      }
      return event.defaultPrevented;
    }
    focus() {
      const previous = document.activeElement;
      if (previous === this) return;
      document.activeElement = null;
      previous?.fire("focusout", { relatedTarget: this });
      document.activeElement = this;
      this.fire("focus");
      this.fire("focusin", { relatedTarget: previous });
    }
    click() { this.fire("click"); }
    select() { this.selection = [0, this.value.length]; }
  }

  // Match LanguageSearch in parts.fletx, Navigation in docs.fletx and TabGroup in markdown.fletx.
  const document = new Element("document");
  document.createElement = tag => new Element(tag);
  const site = document.add("input", { value: "" });
  document.getElementById = id => id === "site-search" ? site : null;
  const location = { origin: "https://registry.invalid" };
  const nav = document.add("[data-language-nav]");
  for (const id of ids) nav.add('nav[aria-label="Documentation"] a[href]', {
    origin: location.origin, pathname: `/docs/${name}/${version}/languages/${id}`
  });
  const bar = document.add("[data-doc-package]", { hidden: true, dataset: { docPackage: name, docVersion: version } });
  const input = bar.add("input", { value: "Froglet", type: "search" });
  const links = bar.add("[data-language-links]");
  const list = bar.add("#language-results", { hidden: true });
  const more = bar.add("[data-language-more]", { hidden: true });
  const model = bar.add("[data-language-row]", { hidden: true });
  model.add("button");
  model.add("span");
  const status = bar.add('[role="status"]');
  const guides = ["froglet", "fletx", "moss"].map(guide => bar.add("[data-guide]", { hidden: true, dataset: { guide } }));
  const tabs = groups.map(group => {
    const box = document.add("[data-tabs]");
    const strip = box.add("[data-tab-list]", { hidden: true });
    return group.map(([textContent, lang]) => {
      const button = strip.add("[data-tab-button]", { textContent });
      button.setAttribute("data-tab-language", lang);
      const panel = box.add("[data-tab]");
      panel.add("[data-tab-label]");
      return { button, panel };
    });
  });
  const sessionStorage = {
    getItem: key => storage.get(key) ?? null,
    setItem: (key, value) => storage.set(key, value)
  };
  let now = 0;
  const timers = new Map();
  function advance(ms) {
    now += ms;
    for (const [fn, time] of timers) if (time <= now && timers.delete(fn)) fn();
  }
  const calls = [];
  function fetch(url, options) {
    return new Promise(resolve => {
      calls.push({
        url, ...options,
        reply(body, ok = true) { resolve({ ok, json: () => body, text: () => body }); },
        guide(...ids) {
          const base = url.replace(/llms\.txt$/, "languages/");
          this.reply(ids.map(id => `- [${id}](${base}${id}.md)`).join("\n"));
        }
      });
    });
  }
  app.runInNewContext({
    document, Element, sessionStorage, location, fetch, AbortController, window: { fetch, AbortController },
    setTimeout(fn, delay) { timers.set(fn, now + delay); return fn; }, clearTimeout(fn) { timers.delete(fn); }
  });

  function edit(value, caret = value.length) {
    input.focus();
    input.value = value;
    input.selection = [caret, caret];
    input.fire("input");
  }
  function key(key, props) {
    const target = document.activeElement;
    const prevented = target.fire("keydown", { key, ...props });
    if (!prevented && key === "Enter" && target.selector === "button") target.click();
    return prevented;
  }
  async function search(query, packages) {
    edit(query);
    advance(240);
    const call = calls.at(-1);
    assert.equal(call.url, "/v1/search?q=" + encodeURIComponent(query.trim().toLowerCase()));
    const start = calls.length;
    call.reply(packages.map(name => ({ name, version: "1.0.0" })));
    await flush();
    return calls.slice(start);
  }
  return {
    bar, input, list, status, guides, links, more, site, tabs, nav, storage, calls, advance, edit, key, search,
    focused: node => document.activeElement === node,
    buttons: () => list.querySelectorAll("button"),
    titles: () => list.querySelectorAll("button").map(b => b.textContent)
  };
}

const hrefs = node => node.querySelectorAll("a").map(a => a.href);
function selected(group, index) {
  group.forEach(({ button, panel }, i) => {
    assert.equal(button.getAttribute("aria-selected"), String(i === index));
    assert.equal(button.tabIndex, i === index ? 0 : -1);
    assert.equal(panel.hidden, i !== index);
  });
}

test("Froglet starts selected even when its source tab is second; references and examples share a row", () => {
  const p = page({ groups: [[...example].reverse()] });
  assert.equal(p.bar.hidden, false);
  assert.equal(p.input.value, "Froglet");
  assert.equal(p.list.hidden, true);
  selected(p.tabs[0], 1);
  assert.deepEqual(hrefs(p.links), [root + "froglet", root + "froglet-examples"]);
  assert.ok(p.guides.every(g => g.hidden));
  p.input.focus();
  assert.deepEqual(p.input.selection, [0, 7]);
  assert.equal(p.titles()[0], "Froglet");
  assert.ok(!p.titles().includes("froglet-examples"));
  p.advance(1000);
  assert.equal(p.calls.length, 0);
});

test("home offers built-in guides immediately and cancels the default search on selection", () => {
  const p = page({ name: "", version: "", ids: [] });
  assert.equal(p.guides[0].hidden, false);
  p.input.focus();
  assert.deepEqual(p.titles(), ["Froglet", "Fletx", "Moss"]);
  p.edit(" MoSS ");
  assert.equal(p.key("Enter"), true);
  assert.equal(p.input.value, "Moss");
  assert.ok(!p.guides[2].hidden && p.guides[2].open);
  assert.deepEqual(hrefs(p.links), []);
  p.advance(240);
  assert.equal(p.calls.length, 0);
});

test("editing stays in the field; Escape consumes the search input's native clear action", () => {
  const p = page();
  p.edit("mss", 1);
  p.input.click();
  assert.deepEqual(p.input.selection, [1, 1]);
  p.edit("moss", 2);
  for (const key of ["ArrowLeft", "ArrowRight", "Home", "End", "Backspace", "Delete", "/"]) {
    assert.equal(p.key(key), false, key);
    assert.ok(p.focused(p.input));
  }
  assert.equal(p.input.value, "moss");
  assert.deepEqual(p.titles(), ["Moss"]);
  p.key("Enter");
  p.edit("rece");
  const consumed = p.key("Escape");
  assert.equal(p.input.value, "Moss");
  assert.equal(p.list.hidden, true);
  p.advance(240);
  assert.equal(p.calls.length, 0);
  assert.ok(consumed, "Escape would clear the restored value in a search field");
});

test("the input method owns Enter and the arrows while composing", () => {
  const p = page();
  p.edit("mos");
  for (const key of ["Enter", "ArrowDown", "ArrowUp", "Escape"]) {
    assert.equal(p.key(key, { isComposing: true }), false, key);
    assert.ok(p.focused(p.input));
    assert.equal(p.input.value, "mos");
    assert.equal(p.list.hidden, false);
  }
  assert.equal(p.storage.size, 0);
});

test("arrow navigation and native button activation leave focus in the visible search field", () => {
  const p = page();
  p.input.focus();
  const [first, second] = p.buttons();
  assert.ok(p.key("ArrowDown") && p.focused(first));
  assert.ok(p.key("ArrowUp") && p.focused(p.input));
  p.key("ArrowDown");
  assert.ok(p.key("ArrowDown") && p.focused(second));
  p.key("Enter");
  assert.equal(p.input.value, second.textContent);
  assert.equal(p.list.hidden, true);
  assert.ok(p.focused(p.input), "the chosen button is now hidden");
});

test("a local choice survives reload only for this package, version and public language", () => {
  const p = page({ groups: [example] });
  p.edit("receipt");
  p.key("Enter");
  selected(p.tabs[0], 1);
  const storage = p.storage;
  assert.equal(storage.get("frogpkg-examples:demo@1.0.0"), "receipt");
  const fresh = page({ storage, groups: [example] });
  assert.equal(fresh.input.value, "receipt");
  selected(fresh.tabs[0], 1);
  assert.deepEqual(hrefs(fresh.links), [root + "receipt"]);
  for (const change of [{ version: "2.0.0" }, { name: "other" }, { ids: ["froglet"] }]) {
    assert.equal(page({ storage, ...change }).input.value, "Froglet");
  }
  const denied = page({ storage: null });
  assert.equal(denied.input.value, "Froglet");
  denied.edit("receipt");
  denied.key("Enter");
  assert.equal(denied.input.value, "receipt");
});

test("only translated groups follow the picker; other tabs keep their own keyboard selection", () => {
  const p = page({ groups: [
    example, [["froglet", "flet"], ["moss", "moss"]],
    [["Setup", "flet"], ["Install", "receipt"]], [["Linux", ""], ["Mac", ""]],
    [["froglet", "flet"], ["private", "private"]], [["froglet", "flet"], ["froglet", "froglet"]]
  ] });
  for (const group of p.tabs.slice(2)) {
    group[0].button.focus();
    assert.ok(p.key("ArrowRight") && p.focused(group[1].button));
    selected(group, 1);
  }
  p.edit("receipt");
  p.key("Enter");
  selected(p.tabs[0], 1);
  selected(p.tabs[1], 0);
  assert.match(p.status.textContent, /^1 shown in the original language/);
  p.edit("froglet");
  p.key("Enter");
  selected(p.tabs[0], 0);
  for (const group of p.tabs.slice(2)) selected(group, 1);
});

test("a large catalogue shows eight rows, ranks an exact match and keeps the last entry reachable", () => {
  const ids = Array.from({ length: 5000 }, (_, i) => `a-lang${i}`);
  const p = page({ ids: [...ids, "froglet", "lang"] });
  assert.equal(p.nav.hidden, true);
  assert.equal(page({ ids: ids.slice(0, 12) }).nav.hidden, false);
  p.input.focus();
  assert.equal(p.titles()[0], "Froglet");
  p.edit("lang");
  assert.equal(p.titles().length, 8);
  assert.ok(!p.list.hidden && p.list.children.every(row => !row.hidden));
  assert.equal(p.titles()[0], "lang");
  p.edit("lang4999");
  assert.deepEqual(p.titles(), ["a-lang4999"]);
  p.key("Enter");
  assert.deepEqual(hrefs(p.links), [root + "a-lang4999"]);
});

test("the registry search is debounced, encoded and capped at ten explicit batches of five", async () => {
  const p = page();
  p.edit("r");
  p.advance(500);
  assert.equal(p.calls.length, 0);
  p.edit("re");
  p.advance(239);
  assert.equal(p.calls.length, 0);
  const packages = Array.from({ length: 73 }, (_, i) => `pkg${i}`);
  await p.search(" A & B ", packages);
  for (let i = 0; i < 50; i += 5) {
    assert.equal(p.more.hidden, true);
    assert.equal(p.calls.length, 1 + i + 5);
    const batch = p.calls.slice(1 + i);
    assert.deepEqual(batch.map(c => c.url), packages.slice(i, i + 5).map(n => `/docs/${n}/1.0.0/llms.txt`));
    for (const call of batch) call.guide("a");
    await flush();
    assert.equal(p.more.hidden, i === 45);
    if (i !== 45) {
      p.more.focus();
      p.more.click();
      assert.ok(p.focused(p.input));
    }
  }
  assert.equal(p.calls.length, 51);
  assert.ok(p.calls.every(c => c.mode === "same-origin" && c.redirect === "error"));
  assert.match(p.status.textContent, /No matching language/);
});

test("a package name finds a second-batch language even when the first guides are unusable", async () => {
  const p = page();
  const batch = await p.search("pond", ["one", "two", "three", "four", "five", "pond.tools"]);
  batch[0].reply("", false);
  batch[1].reply("- [pond](/docs/another/1.0.0/languages/pond.md)");
  batch[2].reply("- [pond](/docs/three/1.0.0/languages/pond.md)\n" + "x".repeat(262144));
  batch[3].guide("pond/extra");
  batch[4].guide("unrelated");
  await flush();
  assert.deepEqual(p.titles(), []);
  assert.equal(p.more.hidden, false);
  p.more.focus();
  p.more.click();
  const last = p.calls.at(-1);
  assert.equal(last.url, "/docs/pond.tools/1.0.0/llms.txt");
  last.guide("garden");
  await flush();
  assert.deepEqual(p.titles(), ["garden"]);
  assert.deepEqual(hrefs(p.list), ["/docs/pond.tools/1.0.0/languages/garden"]);
  assert.equal(p.more.hidden, true);
});

test("without navigation, the package's own guide joins the first batch", async () => {
  const p = page({ ids: [] });
  p.input.focus();
  p.advance(240);
  assert.equal(p.calls[0].url, "/v1/search?q=froglet");
  p.calls[0].reply([]);
  await flush();
  assert.equal(p.calls[1].url, "/docs/demo/1.0.0/llms.txt");
  p.calls[1].guide("froglet", "froglet-examples");
  await flush();
  assert.deepEqual(hrefs(p.list.children[0]), [root + "froglet", root + "froglet-examples"]);
});

test("identically named languages keep their owners, links and translations separate", async () => {
  const p = page({ groups: [example] });
  p.edit("receipt");
  p.key("Enter");
  const calls = await p.search("receipt", ["demo", "alpha", "beta"]);
  assert.equal(calls.length, 2);
  calls[1].guide("receipt", "receipt-examples");
  calls[0].guide("receipt");
  await flush();
  assert.deepEqual(p.titles(), ["receipt", "receipt", "receipt"]);
  assert.deepEqual(p.list.querySelectorAll("span").map(s => s.textContent), ["demo 1.0.0", "beta 1.0.0", "alpha 1.0.0"]);
  const beta = "/docs/beta/1.0.0/languages/receipt";
  assert.deepEqual(p.list.children.map(hrefs), [[root + "receipt"], [beta, beta + "-examples"], ["/docs/alpha/1.0.0/languages/receipt"]]);
  p.buttons()[1].click();
  assert.deepEqual(hrefs(p.links), [beta, beta + "-examples"]);
  selected(p.tabs[0], 0);
  assert.match(p.status.textContent, /No translation/);
  assert.equal(page({ storage: p.storage }).input.value, "Froglet");
});

test("late search and guide replies cannot replace a newer query or leak into the catalogue", async () => {
  const p = page();
  p.edit("old");
  p.advance(240);
  const old = p.calls[0];
  const [slow] = await p.search("slow", ["slow"]);
  const [quick] = await p.search("quick", ["quick"]);
  assert.ok(old.signal.aborted && slow.signal.aborted && !quick.signal.aborted);
  quick.guide("quick");
  await flush();
  old.reply([{ name: "late", version: "1.0.0" }]);
  slow.guide("quick-stale");
  await flush();
  assert.equal(p.calls.length, 5);
  assert.deepEqual(p.titles(), ["quick"]);
  p.edit("q");
  assert.deepEqual(p.titles(), ["quick"]);
  p.edit("close");
  p.advance(240);
  const last = p.calls.at(-1);
  p.site.focus();
  assert.ok(last.signal.aborted);
  assert.ok(p.focused(p.site));
  last.reply([{ name: "closed", version: "1.0.0" }]);
  await flush();
  assert.equal(p.calls.length, 6);
  assert.equal(p.list.hidden, true);
  assert.equal(p.input.value, "Froglet");
});

test("a batch finishing during keyboard navigation appears on return without displacing focus", async () => {
  const p = page();
  const batch = await p.search("receipt", ["a", "b", "c", "d", "e", "f"]);
  const first = p.buttons()[0];
  p.key("ArrowDown");
  assert.ok(p.focused(first));
  for (const call of batch) call.guide("receipt");
  await flush();
  assert.ok(p.focused(first) && p.list.contains(first));
  p.key("ArrowUp");
  assert.ok(p.focused(p.input));
  assert.equal(p.input.value, "receipt");
  assert.equal(p.buttons().length, 6);
  assert.equal(p.more.hidden, false);
  assert.doesNotMatch(p.status.textContent, /Searching/);
});
