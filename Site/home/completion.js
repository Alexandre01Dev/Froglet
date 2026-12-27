// The list of what can be written at the caret, for the blocks of code of the documentation and of the home page. What it
// proposes comes from the compiler in the page (froglet-page.js, ask), which answers as `frog lsp` does in an editor.
//
//   const list = suggestions(area, { ask: (what, offset) => …, words });
//
// Ctrl+Space opens it; so do a dot and the second letter of a name. The arrows move in it, Enter or Tab writes the choice,
// Escape closes it. `area` is the field one types in: it stays the owner of the text, and undo takes a choice back.
const KINDS = { 2: ["f", "h"], 3: ["f", "h"], 4: ["f", "h"], 5: ["v", "r"], 6: ["v", "r"], 7: ["C", "a"], 8: ["I", "a"], 9: ["m", "p"], 10: ["v", "r"], 13: ["E", "a"], 14: ["k", "k"], 20: ["e", "r"], 21: ["c", "r"], 22: ["T", "a"] };
const SHOWN = 60;
const letter = /[\p{L}\p{N}_]/u;

/** How well a name answers what was typed: 0 is the best, null is not at all. */
function fits(name, typed) {
    if (typed === "") return 1;
    if (name.startsWith(typed)) return 0;
    const low = name.toLowerCase(), want = typed.toLowerCase();
    if (low.startsWith(want)) return 1;
    // The letters that begin the words of a name: `sM` finds `sortedMap`.
    const heads = name.replace(/(?<=.)[^\p{Lu}_\d](?<![_\d].)/gu, "").toLowerCase();
    if (want.length > 1 && heads.startsWith(want)) return 2;
    return want.length > 1 && low.includes(want) ? 3 : null;
}

export function suggestions(area, { ask, words = {}, place }) {
    const box = Object.assign(document.createElement("div"), { className: "choices", hidden: true });
    const list = Object.assign(document.createElement("ul"), { id: "choices-" + Math.random().toString(36).slice(2) }), about = document.createElement("p");
    list.setAttribute("role", "listbox");
    list.setAttribute("aria-label", words.choices ?? "Suggestions");
    box.append(list, about);
    area.setAttribute("aria-autocomplete", "list");
    area.setAttribute("aria-controls", list.id);
    let items = [], found = [], at = 0, open = false, from = 0, turn = 0, wanted = false;

    const start = (caret = area.selectionStart) => { let i = caret; while (i > 0 && letter.test(area.value[i - 1])) i--; return i; };
    const typed = () => area.value.slice(from, area.selectionStart);

    function close() {
        turn++;
        open = false;
        box.hidden = true;
        area.removeAttribute("aria-activedescendant");
        area.setAttribute("aria-expanded", "false");
    }
    function choose(next) {
        list.children[at]?.setAttribute("aria-selected", "false");
        at = (next + found.length) % found.length;
        const line = list.children[at], { detail, documentation } = found[at];
        line.setAttribute("aria-selected", "true");
        // In the list only: scrollIntoView would move the page too.
        const top = line.offsetTop - list.offsetTop;
        if (top < list.scrollTop) list.scrollTop = top; else if (top + line.offsetHeight > list.scrollTop + list.clientHeight) list.scrollTop = top + line.offsetHeight - list.clientHeight;
        area.setAttribute("aria-activedescendant", line.id);
        const text = (documentation?.value ?? "").replace(/```[^]*?```/g, "").replace(/^\*std\*$|[*`]/gm, "").trim();
        about.textContent = [(detail ?? "").length > 40 ? detail : "", text].filter(Boolean).join("\n"); // a short one is on its line already
        about.hidden = about.textContent === "";
    }
    /** The names that answer what is typed now, best first; the list closes when there is none. */
    function sift() {
        const want = typed();
        found = items.map((item) => ({ ...item, rank: fits(item.label, want) })).filter(({ rank }) => rank !== null)
            .sort((a, b) => a.rank - b.rank || (a.kind === 14) - (b.kind === 14) || (a.sortText ?? a.label).localeCompare(b.sortText ?? b.label)).slice(0, SHOWN);
        if (found.length === 0 || (!wanted && found.length === 1 && found[0].label === want)) return close();
        list.replaceChildren(...found.map(({ label, kind, detail }, i) => {
            const line = Object.assign(document.createElement("li"), { id: `${list.id}-${i}` }), sign = document.createElement("i"), name = document.createElement("b"), more = document.createElement("span"), [mark, colour] = KINDS[kind] ?? ["·", "p"];
            line.setAttribute("role", "option");
            line.setAttribute("aria-selected", "false");
            sign.textContent = mark;
            sign.className = colour;
            name.textContent = label;
            // `turn(radius: Float): Float` says its name a second time: what follows it is enough.
            more.textContent = (detail ?? "").replace(/^(?:fun|var|const|let|class|record|enum|interface|struct) /, "").replace(label, "").trim();
            line.append(sign, name, more);
            return line;
        }));
        open = true;
        box.hidden = false;
        area.setAttribute("aria-expanded", "true");
        at = 0;
        choose(0);
        put();
    }
    /** Under the word one is writing, or above it when the window ends there. */
    function put() {
        const spot = place(from);
        if (!spot) return close();
        const { width, height } = box.getBoundingClientRect(), below = spot.bottom + 6 + height <= innerHeight || spot.top < height + 12;
        box.style.left = Math.max(8, Math.min(spot.left - 30, document.documentElement.clientWidth - width - 8)) + scrollX + "px";
        box.style.top = (below ? spot.bottom + 6 : spot.top - height - 6) + scrollY + "px";
    }
    async function show(byHand = false) {
        const mine = ++turn;
        from = start();
        const answer = await ask("completion", area.selectionStart).catch(() => null);
        if (mine !== turn || document.activeElement !== area) return;
        const seen = new Set();
        items = (answer?.items ?? []).filter(({ label }) => !seen.has(label) && seen.add(label));
        from = start();
        wanted = byHand;
        if (box.parentNode === null) document.body.append(box);
        sift();
    }
    function take() {
        const { label, kind } = found[at], end = area.selectionStart, call = [2, 3].includes(kind) && area.value[end] !== "(";
        const empty = call && /\(\)/.test(found[at].detail ?? "");
        close();
        area.setSelectionRange(from, end);
        document.execCommand("insertText", false, label + (call ? "()" : ""));
        if (call && !empty) area.setSelectionRange(area.selectionStart - 1, area.selectionStart - 1);
        close();
    }

    // Before the keys of the editor itself: what the list takes, the editor does not see.
    area.addEventListener("keydown", (event) => {
        if (event.isComposing) return;
        const mine = () => { event.preventDefault(); event.stopImmediatePropagation(); };
        if ((event.code === "Space" && event.ctrlKey) || (event.key === "Escape" && event.altKey)) { mine(); show(true); return; }
        if (!open) return;
        if (event.key === "ArrowDown") { mine(); choose(at + 1); }
        else if (event.key === "ArrowUp") { mine(); choose(at - 1); }
        else if (event.key === "Escape") { mine(); close(); }
        else if (event.key === "Tab" && !event.shiftKey) { mine(); take(); }
        else if (event.key === "Enter" && !event.shiftKey && !event.ctrlKey && !event.metaKey) { if (found[at].label === typed()) close(); else { mine(); take(); } }
        else if (["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) close();
    }, true);
    area.addEventListener("input", (event) => {
        const before = area.value[area.selectionStart - 1] ?? "", word = area.value.slice(start(), area.selectionStart);
        if (event.inputType === "insertText" && event.data === ".") return void show();
        if (open && letter.test(before) && start() === from) return sift();
        if (open && wanted && start() === from && event.inputType?.startsWith("delete")) return sift();
        close();
        if (event.inputType === "insertText" && letter.test(event.data ?? "") && word.length === 2 && !/^\d/.test(word) && !inText()) show();
    });
    /** Whether the caret is in a comment or in a text: nothing to propose there. */
    function inText() {
        const line = area.value.slice(0, area.selectionStart).split("\n").pop().replace(/\\./g, "").replace(/"[^"]*"/g, "");
        return line.includes("//") || (line.includes('"') && !/\$\{[^}]*$/.test(line));
    }
    // The pointer chooses without taking the caret away.
    box.addEventListener("pointerdown", (event) => {
        event.preventDefault();
        const line = event.target.closest("li");
        if (line) { choose([...list.children].indexOf(line)); take(); }
    });
    area.addEventListener("blur", close);
    area.addEventListener("pointerdown", close);
    addEventListener("scroll", (event) => { if (open && event.target !== list) put(); }, { capture: true, passive: true });
    addEventListener("resize", close);
    return { show, close, get open() { return open; } };
}
