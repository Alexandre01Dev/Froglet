// The whole page, in one language: the blocks of code, the texts of the interface, the frame and the links put around the
// text that draw.mjs kept. It is quick, and done again whenever something around the text has changed: this is what makes a
// page change when only the frame or another page did.
import path from "node:path";
import { Element, Text, parse, serialize } from "./document.mjs";
import { hold } from "./french.mjs";

/**
 * The whole page as its reader gets it, without the <head>: { html, links, planned, problems }. links are the sections it
 * leads to, which the build checks once every page is drawn. planned are the pages its text names that are not written
 * yet. pages is the site in the language of the page. block(figure) gives the HTML of a block of code, live(id) that of a
 * program one can use and the address of its script, frame is the program of shell/frame.fletx. root is where the site
 * starts on its host, "/", for a page that is served at another address than its own (the error page): its links then
 * start there too. translatedIn(code) says whether the page has words in a language.
 */
export async function finish(id, { html, facts }, { pages, frame, block, live, translatedIn, root = "" }) {
    const problems = [];
    const { locales, language } = pages;
    const words = pages.wordsOf(id);
    const content = parse(html).firstElementChild;
    for (const place of content.querySelectorAll("[data-fill]")) place.replaceWith(...(await frame.call(place.getAttribute("data-fill"))).childNodes);
    // Keep the chapter link in place. The disclosure below it shares the page's actual section IDs.
    if (facts.lessons) {
        for (const link of content.querySelectorAll('[data-ui="tocList"] a')) {
            const target = link.getAttribute("href");
            const lessons = facts.lessons[target.replace(/^page:/, "")];
            if (!lessons?.length) continue;
            const more = new Element(null, "details");
            const summary = new Element(null, "summary");
            summary.textContent = locales.text(words, "cover.contents") + " (" + lessons.length + ")";
            const list = new Element(null, "ol");
            for (const lesson of lessons) {
                const item = new Element(null, "li");
                const anchor = new Element(null, "a");
                anchor.setAttribute("href", target + "#" + lesson.id);
                anchor.textContent = lesson.title;
                item.append(anchor);
                list.append(item);
            }
            more.append(summary, list);
            link.after(more);
        }
    }
    for (const figure of content.querySelectorAll("figure[data-example], figure[data-code]")) {
        const drawn = await block(figure);
        if (drawn) figure.replaceWith(parse(drawn));
    }
    // The texts of the interface that are in the text itself speak its language.
    const say = (element, mark) => {
        try {
            return locales.say(words, element.getAttribute(mark), { name: element.getAttribute("data-name") ?? "" });
        } catch (error) {
            problems.push(error.message);
            return "";
        }
    };
    for (const place of content.querySelectorAll("[data-words]")) place.replaceWith(new Text(null, say(place, "data-words")));
    for (const element of content.querySelectorAll("[data-label]")) {
        element.setAttribute("aria-label", say(element, "data-label"));
        for (const mark of ["data-label", "data-name"]) element.removeAttribute(mark);
    }
    // On a phone a table of three columns or more is read as cards, a row at a time (web/site.css): each cell then says its column.
    for (const table of content.querySelectorAll("table")) {
        const rows = table.querySelectorAll("tr"), names = rows[0]?.children.map((cell) => (cell.nodeName === "TH" ? cell.textContent.trim() : null)) ?? [];
        if (names.length < 3 || names.includes(null) || rows.some((row) => row.children.length !== names.length)) continue;
        table.setAttribute("data-cards", "");
        for (const row of rows.slice(1)) row.children.forEach((cell, at) => { if (at > 0 && names[at]) cell.setAttribute("data-column", names[at]); });
    }
    // A short name such as --check stays on one line: a browser may cut a line after any hyphen.
    for (const code of content.querySelectorAll("code")) if (code.textContent.length <= 22 && code.textContent.includes("-") && code.parentElement?.nodeName !== "PRE") code.setAttribute("data-whole", "");
    for (const place of content.querySelectorAll("[data-live]")) {
        const program = await live(place.getAttribute("data-live"));
        if (!program) continue;
        place.append(parse(program.html));
        place.setAttribute("data-live", program.script);
    }
    if (words !== language) {
        content.setAttribute("lang", words);
        content.setAttribute("dir", locales.direction(words));
    }

    const text = new Set([content, ...content.elements()]);
    const slot = new Element(null, "div");
    const whole = await frame.call("drawFrame", JSON.stringify(pages.pageData(id, facts, translatedIn)), slot);
    slot.replaceWith(...(facts.cover && !facts.home && words === language ? [...content.childNodes] : [content]));

    const links = [];
    const planned = new Set();
    const folder = path.posix.dirname(id);
    const place = (target) => (root ? `${root}${language}/${target}.html` : `${path.posix.relative(folder, target)}.html`);
    /** The way to a page or a code of the site, "" when the page is only planned, null when it is no address of ours. */
    const way = (address, element) => {
        const [, kind, name, anchor] = /^(page|diag|lang):([^#]*)(#.*)?$/.exec(address) ?? [];
        if (!kind) return null;
        // The same page in another language; without a name, in the one it was written in.
        if (kind === "lang") return `${root || "../".repeat(id.split("/").length)}${name || locales.source}/${id}.html`;
        const target = kind === "diag" ? pages.codes.get(name) : name;
        if (kind === "diag" && !target) problems.push(`<Diag code="${name}"/>: the diagnostics index does not have this code`);
        else if (pages.dropped.has(target)) problems.push(`it links to ${target}, a page that was dropped: ${pages.dropped.get(target)} is in its place (coverage/redirects.tsv)`);
        else if (!pages.byId.has(target)) problems.push(`it links to ${target}, which is not a page of the site (coverage/pages.tsv)`);
        else if (pages.written(target)) {
            const section = kind === "diag" ? `#${name}` : anchor ?? "";
            if (section) links.push({ to: target, section: section.slice(1) });
            return (target === id && section) || place(target) + section;
        }
        else if (text.has(element)) planned.add(target);
        return "";
    };
    for (const element of [whole, ...whole.elements()]) {
        // What the runtime puts beside an {if} or a {for}, to find its place again when a value changes: nothing does here.
        if (element.localName === "template" && element.attributes.size === 0 && element.content.childNodes.length === 0) {
            element.remove();
            continue;
        }
        for (const mark of ["data-fx", "data-key"]) element.removeAttribute(mark);
        const address = element.getAttribute("href");
        if (address === null || element.namespaceURI) continue;
        // The local preview serves both projects at the same origin. Keep
        // the canonical LilyFrame address when exporting the standalone site.
        if (process.env.LILYFRAME_PREVIEW === "local" && /^https:\/\/lilyframe\.dev\/(en|fr)\/enterprise\.html$/.test(address)) {
            element.setAttribute("href", "/lilyframe/site/" + address.slice("https://lilyframe.dev/".length));
            continue;
        }
        const to = way(address, element);
        if (to) element.setAttribute("href", to);
        else if (to === "") unlink(element);
        // "Skip to the text" leads to the frame's own <main id="text">.
        else if (address === "#text" && !text.has(element)) continue;
        else if (address.startsWith("#")) links.push({ to: id, section: address.slice(1) });
        else if (!/^(https?|mailto):/.test(address)) problems.push(`it links to ${address}: write the page's id, <Xref page="…"> or href("…")`);
    }
    hold(whole, language);
    return { html: serialize(whole, true), links, planned: [...planned], problems };
}

/** A link to a page that is not written: its words stay, and its box when it has a class. */
function unlink(element) {
    const plain = new Element(element.ownerDocument, "span");
    if (element.className) plain.className = element.className;
    plain.setAttribute("data-planned", "");
    plain.append(...element.childNodes);
    element.replaceWith(...(element.className ? [plain] : [...plain.childNodes]));
}
