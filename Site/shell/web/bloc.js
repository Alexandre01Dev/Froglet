// The blocks of code of a page. A block is drawn in the HTML (shell/bloc.fletx): it is read, selected and copied without a
// script. Here its tabs change the file one reads; a click on its code, or Enter, makes the text one that can be changed, in
// its place; and each change is compiled and run in the page, by the compiler and the runtime of Froglet itself. What each
// of them needs comes the first time a reader asks for it. Nobody downloads a compiler for a page they only read.
{
    // Where things are: page.html writes them on this script. froglet/ and ribbit/ are folders whose name changes with what
    // they hold; painter is the program of bloc.fletx, codes the page of each error code.
    const { froglet, ribbit, home, painter, codes, root } = document.currentScript.dataset;
    const words = document.querySelector("[data-code-words]")?.dataset ?? {};
    const place = (address) => new URL(address, document.baseURI).href;
    /** What a function brings is brought once, and asked for again when it could not be. */
    const once = (bring) => {
        let brought = null;
        return () => (brought ??= bring().catch((problem) => { brought = null; throw problem; }));
    };
    const compiler = once(async () => { const page = await import(place(froglet + "froglet-page.js")); await page.charge(); return page; });
    const line = once(async () => { const frog = await import(place(froglet + "frog-cli.js")); await frog.charge(); return frog; });
    const desk = once(() => import(place(ribbit + "ribbit-ide.js")));
    const drawing = once(() => import(place(ribbit + "maker.js")));
    const colours = once(() => import(place(painter)));
    // A site built without Ribbit (tools/build.mjs --desk) has nothing to open.
    if (!ribbit) for (const button of document.querySelectorAll('[data-do="ribbit"]')) button.hidden = true;
    const choices = once(() => import(place(home + "completion.js")));
    const pages = once(async () => (await fetch(place(codes))).json());

    /** The frog of each exercise: it comes when it is about to be seen. */
    const frogs = new WeakMap();
    const nearby = new IntersectionObserver((places) => {
        for (const { target, isIntersecting } of places) {
            if (!isIntersecting) continue;
            nearby.unobserve(target);
            import(place(home + "student.js")).then(({ eleve }) => {
                const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
                target.append(svg);
                frogs.set(target.closest("[data-exercise]"), eleve(svg));
            }).catch(() => {});
        }
    }, { rootMargin: "300px" });
    if (home) for (const one of document.querySelectorAll("[data-exercise-frog]")) nearby.observe(one);

    /** The frog that plays what an example prints (<Dance>): it comes like the one of an exercise. */
    const scenes = new WeakMap();
    const stages = new IntersectionObserver((places) => {
        for (const { target, isIntersecting } of places) {
            if (!isIntersecting) continue;
            stages.unobserve(target);
            const stage = target.closest("[data-scene]");
            import(place(home + "scenes.js")).then((all) => scenes.set(stage, all[stage.dataset.scene](target))).catch(() => {});
        }
    }, { rootMargin: "300px" });
    if (home) for (const one of document.querySelectorAll("[data-scene-place]")) stages.observe(one);

    const blocks = new WeakMap();
    const of = (figure) => { if (!blocks.has(figure)) blocks.set(figure, new Block(figure)); return blocks.get(figure); };
    let latest = null; // the block that compiled last: the compiler answers one request at a time

    class Block {
        constructor(figure) {
            this.figure = figure;
            this.way = figure.dataset.way ?? "";
            this.files = [...figure.querySelectorAll("pre[data-file]")].map((pre) => ({ name: pre.dataset.file, pre, pane: pre.parentElement.parentElement, code: pre.querySelector("code") ?? pre, first: pre.textContent.replace(/\n$/, ""), text: pre.textContent.replace(/\n$/, ""), area: null }));
            this.says = figure.querySelector("[data-says]");
            this.output = figure.querySelector("pre[data-expected]");
            this.first = { says: this.says?.innerHTML, output: this.output?.textContent, shown: Boolean(this.output) };
            this.running = null;
            this.turn = 0;
        }
        button(what) { return this.figure.querySelector(`[data-do="${what}"]`); }
        texts() { return Object.fromEntries(this.files.map(({ name, text }) => [name, text])); }
        get changed() { return this.files.some(({ first, text }) => first !== text); }
        get shown() { return this.files.find(({ pane }) => !pane.hidden) ?? this.files[0]; }

        /** The file of a tab: the tab takes the look of the one that was chosen, and gives it its own. */
        show(name) {
            const tabs = [...this.figure.querySelectorAll('[data-do="show"]')], tab = tabs[this.files.findIndex((file) => file.name === name)];
            const chosen = tabs[this.files.indexOf(this.shown)];
            if (!tab || tab === chosen) return;
            [tab.className, chosen.className] = [chosen.className, tab.className];
            this.files.forEach((file, at) => {
                tabs[at].setAttribute("aria-selected", String(file.name === name));
                file.pane.hidden = file.name !== name;
            });
            this.underline();
        }

        // ---- Changing the text

        /**
         * Puts a field under the code of a file, on the same lines: what one types is under the caret, in its colours. The
         * field is there as soon as a pointer comes over the code, so that a drag, a double click or Shift with a click
         * select in it as in any field; the colours are over it and let the pointer through.
         */
        prepare(file) {
            if (!file.area) {
                const box = document.createElement("div"), area = (file.area = document.createElement("textarea"));
                box.style.cssText = "position:relative;width:max-content;min-width:100%";
                Object.assign(area, { value: file.text, spellcheck: false, autocapitalize: "off", autocomplete: "off" });
                area.setAttribute("autocorrect", "off");
                area.setAttribute("aria-label", (words.change ?? "").replace("{name}", file.name));
                file.pre.replaceWith(box);
                file.pre.removeAttribute("tabindex");
                file.pre.setAttribute("aria-hidden", "true");
                box.append(file.pre, area);
                area.addEventListener("input", () => this.typed(file, area.value));
                area.addEventListener("keydown", (event) => this.key(event, area));
                area.addEventListener("focus", () => { colours().catch(() => {}); this.propose(file); }, { once: true });
            }
        }
        /** The list of what can be written at the caret (home/completion.js). */
        async propose(file) {
            if (!home || file.list || !/\.(flet|fletx)$/.test(file.name)) return;
            file.list = {};
            const { suggestions } = await choices().catch(() => ({}));
            file.list = suggestions?.(file.area, {
                words,
                ask: async (what, offset) => (await compiler()).ask(what, this.texts(), file.name, offset),
                place: (offset) => part(file.code, Math.max(0, Math.min(offset, file.text.length - 1)), Math.max(1, Math.min(offset + 1, file.text.length)))?.getClientRects()[0] ?? file.area.getBoundingClientRect(),
            });
        }
        edit(file, at) {
            this.prepare(file);
            file.area.focus({ preventScroll: true });
            if (at !== undefined) file.area.setSelectionRange(at, at);
        }
        key(event, area) {
            const type = (text) => { event.preventDefault(); document.execCommand("insertText", false, text); };
            if (event.isComposing) return;
            if (event.key === "Tab" && !event.shiftKey && !event.ctrlKey && !event.metaKey && !event.altKey) type("    ");
            else if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) { event.preventDefault(); this.run(); }
            else if (event.key === "Enter" && !event.shiftKey) {
                const before = area.value.slice(0, area.selectionStart).split("\n").pop();
                type("\n" + /^\s*/.exec(before)[0] + (/[{([]\s*$/.test(before) ? "    " : ""));
            } else if (event.key === "}" && /^\s{4,}$/.test(area.value.slice(0, area.selectionStart).split("\n").pop()) && area.selectionStart === area.selectionEnd) {
                area.setSelectionRange(area.selectionStart - 4, area.selectionStart);
                type("}");
            // Escape gives the Tab key back to the page.
            } else if (event.key === "Escape") { event.preventDefault(); (this.button("run") ?? this.figure).focus(); }
        }
        typed(file, text) {
            file.text = text;
            this.paint(file);
            this.underline([]);
            this.button("reset").hidden = !this.changed;
            clearTimeout(this.soon);
            this.soon = setTimeout(() => this.run(true), 200);
        }
        /** The new text in its colours. Until the program that knows them is there, the text without them. */
        paint(file) {
            const lines = file.text.split("\n").length;
            file.pane.firstElementChild.textContent = Array.from({ length: lines }, (_, at) => at + 1).join("\n");
            const show = (program) => {
                if (program) program.call("colour", file.code, file.text, file.name);
                else file.code.textContent = file.text;
                // A last line that is empty has its height too.
                if (file.text.endsWith("\n")) file.code.append("\u200b");
            };
            show(this.painter);
            if (!this.painter) colours().then((program) => { this.painter = program; show(program); }).catch(() => {});
        }
        /** Another text for the whole block, as the reader's own. */
        put(texts) {
            for (const file of this.files) if (texts[file.name] !== undefined && texts[file.name] !== file.text) {
                file.text = texts[file.name];
                if (file.area) file.area.value = file.text;
                this.paint(file);
            }
            this.underline([]);
            this.button("reset").hidden = !this.changed;
        }

        // ---- The program as nodes (<Nodes>, <Dance>)

        /** Puts "Code" and "Nodes" in the bar of the block. */
        views() {
            const box = Object.assign(document.createElement("span"), { className: "views" }), board = Object.assign(document.createElement("div"), { className: "nodes", hidden: true });
            const [code, nodes] = ["code", "nodes"].map((name) => { const button = Object.assign(document.createElement("button"), { type: "button", textContent: words[name] ?? name }); box.append(button); return button; });
            this.figure.querySelector('[data-do="show"]').parentElement.after(box);
            this.shown.pane.after(board);
            const draw = async () => {
                const { dessine } = await import(place(home + "nodes.js"));
                dessine(board, this.shown.text, {
                    dit: words, survole: (step) => scenes.get(this.figure.closest("[data-scene]"))?.([step]),
                    ecrit: (text) => { this.put({ [this.shown.name]: text }); draw(); this.run(true); },
                });
            };
            const show = (graph) => {
                code.setAttribute("aria-pressed", String(!graph));
                nodes.setAttribute("aria-pressed", String(graph));
                board.hidden = !graph;
                this.files[0].pane.hidden = graph;
                if (graph) draw(); else this.underline();
            };
            code.addEventListener("click", () => show(false));
            nodes.addEventListener("click", () => show(true));
            code.setAttribute("aria-pressed", "true");
            nodes.setAttribute("aria-pressed", "false");
        }

        // ---- What frog says

        /** Marks the places of the problems in the file one sees; without a list, those of last time. */
        underline(problems = this.problems ?? []) {
            this.problems = problems;
            for (const mark of this.figure.querySelectorAll(".wrong")) mark.remove();
            const file = this.shown, inside = file.pre.parentElement, corner = inside.getBoundingClientRect();
            const lines = file.text.split("\n");
            for (const { file: name, line, column, length } of problems.slice(0, 6)) {
                if (name !== file.name || !lines[line - 1]) continue;
                const start = lines.slice(0, line - 1).reduce((sum, one) => sum + one.length + 1, 0) + column - 1;
                const end = Math.min(start + Math.max(1, length || 1), start - column + 1 + lines[line - 1].length);
                const range = part(file.code, Math.min(start, end - 1), end);
                for (const { left, bottom, width } of range?.getClientRects() ?? []) {
                    const mark = document.createElement("i");
                    mark.className = "wrong";
                    mark.style.cssText = `left:${left - corner.left + inside.scrollLeft}px;top:${bottom - corner.top - 3}px;width:${Math.max(6, width)}px`;
                    inside.append(mark);
                }
            }
        }
        async say(problems) {
            this.underline(problems);
            const repair = this.button("repair"), known = problems.length > 0 ? await pages().catch(() => ({})) : {};
            this.says.replaceChildren(...problems.slice(0, 3).map(({ file, line, code, message }) => {
                const text = Object.assign(document.createElement("p"), { className: "wrong-says" }), where = document.createElement("b"), name = document.createElement(known[code] ? "a" : "span");
                where.textContent = (words.line ?? "").replace("{line}", line) + (this.files.length > 1 ? `, ${file}` : "");
                name.textContent = code;
                if (known[code]) name.href = `${root}${document.documentElement.lang}/${known[code]}.html#${code}`;
                text.append(where, " ", message, " ", name);
                return text;
            }));
            repair.hidden = typeof problems[0]?.write !== "string";
            repair.onclick = () => {
                const [{ file, line, write }] = problems, texts = this.texts(), lines = texts[file].split("\n");
                lines[line - 1] = write.includes("\n") ? write : /^\s*/.exec(lines[line - 1])[0] + write.trim();
                this.put({ [file]: lines.join("\n") });
                this.run();
            };
        }
        /** What the program prints, or a word about it. quiet: it is a word of the page, not of the program. */
        print(text, quiet = false) {
            if (!this.output) {
                this.output = Object.assign(document.createElement("pre"), { tabIndex: 0 });
                this.output.className = document.querySelector("pre[data-expected]")?.className ?? "moss-blocOutput";
                this.says.after(this.output);
            }
            this.output.hidden = text === "";
            this.output.textContent = text;
            this.output.style.color = quiet ? "#9D9DA3" : "";
        }

        // ---- Running

        async run(typing = false) {
            const turn = ++this.turn, mine = () => turn === this.turn;
            clearTimeout(this.soon);
            latest = this;
            this.figure.setAttribute("aria-busy", "true");
            const slow = setTimeout(() => { if (mine() && !typing) this.print(words.loading ?? "", true); }, 350);
            try {
                if (this.way === "frog") await this.byFrog(mine);
                else await this.byPage(mine);
            } catch (problem) {
                console.error("The compiler could not be loaded.", problem);
                if (mine()) this.print(words.failed ?? "", true);
            }
            clearTimeout(slow);
            if (mine()) this.figure.removeAttribute("aria-busy");
        }
        async byPage(mine) {
            const page = await compiler();
            let made;
            do {
                made = await page.compile(this.texts());
                // Another block asked at the same time: this one goes after it.
                if (made.cancelled) await new Promise((later) => setTimeout(later, 60));
            } while (made.cancelled && mine() && latest !== null);
            if (!mine()) return;
            const wrong = made.problems.filter(({ severity }) => severity !== "warning");
            this.running?.stop();
            this.running = null;
            await this.say(wrong);
            if (!made.ok) {
                this.judge("look");
                return this.print("");
            }
            const printed = [], screen = made.module.screen ? this.screen() : document.createElement("div");
            if (!made.module.screen) this.figure.querySelector(".block-screen")?.remove();
            const tell = () => { if (mine() || this.running === program) this.print(printed.join("\n")); };
            const program = page.run(made.module, screen, {
                onPrint: (text) => { if (printed.length < 500) { printed.push(text); tell(); } },
                onProblem: (problem) => this.failed(problem, printed),
            });
            this.running = program;
            if (!program.ok) return this.failed(program.problems[0], printed);
            scenes.get(this.figure.closest("[data-scene]"))?.(printed);
            if (printed.length === 0) this.print(made.module.screen ? "" : words.nothing ?? "", true);
            await this.check(page, mine);
        }
        // ---- An exercise (<Exercise>, shell/site.fletx)

        /** Tries the reader's program with the lines that check it: it must then print the answer, last. */
        async check(page, mine) {
            const { check, answer } = this.figure.dataset;
            if (!check) return;
            if (!this.changed) return this.judge("wait");
            const [{ name, text }] = this.files, made = await page.compile({ ...this.texts(), [name]: `${text}\n${check}\n` });
            if (made.cancelled || !mine()) return;
            const said = [];
            if (made.ok) page.run(made.module, document.createElement("div"), { onPrint: (line) => said.push(line) }).stop?.();
            if (!made.ok) this.judge("notYet");
            else if (said.at(-1) === answer) this.judge("right");
            else this.judge("almost", said.at(-1) ?? "");
        }
        /** Says how far the exercise is, and the frog shows it. */
        judge(what, said = "") {
            const place = this.figure.closest("[data-exercise]");
            if (!place) return;
            const line = place.querySelector("[data-exercise-says]");
            line.textContent = (words[what] ?? "").replace("{said}", said);
            line.toggleAttribute("data-right", what === "right");
            frogs.get(place)?.est({ wait: "attend", look: "pense", notYet: "pense", almost: "faux", right: "juste" }[what]);
        }
        failed(problem, printed) {
            this.print(printed.join("\n"));
            this.say([problem]);
        }
        /** Where the screen of a program is shown: a page in the page. */
        screen() {
            let place = this.figure.querySelector(".block-screen");
            if (!place) {
                place = Object.assign(document.createElement("div"), { className: "block-screen" });
                this.says.after(place);
            }
            return place;
        }
        /** The command line itself, over a disk in memory: for what reads files, arguments or the environment. */
        async byFrog(mine) {
            const frog = await line(), cwd = "/site/" + (this.figure.dataset.example ?? "block");
            const files = Object.fromEntries(Object.entries(this.texts()).map(([name, text]) => [`${cwd}/${name}`, text]));
            const { out, code } = await frog.frog(["run", "main.flet"], { cwd, files, onWait: () => frog.send(null) });
            if (!mine()) return;
            const text = out.replaceAll(cwd + "/", "").trimEnd();
            const found = [...text.matchAll(/^error (\w+): (.*)\n +--> ([^:\n]+):(\d+):(\d+)/gm)].map(([, name, message, file, at, column]) => ({ file, line: Number(at), column: Number(column), length: 1, code: name, message }));
            await this.say(found);
            this.print(found.length > 0 ? "" : text || (code === 0 ? words.nothing : (words.ended ?? "").replace("{code}", code)), !text);
        }
        reset() {
            this.put(Object.fromEntries(this.files.map(({ name, first }) => [name, first])));
            this.turn++;
            this.running?.stop();
            this.running = null;
            this.figure.querySelector(".block-screen")?.remove();
            this.figure.removeAttribute("aria-busy");
            this.says.innerHTML = this.first.says;
            this.button("repair").hidden = true;
            this.judge("wait");
            if (this.first.shown) this.print(this.first.output);
            else if (this.output) this.print("");
        }
        /** The same files in Ribbit, over the page; what the reader changes there comes back here. */
        async open() {
            const [{ ouvre }, { maker }, page] = await Promise.all([desk(), drawing(), compiler()]);
            // What the program draws or prints is beside it, unless it reads files or arguments: that one has the terminal.
            const { compile, runner } = this.way === "frog" ? page : maker({ froglet: place(froglet), locale: document.documentElement.lang });
            await ouvre({
                files: this.texts(), actif: this.shown.name, depuis: this.figure, projet: (this.figure.dataset.example ?? "").split("/").pop(), langue: document.documentElement.lang,
                compile, runner, frog: line,
                onFerme: (texts) => { this.put(texts); if (this.changed) this.run(); },
            });
        }
    }

    /** The range of the characters from start to end in an element. */
    function part(element, start, end) {
        const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT), range = document.createRange();
        let at = 0, begun = false;
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            const next = at + node.data.length;
            if (!begun && start < next) { range.setStart(node, start - at); begun = true; }
            if (begun && end <= next) { range.setEnd(node, end - at); return range; }
            at = next;
        }
        return null;
    }
    /** How many characters of an element are before a point of the window. */
    function offsetAt(element, x, y) {
        const spot = document.caretPositionFromPoint?.(x, y) ?? document.caretRangeFromPoint?.(x, y);
        const node = spot?.offsetNode ?? spot?.startContainer, offset = spot?.offset ?? spot?.startOffset ?? 0;
        if (!node || !element.contains(node)) return undefined;
        const before = document.createRange();
        before.setStart(element, 0);
        before.setEnd(node, offset);
        return before.toString().length;
    }

    document.addEventListener("click", (event) => {
        const figure = event.target.closest?.("figure[data-drawn]");
        if (!figure) return;
        const button = event.target.closest("[data-do]");
        const action = button?.dataset.do;
        if (action === "show") of(figure).show(button.textContent);
        else if (action === "run") of(figure).run();
        else if (action === "reset") of(figure).reset();
        else if (action === "ribbit") { button.focus({ preventScroll: true }); of(figure).open().catch((problem) => console.error("Ribbit could not be loaded.", problem)); }
        // A click on the code changes it; the end of a selection does not.
        else if (!button && figure.dataset.way && getSelection().isCollapsed) {
            const pre = event.target.closest("pre[data-file]");
            if (!pre) return;
            const block = of(figure), file = block.files.find((one) => one.pre === pre);
            block.edit(file, offsetAt(file.code, event.clientX, event.clientY));
        }
    });
    document.addEventListener("keydown", (event) => {
        if (event.key !== "Enter" || !event.target.matches?.("figure[data-way] pre[data-file]")) return;
        event.preventDefault();
        const block = of(event.target.closest("figure"));
        if (event.ctrlKey || event.metaKey) block.run();
        else block.edit(block.files.find(({ pre }) => pre === event.target), 0);
    });
    // A pointer over the code: the field is put in its place before the button goes down. A finger scrolls first: its tap
    // is the click above.
    document.addEventListener("pointerover", (event) => {
        const pre = event.pointerType !== "touch" && event.buttons === 0 && event.target.closest?.("figure[data-way] pre[data-file]");
        if (!pre || pre.hasAttribute("aria-hidden") || !getSelection().isCollapsed) return;
        const block = of(pre.closest("figure"));
        block.prepare(block.files.find((one) => one.pre === pre));
    });
    // The compiler comes while the pointer rests on a block, before the click that needs it.
    if (!navigator.connection?.saveData) for (const figure of document.querySelectorAll("figure[data-way]")) {
        let wait = 0;
        figure.addEventListener("pointerenter", () => { wait = setTimeout(() => (figure.dataset.way === "frog" ? line : compiler)().catch(() => {}), 250); });
        figure.addEventListener("pointerleave", () => clearTimeout(wait));
    }
    if (home) for (const figure of document.querySelectorAll("[data-nodes] figure[data-way]")) of(figure).views();
    // The places of the errors of an example that is wrong on purpose: the HTML has the sentences.
    for (const figure of document.querySelectorAll("figure[data-way]:has(.wrong-says[data-column])")) {
        of(figure).underline([...figure.querySelectorAll(".wrong-says[data-column]")].map(({ dataset }) => ({ file: dataset.file, line: Number(dataset.line), column: Number(dataset.column), length: Number(dataset.length ?? 1) })));
    }
    document.fonts?.ready.then(() => dispatchEvent(new Event("resize")));
    addEventListener("resize", () => { for (const figure of document.querySelectorAll("figure[data-way]")) if (blocks.get(figure)?.problems?.length) blocks.get(figure).underline(); }, { passive: true });
}
