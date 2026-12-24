// The section #project: a project seen from above, on water. Three views hang on its wire: the inn, an agent at work in it,
// and Froglet's own compiler, which comes only when somebody asks for it.
import { h } from "../dom.js";
import { opener } from "./above.js";
import { Agent } from "./agent.js";
import { Answers } from "./answers.js";
import { factsOf } from "./facts.js";
import { inn, prints } from "./inn.js";
import { Pond } from "./pond.js";
import { Water } from "./scene.js";
import { Wire } from "./wire.js";

/** The words of the section stand in the page: data-title-rains is title.rains, data-lake-root is lake.root, data-said-uses is
 *  saidUses, and its forms (none, one, many) are parted by a bar. */
function wordsOf(element) {
    const words = { title: {}, lake: {} }, french = document.documentElement.lang === "fr";
    for (const [key, text] of Object.entries(element.dataset)) {
        // French holds a sign to the word before it. The build does it in the text of the page, not in these words.
        const own = /^(title|lake)([A-Z])(.*)/.exec(key), held = french ? text.replace(/ (?=[:;!?])/g, "\u00a0") : text, said = held.includes("|") ? held.split("|") : held;
        if (own) words[own[1]][own[2].toLowerCase() + own[3]] = said; else words[key] = said;
    }
    return words;
}

// Its style comes with it: nobody waits for it at the top of the page.
await new Promise((done) => {
    const link = h("link", { rel: "stylesheet", href: new URL("style.css", import.meta.url), onload: done, onerror: done });
    document.head.append(link);
});

export class Project {
    /** `stage` is the one at the top of the page, where a function can be opened as nodes. */
    constructor(section, { stage = null } = {}) {
        const say = this.say = wordsOf(section.querySelector("[data-pond-words]"));
        this.wire = new Wire({ inn: say.viewInn, agent: say.viewAgent, compiler: say.viewCompiler }, { label: say.views, onopen: (name) => this.see(name) });
        this.tells = h("p", { class: "seen-tells", "aria-live": "polite" });
        this.all = h("div", { class: "seen-from-above" });
        const files = inn(say.title), facts = factsOf(files), pond = new Pond(facts, "inn"), map = h("div", { id: "pond", class: "water" }), open = stage && opener(stage, { say, prints });
        const water = new Water(map, { pond, facts, say, titles: say.title, onpick: (id) => { this.see("inn", true); answers.ask({ id }); } });
        const answers = this.answers = new Answers({ pond, scene: water, say, id: "outside/sky.flet#rains", titles: say.title, beside: open && h("button", { type: "button", class: "show-me", onclick: () => open(files, answers.id) }, say.open) });
        this.views = {
            inn: { tells: say.tellsInn, map, parts: answers.parts, comes: () => answers.comes() },
            agent: () => { const agent = new Agent({ pond, files, water, say, oncompiler: () => { this.see("compiler"); this.wire.choices.get("compiler").focus({ preventScroll: true }); this.wire.element.scrollIntoView({ block: "center" }); } }); return { tells: say.tellsAgent, map, parts: agent.parts, comes: () => agent.comes(), leaves: () => agent.stop() }; },
            compiler: () => this.compiler(),
        };
        section.querySelector("#pond").replaceWith(h("div", { class: "seen-views" }, this.wire.element, this.tells), this.all);
        this.put("inn", this.views.inn);
        this.wire.choose("inn");
        // The first stone falls by itself, when the pond is there to be seen.
        this.first = new IntersectionObserver(([one]) => { if (one.intersectionRatio > .45 || one.intersectionRect.height > innerHeight * .55) { this.first.disconnect(); if (!answers.asked) answers.ask(); } }, { threshold: [.2, .3, .4, .46, .6, .8] });
        this.first.observe(map);
    }
    /** Opens a view. `quiet`: somebody pressed a function, and the question about it follows. */
    async see(name, quiet = false) {
        const { open: before } = this;
        if (name === before) return;
        this.first.disconnect();
        this.open = name;
        this.wire.choose(name);
        const made = this.views[name];
        try {
            const view = typeof made === "function" ? await (this.views[name] = made()) : quiet ? made : await made;
            if (this.open !== name) return; // another one was asked for meanwhile
            this.put(name, this.views[name] = view);
            if (!quiet) view.comes();
        } catch (problem) {
            console.error(problem);
            this.views[name] = made;
            if (this.open !== name) return;
            this.wire.choose(this.open = before);
            this.tells.textContent = this.say.lost;
        }
    }
    put(name, { tells, map, parts }) {
        this.shown?.leaves?.();
        this.shown = this.views[name];
        Object.assign(this, { open: name });
        this.all.dataset.view = name;
        this.tells.textContent = tells;
        // The same pond stays where it is: somebody may have the focus on one of its functions.
        const [first, ...others] = this.all.children;
        if (first === map) { for (const one of others) one.remove(); this.all.append(...parts); } else this.all.replaceChildren(map, ...parts);
    }
    /** Froglet's compiler: its leaves, and the same three questions, about files. */
    async compiler() {
        const [{ Lake }, { fileFacts }, data] = await Promise.all([import("./lake.js"), import("./facts.js"), fetch(new URL("compiler.json", import.meta.url)).then((answer) => { if (!answer.ok) throw new Error(`compiler.json: ${answer.status}`); return answer.json(); })]);
        const { sizeOf, lengths } = await import("./lengths.js"), { lang } = document.documentElement, words = { ...this.say, ...this.say.lake }, pond = new Pond(fileFacts(data), "compiler"), map = h("div", { class: "water lake" });
        const lake = new Lake(map, { pond, data, say: words, onpick: (id) => answers.ask({ id }) }), folders = new Map();
        for (const [path] of data.files) { const folder = path.split("/").slice(0, -1).join("/"); folders.set(folder, [...(folders.get(folder) ?? []), path]); }
        const picker = h("select", { class: "seen-name", "aria-label": words.pick, onchange: () => answers.ask({ id: picker.value }) }, ...[...folders].sort(([a], [b]) => (a < b ? -1 : 1)).map(([folder, own]) => h("optgroup", { label: folder || words.root }, ...own.map((path) => h("option", { value: path }, path.split("/").at(-1))))));
        const answers = new Answers({ pond, scene: lake, say: words, id: "Text/TextSpan.flet", picker, foot: (json) => lengths([{ says: words.thisAnswer, parts: [{ bytes: sizeOf(JSON.stringify(json)), name: "0" }] }, { says: words.whole.replace("[files]", data.files.length), parts: [{ bytes: data.bytes, name: "" }] }], words.bytes) });
        return { tells: words.tellsCompiler.replace("[files]", data.files.length).replace("[lines]", data.lines.toLocaleString(lang)), map, parts: answers.parts, comes: () => answers.comes() };
    }
}
