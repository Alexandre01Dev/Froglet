// Lengths under each other, to one scale: what somebody read, and the whole project. In bytes, counted in the texts themselves.
import { h } from "../dom.js";

const letters = new TextEncoder();
export const sizeOf = (text) => letters.encode(text).length;
const sum = (parts) => parts.reduce((all, { bytes }) => all + bytes, 0);

/** `rows` are { says, parts: [{ bytes, name }] }; `unit` is "[n] bytes". */
export function lengths(rows, unit) {
    const most = Math.max(...rows.map(({ parts }) => sum(parts)));
    return h("dl", { class: "lengths" }, ...rows.map(({ says, parts }) => {
        const all = sum(parts);
        return h("div", {}, h("dt", {}, says), h("dd", {}, unit.replace("[n]", all.toLocaleString(document.documentElement.lang))),
            h("dd", { class: "length", "aria-hidden": "true", style: { width: `${all / most * 100}%` } }, ...parts.map(({ bytes, name }) => h("i", { "data-part": name, style: { "flex-grow": bytes } }))));
    }));
}
