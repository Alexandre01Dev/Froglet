// Beside a pond: which function, or which file, three questions about it, and pond's answer. One sentence for a person, then
// the same answer twice: as pond prints it in a terminal, and as an agent receives it.
import { h } from "../dom.js";
import { textOf } from "./pond.js";

const ASKS = ["impact", "uses", "calls"];
const capital = (word) => word[0].toUpperCase() + word.slice(1);
/** A sentence with something in it: fill("Changer [name]…", { name: element }) gives its parts. */
export const fill = (text, values) => text.split(/\[(\w+)\]/).map((part, i) => (i % 2 ? values[part] : part)).flat();
export const code = (text) => h("code", {}, text);
/** The form of a sentence for none, one or many. */
export const count = (forms, n) => forms[Math.min(n, 2)];
const joined = (parts, and) => parts.flatMap((part, i) => [i === 0 ? null : i === parts.length - 1 ? ` ${and} ` : ", ", part]).filter(Boolean);

export class Answers {
    /** `say` are the words of this pond, `titles` what a function does. The name may be a list to choose from (`picker`), `beside`
     *  it may stand a button, and `foot(json)` answers what stands under an answer. */
    constructor({ pond, scene, say, id, titles = {}, picker = null, beside = null, foot = null }) {
        Object.assign(this, { pond, scene, say, id, titles, picker, foot, command: "impact", reads: "terminal", asked: false });
        this.name = picker ?? h("h3", { class: "seen-name" });
        this.title = h("p", { class: "seen-title" });
        this.asks = ASKS.map((command) => h("button", { type: "button", class: "seen-ask", onclick: () => this.ask({ command }) }, h("span", {}, say[`ask${capital(command)}`]), h("code", {}, `pond ${command}`)));
        this.said = h("p", { class: "seen-said waits", "aria-live": "polite" });
        this.tabs = ["terminal", "agent"].map((reads) => h("button", { type: "button", class: "seen-reads", onclick: () => { this.reads = reads; this.write(); } }, say[reads]));
        this.text = h("div", { class: "seen-text", tabindex: "0", role: "region", "aria-label": say.answer });
        this.under = foot && h("div", { class: "seen-foot" });
        this.parts = [
            h("div", { class: "seen-what" }, h("div", {}, this.name, this.title), beside),
            h("div", { class: "seen-asks", role: "group", "aria-label": say.asksPond }, ...this.asks),
            this.said,
            h("div", { class: "seen-answer" }, h("div", { class: "seen-tabs", role: "group", "aria-label": say.answer }, ...this.tabs), this.text, this.under),
        ];
        this.tell();
        this.write();
    }
    /** Asks pond: about another function, another question, or both. */
    ask({ command = this.command, id = this.id } = {}) {
        Object.assign(this, { command, id, asked: true });
        this.said.classList.remove("waits");
        this.tell();
        this.write(this.scene.show({ command, id, results: this.body.all }));
    }
    /** The view is there again: the same answer, without a new stone. The first time, the stone falls. */
    comes() {
        if (!this.asked) { this.ask(); return; }
        this.scene.show({ command: this.command, id: this.id, results: this.body.all, falls: false, moves: false });
    }
    /** Which one, which question, and the answer in one sentence. */
    tell() {
        const { say, command, id, pond, titles } = this, node = pond.nodes.get(id), { name, file, lines } = node, body = this.body = pond[command](id), own = code(name);
        if (this.picker) this.picker.value = id; else this.name.replaceChildren(name);
        this.under?.replaceChildren(this.foot(pond.json(command, body)));
        this.title.replaceChildren(titles[name] ?? (lines ? fill(count(say.lines, lines), { folder: file.includes("/") ? file.slice(0, file.lastIndexOf("/")) : say.root, n: lines.toLocaleString(document.documentElement.lang) }).join("") : file));
        this.asks.forEach((button, i) => button.setAttribute("aria-pressed", String(ASKS[i] === command)));
        const n = String(body.total), said = [];
        if (command === "impact") {
            said.push(...fill(count(say.saidImpact, body.total), { name: own, n, of: String(pond.files), file: code(body.files[0] ?? ""), files: count(say.saidFiles, body.files.length).replace("[n]", body.files.length) }));
            const tests = body.tests.flatMap((one) => one.tests);
            if (tests.length > 0) said.push(" ", ...fill(count(say.saidTests, tests.length), { tests: joined(tests.map(code), say.and) }));
        } else if (command === "uses") said.push(...fill(count(say.saidUses, body.total), { name: own, n }));
        else {
            const hosts = body.results.filter((one) => one.edge === "host").map((one) => code(one.symbol.name.split(".").at(-1))), others = body.total - hosts.length;
            said.push(...fill(count(say.saidCalls, others), { name: own, n: String(others) }), ...(hosts.length > 0 ? [" ", ...fill(say.saidHost, { host: joined(hosts, say.and) })] : []));
        }
        this.said.replaceChildren(...said);
    }
    /** The answer as pond gives it. With `shown`, its lines come when the rings do. */
    write(shown = null) {
        const { command, id, body, pond, reads } = this, node = pond.nodes.get(id), asked = node.kind === "file" ? node.file : node.name, at = (one) => (shown ? { "--at": `${Math.round(shown.at.get(one) ?? shown.last)}ms` } : {});
        this.tabs.forEach((button, i) => button.setAttribute("aria-pressed", String(["terminal", "agent"][i] === reads)));
        this.text.classList.toggle("moves", shown !== null);
        const line = (deep, of, ...parts) => h("div", { class: "seen-line", style: { "--deep": deep, ...at(of) } }, ...parts);
        this.text.replaceChildren(...(reads === "terminal"
            ? [h("div", { class: "seen-typed" }, h("b", {}, "$ "), `pond ${command} ${asked}`), ...textOf(command, body).map(({ text, id: of, step }) => { const deep = /^ */.exec(text)[0].length; return line(deep, of ?? (step === 0 ? id : ""), text.slice(deep)); })]
            : [h("div", { class: "seen-typed" }, h("b", {}, `pond_${command}`), ` ${JSON.stringify({ symbol: asked })}`), ...jsonText(pond.json(command, body), (of) => at(of ?? id))]));
        this.text.scrollTop = 0;
    }
}

/** What an agent receives, one result to a line. `more(id)` answers the style of the line that speaks of it. */
export const jsonText = (json, more = () => ({})) => jsonLines(json).map(({ deep, of, text }) => h("div", { class: "seen-line json", style: { "--deep": deep, ...more(of) } }, ...softKeys(text)));
/** A line of JSON: its keys in a softer ink, and it may only be cut after a comma. */
const softKeys = (text) => text.split(/("\w+":)/).flatMap((part, i) => (i % 2 ? h("i", {}, part) : part.split(/(?<=,)/).flatMap((one) => (one.endsWith(",") ? [one, h("wbr")] : one))));
/** The JSON of an answer, one result to a line, so that it can be read. */
function jsonLines(json) {
    const { results, ...rest } = json, all = JSON.stringify(rest), cut = all.search(/,"total":/), head = all.slice(0, cut), foot = all.slice(cut);
    if (results.length === 0) return [{ deep: 0, text: `${head},"results":[]${foot}` }];
    return [{ deep: 0, text: `${head},"results":[` }, ...results.map((one, i) => ({ deep: 1, of: one.symbol.id, text: JSON.stringify(one) + (i < results.length - 1 ? "," : "") })), { deep: 0, text: `]${foot}` }];
}
