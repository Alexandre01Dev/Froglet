// Code that a reader changes in the page itself, and what it draws beside it. Ribbit's editor takes the place of the code when the
// reader puts a hand on it, not before: a page that is only read loads nothing of it.
//
//   import { mount } from "./kit.js";
//   const block = mount(element, { froglet: "/kit/froglet/" });
//
// element holds the code as the page wrote it, one <pre data-file="main.fletx"> for each file: that is what one reads without
// JavaScript, before the editor comes, and what a search engine reads. The page may have coloured it. Without them, `files` has
// the texts.
//
//   files      { name: text }                         in the place of the <pre>
//   active     "main.fletx"                           the file in front
//   view       true: beside the code, or under it where there is less room; false: none; an element: drawn there
//   theme      "light" or "dark"; without it, the color-scheme of the element
//   colors     { "editor.background": "#fff", … }     over those of the theme, by the names that Ribbit gives them
//   locale     "fr" or "en"; without it, the language of the page
//   lines      [6, 24]                                the least and the most lines that the code shows; it scrolls after them
//   project    "notes"                                its name in the large Ribbit; large: false takes the button away
//   froglet, page, others, ahead, css                 those of maker.js
//   frog       () => import("…/frog-cli.js")          the terminal of the large Ribbit
//   onChange(files)                                   at each change, whoever made it
//
// It answers { files, open(), reset(), put(name, text), setTheme(theme), show(name), close() }.
import { maker } from "./maker.js";
import { Preview } from "./preview.js";
import { ouvre, precharge } from "./ribbit-ide.js";

const SMALL = new URL("dist/small/index.html", import.meta.url).href;
const LINE = 23;
/** An error is named once it has stayed a moment: code that is being typed is wrong at every other key. */
const PATIENCE = 700;
const WORDS = {
    en: { files: "Files", reset: "Start over", large: "Open in Ribbit", change: "{0}: Enter or a click to change it", editor: "{0}, in Ribbit. Escape leaves the text.", error: "{0}, line {1}: {2}", nothing: "This program draws nothing and prints nothing.", loading: "The compiler is coming…", failed: "Ribbit could not be loaded." },
    fr: { files: "Fichiers", reset: "Recommencer", large: "Ouvrir dans Ribbit", change: "{0}\u00a0: Entrée ou un clic pour le changer", editor: "{0}, dans Ribbit. Échap quitte le texte.", error: "{0}, ligne {1}\u00a0: {2}", nothing: "Ce programme ne dessine rien et n’écrit rien.", loading: "Le compilateur arrive…", failed: "Ribbit n’a pas pu se charger." },
};
const put = (words, ...values) => words.replace(/\{(\d)\}/g, (all, at) => values[at]);
const SETTINGS = JSON.stringify({ "editor.fontSize": 14, "editor.lineHeight": LINE, "editor.minimap.enabled": false, "editor.scrollBeyondLastLine": false, "editor.folding": false, "editor.mouseWheelZoom": false });

const LOOK = `
:host { --ribbit-ground: #fff; --ribbit-bar: #f1f4f0; --ribbit-ink: #1c2822; --ribbit-quiet: #5b6b62; --ribbit-line: #dde4dd; --ribbit-lit: #fff; --ribbit-focus: #1f7a4a; --ribbit-wrong: #a3261d; --ribbit-radius: 12px;
  display: block; container-type: inline-size; color: var(--ribbit-ink); font: 500 14px/1.4 system-ui, sans-serif; }
:host([data-theme="dark"]) { --ribbit-ground: #17171a; --ribbit-bar: #0b0b0c; --ribbit-ink: #ececef; --ribbit-quiet: #a3a3aa; --ribbit-line: #2b2b30; --ribbit-lit: #26262a; --ribbit-focus: #71d7a2; --ribbit-wrong: #ff9a8f; }
* { box-sizing: border-box; }
[hidden] { display: none !important; }
.block { border: 1px solid var(--ribbit-line); border-radius: var(--ribbit-radius); overflow: hidden; background: var(--ribbit-ground); }
.bar { display: flex; align-items: center; gap: 4px; padding: 6px; background: var(--ribbit-bar); }
.tabs { display: flex; flex: 1 1 auto; gap: 2px; min-width: 0; overflow-x: auto; scrollbar-width: none; }
button { border: 0; border-radius: 8px; padding: 7px 12px; background: none; color: var(--ribbit-quiet); font: inherit; white-space: nowrap; cursor: pointer; }
button:hover { color: var(--ribbit-ink); }
[role="tab"][aria-selected="true"] { background: var(--ribbit-lit); color: var(--ribbit-ink); }
.large { color: var(--ribbit-ink); font-weight: 600; }
.reset svg { display: none; width: 17px; height: 17px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
:focus-visible, ::slotted(pre:focus-visible) { outline: 2px solid var(--ribbit-focus); outline-offset: -2px; }
.room { display: grid; }
.code { position: relative; min-width: 0; height: var(--tall); }
.still { height: 100%; overflow: auto; }
::slotted(pre) { margin: 0 !important; min-height: 100%; }
.still.plain ::slotted(pre) { padding: 0 16px 0 69px !important; font: 14px/${LINE}px "JetBrains Mono", ui-monospace, Menlo, Consolas, monospace !important; tab-size: 4; white-space: pre; cursor: text; width: max-content; min-width: 100%; }
.code iframe { position: absolute; inset: 0; width: 100%; height: 100%; border: 0; opacity: 0; color-scheme: normal; }
.code.on iframe { opacity: 1; }
.code.on .still { visibility: hidden; }
.view { position: relative; min-width: 0; height: 280px; border-top: 1px solid var(--ribbit-line); background: #fff; }
.view p { position: absolute; inset: 0; display: grid; place-content: center; margin: 0; padding: 20px; background: var(--ribbit-ground); color: var(--ribbit-quiet); text-align: center; }
.says { display: flex; }
.says button { flex: 1; padding: 10px 16px; border-radius: 0; border-top: 1px solid var(--ribbit-line); color: var(--ribbit-wrong); text-align: left; white-space: normal; overflow-wrap: anywhere; }
@container (max-width: 480px) {
  .reset { padding: 6px 9px; }
  .reset svg { display: block; }
  .reset span { display: none; }
}
@container (min-width: 720px) {
  .room.beside { grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr); }
  .room.beside .code { min-height: 100%; }
  .room.beside .view { height: auto; min-height: 240px; border-top: 0; border-left: 1px solid var(--ribbit-line); }
}
`;
let look = null;

export function mount(element, options = {}) { return new Block(element, options).hand(); }

class Block {
    constructor(element, options) {
        this.element = element;
        this.options = options;
        this.locale = /^fr/i.test(options.locale ?? (document.documentElement.lang || navigator.language)) ? "fr" : "en";
        this.words = WORDS[this.locale];
        this.pres = new Map([...element.querySelectorAll("pre[data-file]")].map((pre) => [pre.dataset.file, pre]));
        // A page that did not colour its code leaves the look of it to the block.
        this.plain = ![...this.pres.values()].some((pre) => pre.querySelector("span"));
        const first = options.files ?? Object.fromEntries([...this.pres].map(([name, pre]) => [name, pre.textContent]));
        for (const [name, text] of Object.entries(first)) {
            if (!this.pres.has(name)) this.pres.set(name, element.appendChild(Object.assign(document.createElement("pre"), { textContent: text })));
        }
        this.first = { ...first };
        this.files = { ...first };
        this.active = options.active in first ? options.active : Object.keys(first)[0];
        this.making = { froglet: options.froglet, locale: this.locale, page: options.page, others: options.others, ahead: options.ahead, css: options.css };
        this.maker = maker(this.making);
        this.turn = 0;
        this.draw();
        this.setTheme(options.theme);
        this.show(this.active, false);
    }

    /** What the page keeps. */
    hand() {
        const block = this;
        return {
            get files() { return { ...block.files }; },
            open: () => block.large(), reset: () => block.reset(), put: (name, text) => block.put({ [name]: text }), show: (name) => block.show(name),
            setTheme: (theme) => block.setTheme(theme), close: () => block.close(),
        };
    }

    draw() {
        const { element, options, words } = this, host = this.host = document.createElement("ribbit-code"), root = host.attachShadow({ mode: "open" });
        if (!look) {
            look = new CSSStyleSheet();
            look.replaceSync(LOOK);
            // The code has the font of the editor before it comes: nothing moves under the hand.
            document.fonts.add(new FontFace("JetBrains Mono", `local("JetBrains Mono"), url("${new URL("dist/jetbrains-mono-400.woff2", import.meta.url).href}") format("woff2")`, { weight: "400", display: "swap" }));
        }
        root.adoptedStyleSheets = [look];
        root.innerHTML = `<div class="block"><div class="bar"><div class="tabs" role="tablist"></div><button type="button" class="reset" hidden><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 5v5h5M4.6 10A8 8 0 1 1 4 13.5"/></svg><span></span></button><button type="button" class="large"></button></div>
<div class="room"><div class="code"><div class="still"><slot></slot></div></div></div><div class="says" role="status"><button type="button" hidden></button></div></div>`;
        const $ = (name) => root.querySelector(name);
        [this.tabs, this.again, this.big, this.room, this.code, this.still, this.says] = [".tabs", ".reset", ".large", ".room", ".code", ".still", ".says button"].map($);
        this.tabs.setAttribute("aria-label", words.files);
        this.still.classList.toggle("plain", this.plain);
        for (const name of Object.keys(this.files)) {
            const tab = this.tabs.appendChild(Object.assign(document.createElement("button"), { type: "button", textContent: name }));
            tab.role = "tab";
            tab.dataset.name = name;
            tab.addEventListener("click", () => this.show(name));
        }
        this.tabs.addEventListener("keydown", (event) => {
            const all = [...this.tabs.children], at = all.indexOf(event.target), to = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: all.length - 1 }[event.key];
            if (to === undefined) return;
            event.preventDefault();
            const next = all[(to + all.length) % all.length];
            this.show(next.dataset.name);
            next.focus();
        });
        this.again.querySelector("span").textContent = words.reset;
        this.again.setAttribute("aria-label", words.reset);
        this.again.addEventListener("click", () => { this.reset(); this.tab().focus(); });
        this.big.textContent = words.large;
        this.big.hidden = options.large === false;
        this.big.addEventListener("click", () => this.large());
        this.big.addEventListener("pointerenter", ({ pointerType }) => { if (pointerType === "mouse") this.over = setTimeout(precharge, 150); });
        this.big.addEventListener("pointerleave", () => clearTimeout(this.over));
        this.says.addEventListener("click", () => { const { file, line, column } = this.wrong; if (file in this.files) this.show(file); this.edit({ line, column }); });

        // The code as the page wrote it: it stays in the page, and is what one sees until the editor is there.
        for (const [name, pre] of this.pres) {
            pre.tabIndex = 0;
            pre.setAttribute("aria-label", put(words.change, name));
            pre.addEventListener("click", (event) => { if (getSelection().isCollapsed) this.edit(placeOf(pre, event)); });
            pre.addEventListener("keydown", (event) => { if (event.key === "Enter" && event.target === pre) { event.preventDefault(); this.edit({ line: 1, column: 1 }); } });
            host.append(pre);
        }
        // The editor comes while the pointer rests on the code, before the click that needs it.
        let rests = 0;
        this.still.addEventListener("pointerenter", ({ pointerType }) => { if (pointerType === "mouse" && !navigator.connection?.saveData) rests = setTimeout(() => this.bring().catch(() => {}), 200); });
        this.still.addEventListener("pointerleave", () => clearTimeout(rests));
        element.append(host);

        const { view = true } = options;
        if (!view) return;
        this.stage = view instanceof Element ? view : this.room.appendChild(Object.assign(document.createElement("div"), { className: "view" }));
        this.room.classList.toggle("beside", this.stage !== view);
        if (this.stage !== view) this.empty = this.stage.appendChild(Object.assign(document.createElement("p"), { hidden: true }));
        this.preview = new Preview(this.stage, {
            locale: this.locale,
            onShown: () => { this.note(""); this.right(); },
            onNothing: () => { this.note(words.nothing); this.right(); },
            onWrong: (problem) => { this.tell([...this.problems ?? [], problem]); this.fails(problem); },
            onOpen: (name) => { this.maker.runner.page = name; this.make(); },
            onEscape: () => this.tab().focus(),
        });
        // Nothing is compiled for a block that nobody has reached.
        this.sight = new IntersectionObserver((seen) => { if (seen.some(({ isIntersecting }) => isIntersecting)) { this.sight.disconnect(); this.make(); } }, { rootMargin: "200px" });
        this.sight.observe(host);
    }

    tab(name = this.active) { return [...this.tabs.children].find((tab) => tab.dataset.name === name); }

    /** A file comes in front. */
    show(name, tells = true) {
        this.active = name;
        for (const tab of this.tabs.children) {
            const on = tab.dataset.name === name;
            tab.ariaSelected = String(on);
            tab.tabIndex = on ? 0 : -1;
            if (on && tells) tab.scrollIntoView({ block: "nearest", inline: "nearest" });
        }
        for (const [one, pre] of this.pres) pre.hidden = one !== name;
        this.tall();
        if (this.frame) this.frame.title = put(this.words.editor, name);
        if (tells) this.inside?.tell("show", { active: name });
    }

    /** The place that the code takes: that of its lines. */
    tall() {
        const [least, most] = this.options.lines ?? [6, 24], lines = this.files[this.active].replace(/\n$/, "").split("\n").length;
        this.code.style.setProperty("--tall", `${Math.min(most, Math.max(least, lines + 1)) * LINE + 12}px`);
    }

    setTheme(theme) {
        const scheme = getComputedStyle(this.element).colorScheme;
        this.theme = theme || (/dark/.test(scheme) && (!/light/.test(scheme) || matchMedia("(prefers-color-scheme: dark)").matches) ? "dark" : "light");
        this.host.dataset.theme = this.theme;
        this.preview?.setScheme(this.theme);
        this.inside?.tell("theme", this.look());
    }
    look() { return { theme: `etang-${this.theme}`, colors: this.options.colors ? JSON.stringify(this.options.colors) : "" }; }

    // ---- The editor

    /** Ribbit's editor on the files of the block, made once. */
    bring() {
        return this.coming ??= new Promise((done, fail) => {
            const frame = this.frame = Object.assign(document.createElement("iframe"), { src: SMALL, title: put(this.words.editor, this.active) });
            frame.setAttribute("allow", "clipboard-read; clipboard-write");
            frame.addEventListener("load", () => {
                const inside = frame.contentWindow.ribbit;
                if (!inside) return fail(new Error("Ribbit could not be loaded: " + SMALL));
                inside.ready.then(() => {
                    inside.open({ files: Object.entries(this.files).map(([name, text]) => ({ name, text })), active: this.active, ...this.look(), settings: SETTINGS, locale: this.locale, change: (name, text) => this.change({ [name]: text }), leave: () => this.tab().focus() });
                    this.inside = inside;
                    if (this.problems) inside.tell("problems", { problems: this.problems });
                    this.code.classList.add("on");
                    done(inside);
                });
            }, { once: true });
            this.code.append(frame);
        }).catch((error) => {
            // The next hand tries again.
            this.frame.remove();
            this.coming = null;
            console.error(error);
            this.fails({ message: this.words.failed });
            throw error;
        });
    }

    /** The caret in the text of the file in front, at { line, column } from 1. */
    async edit(at) {
        this.code.setAttribute("aria-busy", "true");
        try {
            const inside = await this.bring();
            this.frame.focus();
            inside.tell("at", at);
        } catch { /* the block says it */ } finally { this.code.removeAttribute("aria-busy"); }
    }

    // ---- The files

    /** Texts that the reader wrote. */
    change(texts) {
        Object.assign(this.files, texts);
        for (const name of Object.keys(texts)) this.pres.get(name).textContent = texts[name];
        const same = Object.keys(this.first).every((name) => this.first[name] === this.files[name]);
        if (same !== this.again.hidden) {
            this.again.hidden = same;
            this.tab().scrollIntoView({ block: "nearest", inline: "nearest" });
        }
        this.tall();
        clearTimeout(this.waits);
        this.waits = setTimeout(() => this.make(), 200);
        this.options.onChange?.({ ...this.files });
    }

    /** Texts that come from the page: one step to undo in the editor. */
    put(texts) {
        const other = Object.fromEntries(Object.entries(texts).filter(([name, text]) => name in this.files && this.files[name] !== text));
        if (Object.keys(other).length === 0) return;
        for (const [name, text] of Object.entries(other)) this.inside?.tell("put", { name, text });
        this.change(other);
    }

    reset() { this.put(this.first); }

    /** The whole of Ribbit over the page, on the same files. */
    large() {
        const { options } = this;
        return ouvre({
            files: this.files, actif: this.active, depuis: this.host, projet: options.project ?? "", langue: this.locale, theme: this.theme, frog: options.frog, ...maker(this.making),
            onFerme: (files) => this.put(files),
        });
    }

    // ---- What the code draws

    async make() {
        const turn = ++this.turn, slow = setTimeout(() => { if (!this.preview?.now) this.note(this.words.loading); }, 400);
        let answer;
        try { answer = await this.maker.compile(this.files); } catch (error) {
            console.error(error);
            return this.fails({ message: String(error?.message ?? error) });
        } finally { clearTimeout(slow); }
        if (turn !== this.turn || answer.cancelled) return;
        this.tell(answer.problems);
        if (!answer.ok) return this.fails(answer.problems.find(({ severity }) => severity !== "warning") ?? { message: "" });
        if (this.preview) this.preview.draw(this.maker.runner(answer, this.files)); else this.right();
    }

    tell(problems) {
        this.problems = problems;
        this.inside?.tell("problems", { problems });
    }

    /** A sentence in the place of the page that is not there. */
    note(text) {
        if (!this.empty) return;
        this.empty.hidden = !text;
        this.empty.textContent = text;
    }

    right() {
        clearTimeout(this.patience);
        this.says.hidden = true;
    }

    fails(problem) {
        const { file, line = 1, column = 1, message, help } = problem;
        this.wrong = { file, line, column };
        const say = () => {
            const text = [message, help].filter(Boolean).join(" ");
            this.says.textContent = file ? put(this.words.error, file, line, text) : text;
            this.says.hidden = false;
            if (!this.preview?.now) this.note("");
        };
        clearTimeout(this.patience);
        if (this.says.hidden) this.patience = setTimeout(say, PATIENCE); else say();
    }

    /** The page as it was. */
    close() {
        this.sight?.disconnect();
        this.preview?.close();
        clearTimeout(this.waits);
        clearTimeout(this.patience);
        this.turn++;
        for (const pre of this.pres.values()) { pre.hidden = false; this.element.append(pre); }
        this.host.remove();
    }
}

/** Where a click is in the text of a <pre>: { line, column }, from 1. */
function placeOf(pre, { clientX, clientY }) {
    const spot = document.caretPositionFromPoint?.(clientX, clientY) ?? document.caretRangeFromPoint?.(clientX, clientY), node = spot?.offsetNode ?? spot?.startContainer;
    if (!node || !pre.contains(node)) return { line: 1e6, column: 1e6 };
    const before = document.createRange();
    before.setStart(pre, 0);
    before.setEnd(node, spot.offset ?? spot.startOffset);
    const lines = before.toString().split("\n");
    return { line: lines.length, column: lines.at(-1).length + 1 };
}
