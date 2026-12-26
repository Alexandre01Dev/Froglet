// The programs of the check, and how each is laid out in a folder of its own before it is built.
//
// Those of this folder (programs/, pages/), and those that the repository's tests already hold: page_values (the machine's
// members), web_values, the programs of parity/, the page scripts of Tests/Froglet.Js.Tests/Web/dom, and the example pages.
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url)), WEIGHT = path.dirname(HERE), REPO = path.resolve(WEIGHT, "../../..");
const VALUES = path.join(REPO, "Tools/FrogCliSelfHost/tests/page_values"), WEB_VALUES = path.join(REPO, "Tools/FletSelfHost/tests/web_values");
const PARITY = path.join(REPO, "Tools/FrogCliSelfHost/tests/parity/programs"), DOM = path.join(REPO, "Tests/Froglet.Js.Tests/Web/dom");
const programs = (folder) => (existsSync(folder) ? readdirSync(folder).filter((f) => f.endsWith(".flet")).sort() : []);
const folders = (folder) => (existsSync(folder) ? readdirSync(folder, { withFileTypes: true }).filter((e) => e.isDirectory()).map((e) => e.name).sort() : []);

// Every library a page may name asks for its capability in the project's manifest.
const MANIFEST = "project check {\n    include std\n    capability system \"the check asks for what a page does not have\"\n    capability process \"the same\"\n}\n";

const stepsOf = (program) => { const steps = program.replace(/\.flet$/, ".steps.json"); return existsSync(steps) ? steps : undefined; };

/** {name, files: the file or the folder it comes from, input: what is built of it, steps: what is done to the page, refused: the build must fail}. */
export const CASES = [
    ...programs(path.join(HERE, "programs")).map((f) => ({ name: f.slice(0, -5), files: path.join(HERE, "programs", f), input: f, steps: stepsOf(path.join(HERE, "programs", f)), refused: f === "refused.flet" })),
    ...folders(path.join(HERE, "pages")).map((name) => ({ name: `page-${name}`, files: path.join(HERE, "pages", name), input: existsSync(path.join(HERE, "pages", name, "index.html")) ? "" : "app.fletx", steps: path.join(HERE, "pages", name, "steps.json") })),
    ...programs(VALUES).map((f) => ({ name: `values-${f.slice(0, -5)}`, files: path.join(VALUES, f), input: f })),
    ...programs(WEB_VALUES).map((f) => ({ name: `web-${f.slice(0, -5)}`, files: path.join(WEB_VALUES, f), input: f })),
    ...folders(PARITY).map((name) => ({ name: `parity-${name}`, files: path.join(PARITY, name), input: programs(path.join(PARITY, name))[0] })),
    ...folders(DOM).map((name) => ({ name: `dom-${name}`, files: path.join(DOM, name), input: "", steps: path.join(DOM, name, "steps.json") })),
    { name: "app-counter", files: path.join(WEIGHT, "counter"), input: "app.fletx", steps: path.join(WEIGHT, "counter/checks.json") },
    { name: "app-filter", files: path.join(WEIGHT, "filter"), input: "app.fletx", steps: path.join(WEIGHT, "filter/checks.json") },
    { name: "app-rows", files: path.join(WEIGHT, "speed/rows"), input: "app.fletx", steps: path.join(HERE, "steps/rows.json") },
    { name: "app-shared-store", files: path.join(WEIGHT, "../fletx/shared-store"), input: "app.fletx", steps: path.join(HERE, "steps/shared-store.json") },
    { name: "app-include-html", files: path.join(WEIGHT, "../web_one_runtime"), input: "main.flet", steps: path.join(HERE, "steps/include-html.json") },
];

export function layOut(c, folder) {
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder, { recursive: true });
    if (c.files.endsWith(".flet")) {
        cpSync(c.files, path.join(folder, c.input));
        writeFileSync(path.join(folder, "project.pad"), MANIFEST);
        return;
    }
    cpSync(c.files, folder, { recursive: true });
    // A page script of the DOM tests: its page is named page.html there, and most do not name their script.
    const page = path.join(folder, "page.html");
    if (existsSync(page)) {
        let html = readFileSync(page, "utf8");
        if (!html.includes("application/froglet")) html = html.replace("</body>", "<script type=\"application/froglet\" src=\"logic.flet\"></script></body>");
        writeFileSync(path.join(folder, "index.html"), html);
        rmSync(page);
    }
}
