// A page as Markdown, beside its HTML: the same text without the menus, for whoever reads the site with a program. A link
// leads to the Markdown of the other page.
import path from "node:path";
import { languageOf } from "./code-language.mjs";
import { Element, Text, parse } from "./document.mjs";

/** A fence longer than any run of ` in the code. */
const fence = (code) => "`".repeat(Math.max(3, ...[...code.matchAll(/`+/g)].map(([run]) => run.length + 1)));
/** ending is that of a file of this language. */
const block = (code, ending) => {
    const mark = fence(code);
    const name = { flet: "froglet", fletx: "froglet", txt: "text" }[ending] ?? ending;
    return `${mark}${name}\n${code.replace(/\n+$/, "")}\n${mark}`;
};

/**
 * drawn is { html, facts }; pages, the site in the language of its words; example(id), the files and the output of an
 * example; address, that of the page. It gives the Markdown of the page.
 */
export function markdown(id, { html, facts }, { pages, example, address }) {
    const { locales } = pages;
    const words = pages.wordsOf(id);
    const folder = path.posix.dirname(id);
    const say = (element, mark) => locales.say(words, element.getAttribute(mark), { name: element.getAttribute("data-name") ?? "" });

    const link = (href) => {
        const [, kind, name, anchor] = /^(page|diag):([^#]*)(#.*)?$/.exec(href) ?? [];
        if (!kind) return href;
        const target = kind === "diag" ? pages.codes.get(name) : name;
        if (!target || !pages.written(target)) return "";
        const section = kind === "diag" ? `#${name}` : anchor ?? "";
        return (target === id && section) || `${path.posix.relative(folder, target)}.md${section}`;
    };
    /** Running text. In a table, a | is written \|. */
    const inline = (node) => {
        if (node instanceof Text) return node.data.replace(/\s+/g, " ").replace(/([\\*_`[\]<>])/g, "\\$1");
        if (!(node instanceof Element)) return "";
        if (node.hasAttribute("data-words")) return say(node, "data-words");
        const inside = node.childNodes.map(inline).join("");
        switch (node.localName) {
            case "code": case "kbd": {
                const code = node.textContent.replace(/\s+/g, " ");
                const mark = code.includes("`") ? "``" : "`";
                return mark + (mark === "``" ? ` ${code} ` : code) + mark;
            }
            case "strong": case "b": return inside.trim() ? `**${inside.trim()}**${/\s$/.test(inside) ? " " : ""}` : "";
            case "em": case "i": return inside.trim() ? `*${inside.trim()}*` : "";
            case "br": return "  \n";
            case "a": {
                const to = link(node.getAttribute("href") ?? "");
                return to ? `[${inside}](${to})` : inside;
            }
            default: return inside;
        }
    };
    const indent = (text, by) => text.split("\n").map((line, at) => (at === 0 || !line ? line : by + line)).join("\n");
    const isBlock = (node) => node instanceof Element && /^(address|article|aside|blockquote|dd|details|summary|div|dl|dt|figure|h[1-6]|ol|p|pre|section|table|ul)$/.test(node.localName);
    /** The blocks of an element, one under the other. */
    const blocks = (node) => {
        const out = [];
        let run = "";
        const flush = () => {
            if (run.trim()) out.push(run.trim().replace(/ {2,}(?!\n)/g, " "));
            run = "";
        };
        for (const child of node.childNodes) {
            if (!isBlock(child)) {
                run += inline(child);
                continue;
            }
            flush();
            const text = one(child);
            if (text) out.push(text);
        }
        flush();
        return out.join("\n\n");
    };
    const list = (node) => node.children.map((item, at) => {
        const mark = node.localName === "ol" ? `${at + 1}. ` : "- ";
        return mark + indent(blocks(item), " ".repeat(mark.length));
    }).join("\n");
    const table = (node) => {
        const rows = node.querySelectorAll("tr").map((row) => row.children.map((cell) => blocks(cell).replace(/\s*\n\s*/g, " ").replace(/\|/g, "\\|")));
        if (rows.length === 0) return "";
        const width = Math.max(...rows.map((row) => row.length));
        const cells = (row) => `| ${Array.from({ length: width }, (_, at) => row[at] ?? "").join(" | ")} |`;
        return [cells(rows[0]), `|${" --- |".repeat(width)}`, ...rows.slice(1).map(cells)].join("\n");
    };
    /** A program with what it prints, or code that is only shown. */
    const code = (figure) => {
        const shown = figure.getAttribute("data-code");
        if (shown !== null) return block(shown, languageOf(shown));
        const { files = [], expected = "" } = example(figure.getAttribute("data-example"));
        const parts = files.map((file) => (files.length > 1 ? `\`${file.name}\`\n\n` : "") + block(file.text, path.extname(file.name).slice(1)));
        if (expected.trim()) parts.push(`${locales.say(words, "markdown.output")}\n\n${block(expected, "txt")}`);
        return parts.join("\n\n");
    };
    const one = (node) => {
        const label = node.hasAttribute("data-label") ? say(node, "data-label") : "";
        if (/^h[1-6]$/.test(node.localName)) {
            const anchor = id.startsWith("book/") && node.id ? `<a id="${node.id}"></a>\n\n` : "";
            return anchor + `${"#".repeat(Number(node.localName[1]))} ${node.childNodes.map(inline).join("").trim()}`;
        }
        switch (node.localName) {
            case "summary": return `**${blocks(node)}**`;
            case "figure": return code(node);
            case "ul": case "ol": return list(node);
            case "table": return table(node);
            case "pre": return block(node.textContent, "");
            case "aside": case "blockquote": {
                const inside = blocks(node);
                return (label && !inside.startsWith(label) ? `**${label}**\n\n${inside}` : inside).split("\n").map((line) => (line ? `> ${line}` : ">")).join("\n");
            }
            default: return node.hasAttribute("data-fill") || node.hasAttribute("data-live") ? "" : blocks(node);
        }
    };
    const content = parse(html).firstElementChild;
    let body = one(content);
    if (id === "book/index" && facts?.lessons) {
        for (const [chapter, lessons] of Object.entries(facts.lessons)) {
            const to = path.posix.relative(folder, chapter) + ".md";
            body += `\n\n### [${pages.title(chapter, words)}](${to})`;
            for (const lesson of lessons) body += `\n- [${lesson.title}](${to}#${lesson.id})`;
        }
    }
    return `# ${pages.title(id, words)}\n\n${address}\n\n${body}\n`;
}
