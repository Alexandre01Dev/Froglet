// froglet-code.js: a Froglet code block that turns into its own editor, and shows the values a run computed at the
// end of each line. No third-party code, no frame: a text area lies, transparent, over the block's own highlighted
// <pre>, with the same font, colours and tokens, so editing does not change how the block looks.
//
//   const block = new CodeBlock(pre, { source, onChange, onRun, language });
//   block.edit({ point });           // the text area appears where the reader clicked
//   block.showValues(values);        // [{ line, name, count, last, values, more }] from a traced run
//   block.showDiagnostics(list);     // [{ line, column, endLine, endColumn, severity, message, code }], 1-based
//
// Everything that comes from a run or from the language server (values, messages, completion labels) is put in the
// page with textContent: it may come from the reader's own code. Styles: froglet-code.css, next to this file.
// Used by froglet-runnable.js (frogpkg's runnable examples); nothing here knows about frogpkg or the runtime.

/** The compiler's keywords (SyntaxFacts.GetKeywordKind): RunnableTests holds this list to the compiler's. */
export const KEYWORDS = Object.freeze([
    "var", "const", "ref", "if", "else", "while", "for", "in", "is", "break", "continue", "defer", "using", "try",
    "catch", "finally", "throw", "fun", "return", "on", "event", "emit", "import", "include", "use", "as", "exclude",
    "export", "abstract", "static", "override", "class", "struct", "interface", "enum", "extends", "init", "private",
    "readonly", "this", "super", "true", "false", "null",
]);

const KEYWORD_SET = new Set(KEYWORDS);
const UNITS = ["turn", "rem", "rad", "deg", "min", "ms", "vw", "vh", "px", "em", "fr", "s"];
const PUNCT_SINGLE = new Set("+-*/%!?=<>(){}[].:,;@");
const PUNCT_DOUBLE = new Set(["??", "?.", "+=", "-=", "*=", "/=", "%=", "=>", "==", "!=", "<=", ">=", "&&", "||", ".."]);
const LETTER = /\p{L}/u;
const LETTER_OR_DIGIT = /[\p{L}\p{Nd}]/u;
const DIGIT = /\p{Nd}/u;
const INDENT = "    ";
const PAIRS = { "(": ")", "[": "]", "{": "}", "\"": "\"" };
const CLOSERS = new Set([")", "]", "}", "\""]);
const MAX_COMPLETIONS = 50;
const MAX_LABEL_CHARS = 120;

// ───────────────────────────── highlighting ─────────────────────────────

/**
 * The source cut into pieces with the class frogpkg's server gives them (FrogletHighlighter): tok-kw, tok-str,
 * tok-num, tok-com, tok-type (a capitalised name), tok-fn (a name before "("), tok-punct; null for the rest.
 * Pieces cover the whole source, in order. Pure: no DOM.
 * @returns {{ start: number, end: number, cls: string | null }[]}
 */
export function lex(source) {
    const pieces = [];
    const length = source.length;
    let position = 0;
    let pendingName = -1;   // index of a name whose class waits for the next token

    const push = (start, end, cls) => {
        if (end > start) pieces.push({ start, end, cls });
    };
    const settleName = nextIsParen => {
        if (pendingName < 0) return;
        const piece = pieces[pendingName];
        const text = source.slice(piece.start, piece.end);
        piece.cls = nextIsParen ? "tok-fn" : /^\p{Lu}/u.test(text) ? "tok-type" : null;
        pendingName = -1;
    };

    while (position < length) {
        const start = position;
        const char = source[position];
        // Trivia: blanks and comments do not settle a pending name; a newline does (it is a token).
        if (char === " " || char === "\t" || char === "\f") {
            while (position < length && (source[position] === " " || source[position] === "\t" || source[position] === "\f")) position++;
            push(start, position, null);
            continue;
        }
        if (char === "/" && source[position + 1] === "/") {
            while (position < length && source[position] !== "\n" && source[position] !== "\r") position++;
            push(start, position, "tok-com");
            continue;
        }
        if (char === "/" && source[position + 1] === "*") {
            const close = source.indexOf("*/", position + 2);
            position = close < 0 ? length : close + 2;
            push(start, position, "tok-com");
            continue;
        }
        if (char === "\r" || char === "\n") {
            settleName(false);
            position += char === "\r" && source[position + 1] === "\n" ? 2 : 1;
            push(start, position, "tok-punct");
            continue;
        }
        if (DIGIT.test(char)) {
            settleName(false);
            let decimal = false;
            while (position < length && (DIGIT.test(source[position]) ||
                (!decimal && source[position] === "." && DIGIT.test(source[position + 1] ?? "")))) {
                if (source[position] === ".") decimal = true;
                position++;
            }
            const unit = UNITS.find(candidate => source.startsWith(candidate, position) &&
                !LETTER_OR_DIGIT.test(source[position + candidate.length] ?? "") && source[position + candidate.length] !== "_");
            if (unit) {
                position += unit.length;
            } else if (source[position] === "%") {
                // 50%: a percentage, unless what follows makes it the remainder operator.
                const following = source[position + 1] ?? "";
                if (!LETTER_OR_DIGIT.test(following) && following !== "_" && following !== "(") position++;
            }
            push(start, position, "tok-num");
            continue;
        }
        if (char === "\"") {
            settleName(false);
            position = stringEnd(source, position);
            push(start, position, "tok-str");
            continue;
        }
        if (LETTER.test(char) || char === "_") {
            settleName(false);
            while (position < length && (LETTER_OR_DIGIT.test(source[position]) || source[position] === "_")) position++;
            const word = source.slice(start, position);
            if (KEYWORD_SET.has(word)) {
                push(start, position, "tok-kw");
            } else {
                push(start, position, null);
                pendingName = pieces.length - 1;
            }
            continue;
        }
        const two = source.slice(position, position + 2);
        const isParen = char === "(";
        settleName(isParen);
        if (source.startsWith("??=", position)) {
            position += 3;
            push(start, position, "tok-punct");
        } else if (PUNCT_DOUBLE.has(two)) {
            position += 2;
            push(start, position, "tok-punct");
        } else {
            position += 1;
            push(start, position, PUNCT_SINGLE.has(char) ? "tok-punct" : null);
        }
    }
    settleName(false);
    return pieces;
}

/**
 * Where a string that opens at `start` ends, as the compiler's lexer has it: after its closing quote, or at the end of
 * its line; an escape takes the next character whatever it is; a ${…} that is not closed on its line takes the rest
 * of the source.
 */
function stringEnd(source, start) {
    let position = start + 1;
    while (position < source.length) {
        const char = source[position];
        if (char === "\n" || char === "\r") return position;
        if (char === "\"") return position + 1;
        if (char === "\\") { position = Math.min(source.length, position + 2); continue; }
        if (char === "$" && source[position + 1] === "{") {
            const close = interpolationClose(source, position + 2);
            if (close < 0) return source.length;
            position = close + 1;
            continue;
        }
        position++;
    }
    return position;
}

/** The "}" that closes an interpolation, skipping strings and comments; -1 when a line or the source ends first. */
function interpolationClose(source, position) {
    let depth = 0;
    const length = source.length;
    for (;;) {
        while (position < length && (source[position] === " " || source[position] === "\t" || source[position] === "\f")) position++;
        if (source.startsWith("//", position)) {
            while (position < length && source[position] !== "\n" && source[position] !== "\r") position++;
            continue;
        }
        if (source.startsWith("/*", position)) {
            const close = source.indexOf("*/", position + 2);
            if (close < 0) return -1;
            position = close + 2;
            continue;
        }
        if (position >= length) return -1;
        const char = source[position];
        if (char === "\n" || char === "\r") return -1;
        if (char === "\"") { position = stringEnd(source, position); continue; }
        if (char === "{") depth++;
        else if (char === "}") {
            if (depth === 0) return position;
            depth--;
        }
        position++;
    }
}

/**
 * Fills `code` with the highlighted source: one span.fc-l per line (so that a line's end can be found), the
 * tokens inside, and diagnostics as span.fc-diag around what they cover. Text only: every piece is textContent.
 * @param {Element} code
 * @param {string} source
 * @param {{ start: number, end: number, severity: string, message: string }[]} [marks] character ranges
 * @returns {{ lines: HTMLElement[], marks: Map<HTMLElement, string> }}
 */
export function renderCode(code, source, marks = []) {
    const pieces = lex(source);
    const cuts = new Set([0, source.length]);
    for (const mark of marks) { cuts.add(mark.start); cuts.add(mark.end); }
    for (let at = source.indexOf("\n"); at >= 0; at = source.indexOf("\n", at + 1)) cuts.add(at + 1);
    const ordered = [...cuts].filter(cut => cut >= 0 && cut <= source.length).sort((a, b) => a - b);

    const fragment = document.createDocumentFragment();
    const lines = [];
    const messages = new Map();
    let line = document.createElement("span");
    line.className = "fc-l";
    lines.push(line);
    fragment.append(line);
    let cut = 0;
    for (const piece of pieces) {
        let from = piece.start;
        while (from < piece.end) {
            while (ordered[cut] <= from) cut++;
            const to = Math.min(piece.end, ordered[cut] ?? piece.end);
            const text = source.slice(from, to);
            const mark = marks.find(item => item.start <= from && to <= item.end && item.end > item.start);
            appendPiece(line, text, piece.cls, mark, messages);
            if (text.endsWith("\n")) {
                line = document.createElement("span");
                line.className = "fc-l";
                lines.push(line);
                fragment.append(line);
            }
            from = to;
        }
    }
    // An error past the end of the text (a missing "}") still shows: a mark on an empty piece at the end.
    for (const mark of marks) {
        if (mark.start >= source.length) appendPiece(line, " ", null, mark, messages);
    }
    code.replaceChildren(fragment);
    return { lines, marks: messages };
}

function appendPiece(line, text, cls, mark, messages) {
    // The newline stays outside the line's span, so that the span ends where the line's text ends.
    const newline = text.endsWith("\n");
    const body = newline ? text.slice(0, -1) : text;
    if (body.length > 0) {
        let node;
        if (cls || mark) {
            node = document.createElement("span");
            node.className = [cls, mark ? `fc-diag fc-${mark.severity === "warning" ? "warning" : "error"}` : null].filter(Boolean).join(" ");
            node.textContent = body;
            if (mark) messages.set(node, mark.message);
        } else {
            node = document.createTextNode(body);
        }
        line.append(node);
    }
    if (newline) line.after(document.createTextNode("\n"));
}

// ───────────────────────────── values ─────────────────────────────

/** What a line shows at its end: "i = 9 ×10", "→ \"city=Lyon\"", several joined by "   ". */
export function valueLabel(entries) {
    return entries.map(entry => {
        const times = entry.count > 1 ? ` ×${entry.count}` : "";
        return entry.name === null ? `→ ${entry.last}${times}` : `${entry.name} = ${entry.last}${times}`;
    }).join("   ");
}

/**
 * Where each old line went after an edit: lines before and after the changed region keep their values, moved;
 * lines inside it lose them. Returns a Map oldLine → newLine (1-based).
 */
export function remapLines(before, after) {
    const old = before.split("\n");
    const now = after.split("\n");
    let head = 0;
    while (head < old.length && head < now.length && old[head] === now[head]) head++;
    let tail = 0;
    while (tail < old.length - head && tail < now.length - head && old[old.length - 1 - tail] === now[now.length - 1 - tail]) tail++;
    const map = new Map();
    for (let line = 1; line <= head; line++) map.set(line, line);
    for (let offset = 0; offset < tail; offset++) map.set(old.length - offset, now.length - offset);
    return map;
}

// ───────────────────────────── editing helpers (pure) ─────────────────────────────

/** The text to insert on Enter: a newline, the line's indent, one more level after an opener; and what follows the caret. */
export function newlineInsertion(text, caret) {
    const lineStart = text.lastIndexOf("\n", caret - 1) + 1;
    const indent = /^[ \t]*/.exec(text.slice(lineStart, caret))[0];
    const before = text[caret - 1];
    const after = text[caret];
    const opens = before === "{" || before === "(" || before === "[";
    if (opens && after === PAIRS[before])
        return { insert: `\n${indent}${INDENT}\n${indent}`, caretOffset: 1 + indent.length + INDENT.length };
    const insert = `\n${indent}${opens ? INDENT : ""}`;
    return { insert, caretOffset: insert.length };
}

/** Indents (or, with outdent, unindents) the lines a selection touches: { start, end, text } to put in their place. */
export function indentLines(text, selectionStart, selectionEnd, outdent) {
    const start = text.lastIndexOf("\n", selectionStart - 1) + 1;
    let end = selectionEnd;
    if (end > selectionStart && text[end - 1] === "\n") end--;
    const lineEnd = text.indexOf("\n", end);
    const stop = lineEnd < 0 ? text.length : lineEnd;
    const lines = text.slice(start, stop).split("\n");
    const changed = lines.map(line => {
        if (!outdent) return INDENT + line;
        if (line.startsWith(INDENT)) return line.slice(INDENT.length);
        if (line.startsWith("\t")) return line.slice(1);
        return line.replace(/^ {1,3}/, "");
    });
    return { start, end: stop, text: changed.join("\n") };
}

/** The identifier being typed just before the caret, and where it starts. */
export function wordBefore(text, caret) {
    let start = caret;
    while (start > 0 && /[\p{L}\p{Nd}_]/u.test(text[start - 1])) start--;
    return { start, word: text.slice(start, caret) };
}

/** A completion's text without snippet placeholders: "${1:name}" → "name", "$0" → "". */
export function plainInsertText(item) {
    const text = typeof item.insertText === "string" ? item.insertText : typeof item.label === "string" ? item.label : "";
    if (item.insertTextFormat !== 2) return text;
    return text.replace(/\$\{\d+:([^}]*)\}/g, "$1").replace(/\$\{\d+\}|\$\d+/g, "");
}

/** Line and character (0-based, UTF-16) of an offset. */
export function positionOf(text, offset) {
    const before = text.slice(0, offset);
    const line = before.split("\n").length - 1;
    return { line, character: offset - (before.lastIndexOf("\n") + 1) };
}

/** Offset of a 1-based line and column, clamped to the text. */
export function offsetOf(text, line, column) {
    let offset = 0;
    for (let current = 1; current < line; current++) {
        const next = text.indexOf("\n", offset);
        if (next < 0) return text.length;
        offset = next + 1;
    }
    const lineEnd = text.indexOf("\n", offset);
    return Math.min(offset + Math.max(0, column - 1), lineEnd < 0 ? text.length : lineEnd);
}

// ───────────────────────────── styles ─────────────────────────────

let styles = null;

/** Loads froglet-code.css (next to this module) once; resolves when it applies, so nothing jumps. */
export function loadStyles(href = new URL("froglet-code.css", import.meta.url).href) {
    if (styles) return styles;
    styles = new Promise(resolve => {
        if ([...document.styleSheets].some(sheet => sheet.href === href)) { resolve(); return; }
        const link = document.createElement("link");
        link.rel = "stylesheet";
        link.href = href;
        link.onload = () => resolve();
        link.onerror = () => resolve();   // unstyled but working
        document.head.append(link);
    });
    return styles;
}

// ───────────────────────────── the block ─────────────────────────────

let nextId = 1;

/**
 * A highlighted <pre> that can be edited in place and annotated with a run's values.
 * Options: source (default: the pre's text), onChange(source), onRun(), language: { complete(source, offset) →
 * Promise<items> } (LSP CompletionItems), values (false: never show values), label (the text area's name).
 */
export class CodeBlock {
    constructor(pre, options = {}) {
        this.pre = pre;
        this.code = pre.querySelector("code") ?? pre;
        this.options = options;
        // A text area keeps "\n" only: the block does the same, or the two texts would drift apart.
        this._source = normalise(options.source ?? this.code.textContent);
        this.id = nextId++;
        this.values = [];            // as given, lines remapped as the text changes
        this.valuesStale = false;
        this.diagnostics = [];       // 1-based, from a run or the language server
        this.lines = [];
        this.marks = new Map();

        this.stack = document.createElement("div");
        this.stack.className = "fc-stack";
        pre.replaceWith(this.stack);
        this.stack.append(pre);
        pre.classList.add("fc-pre");
        this.gutter = document.createElement("div");
        this.gutter.className = "fc-gutter";
        this.gutter.setAttribute("aria-hidden", "true");
        this.overlay = document.createElement("div");
        this.overlay.className = "fc-values";
        this.tip = document.createElement("div");
        this.tip.className = "fc-tip";
        this.tip.setAttribute("role", "tooltip");
        this.tip.id = `fc-tip-${this.id}`;
        this.tip.hidden = true;
        this.stack.append(this.gutter, this.overlay, this.tip);
        // The frame (border, corners, background) moves from the <pre> to the stack, which is what scrolls: the
        // values at the ends of the lines then scroll inside the frame and are cut by it, the scroll bar is inside
        // it, and the scrollable width counts them. The code itself does not move: the stack's border replaces the
        // <pre>'s, width for width.
        const frame = getComputedStyle(pre);
        for (const side of ["Top", "Right", "Bottom", "Left"]) {
            this.stack.style[`border${side}`] = `${frame[`border${side}Width`]} ${frame[`border${side}Style`]} ${frame[`border${side}Color`]}`;
        }
        for (const corner of ["TopLeft", "TopRight", "BottomRight", "BottomLeft"])
            this.stack.style[`border${corner}Radius`] = frame[`border${corner}Radius`];
        this.stack.style.background = frame.backgroundColor;
        this.stack.style.marginBottom = frame.marginBottom;
        pre.style.border = "0";
        pre.style.borderRadius = "0";
        pre.style.background = "transparent";
        pre.style.marginBottom = "0";
        const style = getComputedStyle(pre);
        this.gutter.style.paddingTop = style.paddingTop;
        this.gutter.style.lineHeight = style.lineHeight;
        this.gutter.style.fontSize = style.fontSize;
        this.gutter.style.fontFamily = style.fontFamily;
        this.overlay.style.font = style.font;
        // Floating pieces are fixed: a scroll of the page or of the block closes them rather than leave them behind.
        this.onScroll = event => {
            if (this.popup?.contains(event.target) || this.sequence?.contains(event.target)) return;
            this.closeCompletion();
            this.closeSequence();
            this.closeSignature();
            this.tip.hidden = true;
        };
        window.addEventListener("scroll", this.onScroll, true);
        this.textarea = null;
        this.popup = null;
        this.completion = null;

        this.stack.addEventListener("mousemove", event => this.hover(event));
        this.stack.addEventListener("mouseleave", () => { clearTimeout(this.hoverTimer); this.hoverTicket = (this.hoverTicket ?? 0) + 1; this.hideTipSoon(); });
        this.tip.addEventListener("mouseleave", () => this.hideTipSoon());
        // Ctrl+click (Cmd+click) goes to the definition, as F12 does.
        this.stack.addEventListener("mousedown", event => {
            if (!(event.ctrlKey || event.metaKey) || event.button !== 0 || !this.options.language?.definition) return;
            const offset = this.offsetUnder({ x: event.clientX, y: event.clientY });
            if (offset === null) return;
            event.preventDefault();
            void this.goToDefinition(offset); // settles on its own: a failed lookup goes nowhere
        });
        this.render();
    }

    get source() { return this._source; }

    get editing() { return this.textarea !== null; }

    /** Replaces the text (Reset): values and diagnostics go. */
    setSource(source) {
        this._source = normalise(source);
        if (this.textarea) this.textarea.value = this._source;
        this.values = [];
        this.diagnostics = [];
        this.render();
    }

    /**
     * Shows a run's values: [{ line, name, count, last, values, more }]. Returns how many lines have their values out
     * of sight (a long line pushes them past the visible width): a host may then show them in a list of its own.
     */
    showValues(values) {
        if (this.options.values === false) return 0;
        this.values = values.map(value => ({ ...value }));
        this.valuesStale = false;
        return this.placeValues();
    }

    /** Underlines diagnostics (1-based lines and columns); their message shows on hover. */
    showDiagnostics(diagnostics) {
        this.diagnostics = diagnostics.filter(item => item.line > 0);
        this.render();
    }

    render() {
        const marks = this.diagnostics.map(item => {
            const start = offsetOf(this._source, item.line, item.column);
            let end = offsetOf(this._source, Math.max(item.line, item.endLine || item.line), item.endColumn || item.column + 1);
            if (end <= start) end = Math.min(this._source.length, start + 1);
            if (end <= start) end = start + 1;   // at the very end: renderCode shows it on a blank
            return { start, end, severity: item.severity, message: item.code ? `${item.code}: ${item.message}` : item.message };
        });
        const rendered = renderCode(this.code, this._source, marks);
        this.lines = rendered.lines;
        this.marks = rendered.marks;
        this.renderGutter();
        if (this.textarea) {
            // The text area covers the whole block, scrolled part included: the block, not the text area, scrolls.
            this.textarea.style.width = `${this.pre.offsetWidth}px`;
            this.textarea.style.height = `${this.pre.offsetHeight}px`;
        }
        this.placeValues();
    }

    renderGutter() {
        const count = this.lines.length;
        if (this.gutter.childElementCount === count) return;
        const fragment = document.createDocumentFragment();
        for (let line = 1; line <= count; line++) {
            const number = document.createElement("div");
            number.textContent = String(line);
            fragment.append(number);
        }
        this.gutter.replaceChildren(fragment);
    }

    /** One chip per line, just after the line's text; a button when there is a sequence to show. */
    placeValues() {
        this.overlay.replaceChildren();
        this.overlay.classList.toggle("fc-stale", this.valuesStale);
        if (this.values.length === 0) return 0;
        const byLine = new Map();
        for (const value of this.values) {
            if (!byLine.has(value.line)) byLine.set(value.line, []);
            byLine.get(value.line).push(value);
        }
        const origin = this.origin();
        let hidden = 0;
        for (const [line, entries] of byLine) {
            const span = this.lines[line - 1];
            if (!span) continue;
            const sequence = entries.some(entry => entry.count > 1 || entry.values.length > 1);
            const chip = document.createElement(sequence ? "button" : "span");
            chip.className = "fc-value";
            if (sequence) {
                chip.type = "button";
                chip.setAttribute("aria-haspopup", "true");
                chip.addEventListener("click", event => { event.stopPropagation(); this.showSequence(chip, entries); });
            }
            chip.textContent = valueLabel(entries);
            // Cut by the stylesheet past a few dozen characters; the whole label on hover (and the list on a click).
            chip.title = sequence ? `${valueLabel(entries)} · show every value` : valueLabel(entries);
            const box = lineEnd(span, origin);
            chip.style.top = `${box.top}px`;
            chip.style.left = `${box.left}px`;
            chip.style.height = `${box.height}px`;
            chip.style.lineHeight = `${box.height}px`;
            this.overlay.append(chip);
            if (box.left - this.stack.scrollLeft > this.stack.clientWidth - 24) hidden++;
        }
        return hidden;
    }

    showSequence(chip, entries) {
        this.closeSequence();
        const panel = document.createElement("div");
        panel.className = "fc-sequence";
        panel.setAttribute("role", "dialog");
        panel.setAttribute("aria-label", "Values of this line");
        for (const entry of entries) {
            const title = document.createElement("div");
            title.className = "fc-sequence-head";
            title.textContent = `${entry.name ?? "value"} · ${entry.count} ${entry.count === 1 ? "pass" : "passes"}`;
            const list = document.createElement("ol");
            list.start = 1;
            for (const value of entry.values) {
                const item = document.createElement("li");
                item.textContent = value;
                list.append(item);
            }
            panel.append(title, list);
            if (entry.more || entry.count > entry.values.length) {
                const more = document.createElement("div");
                more.className = "fc-sequence-more";
                more.textContent = `… the first ${entry.values.length} of ${entry.count}; last: ${entry.last}`;
                panel.append(more);
            }
        }
        const box = chip.getBoundingClientRect();
        panel.style.top = `${box.bottom + 2}px`;
        panel.style.left = `${Math.max(4, box.left)}px`;
        this.stack.append(panel);
        this.sequence = panel;
        const close = event => {
            if (event.type === "keydown" && event.key !== "Escape") return;
            if (event.type === "pointerdown" && panel.contains(event.target)) return;
            this.closeSequence();
        };
        this.closeSequenceListener = close;
        document.addEventListener("pointerdown", close, true);
        document.addEventListener("keydown", close, true);
    }

    closeSequence() {
        this.sequence?.remove();
        this.sequence = null;
        if (this.closeSequenceListener) {
            document.removeEventListener("pointerdown", this.closeSequenceListener, true);
            document.removeEventListener("keydown", this.closeSequenceListener, true);
            this.closeSequenceListener = null;
        }
    }

    /** The message of a diagnostic under the pointer, read through the text area. */
    hover(event) {
        clearTimeout(this.hoverTimer);
        const ticket = (this.hoverTicket = (this.hoverTicket ?? 0) + 1);
        const under = this.marks.size === 0 ? null :
            document.elementsFromPoint(event.clientX, event.clientY).find(element => this.marks.has(element));
        if (under) {
            this.showTip(under.getBoundingClientRect(), [{ text: this.marks.get(under) }]);
            return;
        }
        if (!this.tip.matches(":hover")) this.hideTipSoon();
        if (!this.options.language?.hover) return;
        const point = { x: event.clientX, y: event.clientY };
        // The language server answers in its worker; the page never waits for it, and an answer that comes after the
        // pointer moved on is dropped.
        this.hoverTimer = setTimeout(async () => {
            const offset = this.offsetUnder(point);
            if (offset === null) return;
            const source = this._source;
            let answer;
            try { answer = await this.options.language.hover(source, offset); } catch { return; }
            if (ticket !== this.hoverTicket || source !== this._source || !answer) return;
            const parts = hoverParts(answer);
            if (parts.length === 0) return;
            this.showTip({ left: point.x, bottom: point.y + 12 }, parts);
        }, 280);
    }

    /** Shows the tip under a box: pieces of text, some in code, at most one link (built by the caller from a checked path). */
    showTip(box, parts) {
        clearTimeout(this.tipHideTimer);
        const fragment = document.createDocumentFragment();
        let interactive = false;
        for (const part of parts) {
            let element;
            if (part.href) {
                element = document.createElement("a");
                element.href = part.href;
                element.target = "_blank";
                element.rel = "noopener noreferrer";
                interactive = true;
            } else {
                element = document.createElement(part.code ? "code" : "div");
            }
            element.className = part.code ? "fc-tip-code" : part.href ? "fc-tip-link" : "fc-tip-text";
            element.textContent = String(part.text).slice(0, 2000);
            fragment.append(element);
        }
        this.tip.replaceChildren(fragment);
        this.tip.classList.toggle("fc-tip-interactive", interactive);
        this.tip.style.left = `${Math.max(4, box.left)}px`;
        this.tip.style.top = `${box.bottom + 4}px`;
        this.tip.hidden = false;
    }

    hideTipSoon() {
        clearTimeout(this.tipHideTimer);
        this.tipHideTimer = setTimeout(() => { if (!this.tip.matches(":hover")) this.tip.hidden = true; }, 200);
    }

    /** The source offset under a point, read through the text area (which lies over the highlighted code). */
    offsetUnder(point) {
        const area = this.textarea;
        if (area) area.style.pointerEvents = "none";
        try {
            return this.offsetAt(point);
        } finally {
            if (area) area.style.pointerEvents = "";
        }
    }

    /** Turns the block into its editor; the caret goes where the reader clicked (point: client coordinates). */
    edit({ point } = {}) {
        if (this.textarea) { this.textarea.focus(); return; }
        const caret = point ? this.offsetAt(point) : null;
        const area = document.createElement("textarea");
        area.className = "fc-input";
        area.spellcheck = false;
        area.setAttribute("autocapitalize", "off");
        area.setAttribute("autocomplete", "off");
        area.setAttribute("autocorrect", "off");
        area.setAttribute("wrap", "off");
        area.setAttribute("aria-label", this.options.label ?? "Code");
        area.setAttribute("aria-describedby", this.tip.id);
        area.setAttribute("aria-autocomplete", "list");
        area.value = this._source;
        copyMetrics(this.pre, area);
        this.stack.classList.add("fc-editing");
        this.pre.after(area);
        this.textarea = area;
        area.style.width = `${this.pre.offsetWidth}px`;
        area.style.height = `${this.pre.offsetHeight}px`;
        area.addEventListener("input", () => this.changed());
        area.addEventListener("keydown", event => this.key(event));
        // The signature of the call the caret is in follows the caret, typed or moved.
        area.addEventListener("keyup", event => { if (/^(Arrow|Home|End)/.test(event.key)) this.maybeSignature(false); });
        area.addEventListener("click", () => this.maybeSignature(false));
        area.addEventListener("blur", () => setTimeout(() => { if (document.activeElement !== area) { this.closeCompletion(); this.closeSignature(); } }, 150));
        area.addEventListener("scroll", () => { area.scrollTop = 0; area.scrollLeft = 0; });
        area.focus();
        const at = caret ?? this._source.length;
        area.setSelectionRange(at, at);
    }

    /** Back to the highlighted block (the text stays). */
    view() {
        if (!this.textarea) return;
        this.closeCompletion();
        this.textarea.remove();
        this.textarea = null;
        this.stack.classList.remove("fc-editing");
    }

    dispose() {
        window.removeEventListener("scroll", this.onScroll, true);
        this.closeSignature();
        this.view();
        this.closeSequence();
        this.gutter.remove();
        this.overlay.remove();
        this.tip.remove();
        this.stack.replaceWith(this.pre);
        this.pre.classList.remove("fc-pre");
        for (const property of ["border", "borderRadius", "background", "marginBottom"]) this.pre.style[property] = "";
    }

    /** The offset of the character under a point of the highlighted block. */
    offsetAt(point) {
        let node = null;
        let offset = 0;
        if (document.caretPositionFromPoint) {
            const position = document.caretPositionFromPoint(point.x, point.y);
            node = position?.offsetNode;
            offset = position?.offset ?? 0;
        } else if (document.caretRangeFromPoint) {
            const range = document.caretRangeFromPoint(point.x, point.y);
            node = range?.startContainer;
            offset = range?.startOffset ?? 0;
        }
        if (!node || !this.code.contains(node)) return null;
        const walker = document.createTreeWalker(this.code, NodeFilter.SHOW_TEXT);
        let total = 0;
        for (let text = walker.nextNode(); text; text = walker.nextNode()) {
            if (text === node) return Math.min(this._source.length, total + offset);
            total += text.data.length;
        }
        return null;
    }

    changed() {
        const started = performance.now();
        const before = this._source;
        this._source = this.textarea.value;
        if (this.values.length > 0) {
            const map = remapLines(before, this._source);
            this.values = this.values.filter(value => map.has(value.line)).map(value => ({ ...value, line: map.get(value.line) }));
            this.valuesStale = true;
        }
        if (this.diagnostics.length > 0) {
            const map = remapLines(before, this._source);
            this.diagnostics = this.diagnostics.filter(item => map.has(item.line))
                .map(item => ({ ...item, line: map.get(item.line), endLine: map.get(item.endLine) ?? map.get(item.line) }));
        }
        this.render();
        this.keepCaretVisible();
        this.options.onChange?.(this._source);
        if (this.completion) this.refreshCompletion();
        else this.maybeComplete();
        const typed = this.textarea.value[this.textarea.selectionEnd - 1];
        this.maybeSignature(typed === "(" || typed === ",");
        // What a keystroke costs the page (the analysis runs in the runtime's worker, not here).
        this.lastInputMs = performance.now() - started;
    }

    /** The stack's content origin in client coordinates: boxes minus this are positions inside the scrolled stack. */
    origin() {
        const box = this.stack.getBoundingClientRect();
        return { left: box.left - this.stack.scrollLeft, top: box.top - this.stack.scrollTop };
    }

    keepCaretVisible() {
        const area = this.textarea;
        const scroller = this.stack;
        if (!area) return;
        const { line, character } = positionOf(area.value, area.selectionEnd);
        const span = this.lines[line];
        if (!span) return;
        const origin = this.origin();
        const width = span.getBoundingClientRect().width;
        const length = Math.max(1, span.textContent.length);
        const x = (span.getBoundingClientRect().left - origin.left) + width * Math.min(1, character / length);
        if (x > scroller.scrollLeft + scroller.clientWidth - 24) scroller.scrollLeft = x - scroller.clientWidth + 48;
        else if (x < scroller.scrollLeft + 48) scroller.scrollLeft = Math.max(0, x - 48);
    }

    /** Puts text in place of [start, end) through the browser's editing, so that undo and redo keep working. */
    replace(start, end, text, caret) {
        const area = this.textarea;
        area.focus();
        area.setSelectionRange(start, end);
        let done = false;
        try { done = text === "" ? document.execCommand("delete", false) : document.execCommand("insertText", false, text); } catch { done = false; }
        if (!done) {
            area.setRangeText(text, start, end, "end");
            this.changed();
        }
        if (caret !== undefined) area.setSelectionRange(caret, caret);
    }

    key(event) {
        const area = this.textarea;
        if (this.completion && this.completionKey(event)) return;
        const { selectionStart: start, selectionEnd: end, value } = area;
        if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
            event.preventDefault();
            this.options.onRun?.();
            return;
        }
        if ((event.ctrlKey || event.metaKey) && (event.key === " " || event.code === "Space")) {
            event.preventDefault();
            void this.complete(true); // settles on its own: a failed request shows no list
            return;
        }
        if (event.key === "F12") {
            event.preventDefault();
            void this.goToDefinition(area.selectionStart);
            return;
        }
        if (event.key === "Escape" && this.signature) {
            event.preventDefault();
            this.closeSignature();
            return;
        }
        if (event.ctrlKey || event.metaKey || event.altKey) return;
        if (event.key === "Tab") {
            event.preventDefault();
            if (event.shiftKey || start !== end && value.slice(start, end).includes("\n")) {
                const change = indentLines(value, start, end, event.shiftKey);
                this.replace(change.start, change.end, change.text);
                area.setSelectionRange(change.start, change.start + change.text.length);
            } else {
                this.replace(start, end, INDENT);
            }
            return;
        }
        if (event.key === "Enter" && !event.shiftKey) {
            event.preventDefault();
            const { insert, caretOffset } = newlineInsertion(value, start);
            this.replace(start, end, insert, start + caretOffset);
            return;
        }
        if (event.key === "Backspace" && start === end && start > 0 && PAIRS[value[start - 1]] === value[start]) {
            event.preventDefault();
            this.replace(start - 1, start + 1, "");
            return;
        }
        if (CLOSERS.has(event.key) && start === end && value[start] === event.key &&
            (event.key !== "\"" || value[start - 1] !== "\\")) {
            event.preventDefault();
            area.setSelectionRange(start + 1, start + 1);
            return;
        }
        if (PAIRS[event.key]) {
            const next = value[end] ?? "";
            const inWord = event.key === "\"" && /[\p{L}\p{Nd}_]/u.test(value[start - 1] ?? "");
            if (start !== end) {
                event.preventDefault();
                this.replace(start, end, event.key + value.slice(start, end) + PAIRS[event.key]);
                area.setSelectionRange(start + 1, end + 1);
            } else if ((next === "" || /\s/.test(next) || CLOSERS.has(next) || next === "," || next === ";") && !inWord) {
                event.preventDefault();
                this.replace(start, end, event.key + PAIRS[event.key], start + 1);
            }
        }
    }

    // ── signature help: the call the caret is in ──

    maybeSignature(force) {
        if (!this.options.language?.signature || !this.textarea) return;
        if (!force && !this.signature) return;
        clearTimeout(this.signatureTimer);
        this.signatureTimer = setTimeout(() => this.requestSignature(), force ? 60 : 150);
    }

    async requestSignature() {
        const area = this.textarea;
        if (!area) return;
        const source = area.value;
        const offset = area.selectionEnd;
        const ticket = (this.signatureTicket = (this.signatureTicket ?? 0) + 1);
        let help;
        try { help = await this.options.language.signature(source, offset); } catch { return; }
        if (ticket !== this.signatureTicket || this.textarea !== area || area.value !== source) return;
        const signature = help?.signatures?.[help.activeSignature ?? 0];
        if (!signature || typeof signature.label !== "string") { this.closeSignature(); return; }
        if (!this.signature) {
            this.signature = document.createElement("div");
            this.signature.className = "fc-signature";
            this.signature.setAttribute("role", "status");
            this.stack.append(this.signature);
        }
        const label = signature.label.slice(0, 300);
        const parameters = Array.isArray(signature.parameters) ? signature.parameters : [];
        const active = parameters[help.activeParameter ?? 0];
        const activeLabel = typeof active?.label === "string" ? active.label : null;
        const at = activeLabel ? label.indexOf(activeLabel, label.indexOf("(")) : -1;
        const line = document.createElement("code");
        if (at >= 0) {
            const strong = document.createElement("strong");
            strong.textContent = activeLabel;
            line.append(label.slice(0, at), strong, label.slice(at + activeLabel.length));
        } else {
            line.textContent = label;
        }
        const parts = [line];
        const doc = typeof signature.documentation === "string" ? signature.documentation : signature.documentation?.value;
        if (typeof doc === "string" && doc.trim()) {
            const text = document.createElement("div");
            text.className = "fc-signature-doc";
            text.textContent = doc.trim().split("\n\n")[0].slice(0, 300);
            parts.push(text);
        }
        this.signature.replaceChildren(...parts);
        const { line: row } = positionOf(source, offset);
        const box = this.lines[row]?.getBoundingClientRect();
        if (box) {
            this.signature.style.left = `${Math.max(4, box.left)}px`;
            this.signature.style.top = `${Math.max(4, box.top - this.signature.offsetHeight - 4)}px`;
        }
    }

    closeSignature() {
        clearTimeout(this.signatureTimer);
        this.signatureTicket = (this.signatureTicket ?? 0) + 1;
        this.signature?.remove();
        this.signature = null;
    }

    /** F12 or Ctrl+click: a definition in this text moves the caret there; one in a package opens its documentation. */
    async goToDefinition(offset) {
        let locations;
        try { locations = await this.options.language.definition(this._source, offset); } catch { return; }
        const target = Array.isArray(locations) ? locations[0] : locations;
        if (!target) return;
        const page = documentationPage(target.uri);
        if (page) {
            window.open(page, "_blank", "noopener,noreferrer");
            return;
        }
        const start = target.range?.start;
        if (this.textarea && start && Number.isInteger(start.line) && Number.isInteger(start.character)) {
            const at = offsetOf(this._source, start.line + 1, start.character + 1);
            this.textarea.focus();
            this.textarea.setSelectionRange(at, at);
            this.keepCaretVisible();
        }
    }

    // ── completion: a list drawn by the page, labels as text ──

    maybeComplete() {
        const area = this.textarea;
        if (!area || !this.options.language) return;
        const caret = area.selectionEnd;
        const typed = area.value[caret - 1];
        const { word } = wordBefore(area.value, caret);
        const line = area.value.slice(area.value.lastIndexOf("\n", caret - 1) + 1, caret);
        // After a dot, two letters in, and anywhere in an import line (modules, then a module's names).
        if (typed === "." || word.length >= 2 || (/^\s*import\s/.test(line) && /[\s.{,\w]/.test(typed ?? ""))) {
            clearTimeout(this.completeTimer);
            this.completeTimer = setTimeout(() => this.complete(false), 120);
        }
    }

    async complete(explicit) {
        const area = this.textarea;
        if (!area || !this.options.language) return;
        const caret = area.selectionEnd;
        const source = area.value;
        const ticket = (this.completeTicket = (this.completeTicket ?? 0) + 1);
        let items;
        try {
            items = await this.options.language.complete(source, caret);
        } catch {
            return;
        }
        if (ticket !== this.completeTicket || this.textarea !== area || area.value !== source) return;
        this.completion = { items: (Array.isArray(items) ? items : []).filter(item => item && typeof item.label === "string"), selected: 0 };
        this.refreshCompletion(explicit);
    }

    refreshCompletion(explicit = false) {
        const area = this.textarea;
        if (!area || !this.completion) return;
        const { start, word } = wordBefore(area.value, area.selectionEnd);
        const prefix = word.toLowerCase();
        const shown = this.completion.items
            .filter(item => item.label.toLowerCase().startsWith(prefix))
            .slice(0, MAX_COMPLETIONS);
        if (shown.length === 0 || (!explicit && shown.length === 1 && shown[0].label === word)) {
            this.closeCompletion();
            return;
        }
        this.completion.shown = shown;
        this.completion.start = start;
        this.completion.selected = Math.min(this.completion.selected, shown.length - 1);
        this.drawCompletion();
    }

    drawCompletion() {
        if (!this.popup) {
            this.popup = document.createElement("ul");
            this.popup.className = "fc-complete";
            this.popup.setAttribute("role", "listbox");
            this.popup.id = `fc-complete-${this.id}`;
            this.popup.addEventListener("mousedown", event => event.preventDefault());
            this.stack.append(this.popup);
            this.textarea.setAttribute("aria-controls", this.popup.id);
            this.textarea.setAttribute("aria-expanded", "true");
        }
        const { shown, selected } = this.completion;
        const fragment = document.createDocumentFragment();
        shown.forEach((item, index) => {
            const option = document.createElement("li");
            option.setAttribute("role", "option");
            option.id = `${this.popup.id}-${index}`;
            option.setAttribute("aria-selected", String(index === selected));
            const label = document.createElement("span");
            label.className = "fc-complete-label";
            label.textContent = item.label.slice(0, MAX_LABEL_CHARS);
            option.append(label);
            if (typeof item.detail === "string" && item.detail) {
                const detail = document.createElement("span");
                detail.className = "fc-complete-detail";
                detail.textContent = item.detail.slice(0, MAX_LABEL_CHARS);
                option.append(detail);
            }
            option.addEventListener("click", () => { this.completion.selected = index; this.acceptCompletion(); });
            fragment.append(option);
        });
        const doc = documentationOf(shown[selected]);
        if (doc) {
            const note = document.createElement("li");
            note.className = "fc-complete-doc";
            note.setAttribute("role", "presentation");
            note.textContent = doc;
            fragment.append(note);
        }
        this.popup.replaceChildren(fragment);
        this.textarea.setAttribute("aria-activedescendant", `${this.popup.id}-${selected}`);
        const { line } = positionOf(this.textarea.value, this.completion.start);
        const span = this.lines[line];
        if (span) {
            const box = span.getBoundingClientRect();
            const before = this.textarea.value.slice(this.textarea.value.lastIndexOf("\n", this.completion.start - 1) + 1, this.completion.start);
            const ratio = span.textContent.length ? before.length / span.textContent.length : 0;
            this.popup.style.left = `${Math.max(4, box.left + box.width * ratio)}px`;
            this.popup.style.top = `${box.bottom + 2}px`;
        }
        this.popup.children[selected]?.scrollIntoView?.({ block: "nearest" });
    }

    completionKey(event) {
        const { shown } = this.completion;
        if (!shown) return false;
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            const step = event.key === "ArrowDown" ? 1 : -1;
            this.completion.selected = (this.completion.selected + step + shown.length) % shown.length;
            this.drawCompletion();
            return true;
        }
        if (event.key === "Enter" || event.key === "Tab") {
            event.preventDefault();
            this.acceptCompletion();
            return true;
        }
        if (event.key === "Escape") {
            event.preventDefault();
            this.closeCompletion();
            return true;
        }
        return false;
    }

    acceptCompletion() {
        const { shown, selected, start } = this.completion;
        const item = shown?.[selected];
        this.closeCompletion();
        if (!item) return;
        const text = plainInsertText(item);
        this.replace(start, this.textarea.selectionEnd, text);
    }

    closeCompletion() {
        clearTimeout(this.completeTimer);
        this.completeTicket = (this.completeTicket ?? 0) + 1;
        this.completion = null;
        this.popup?.remove();
        this.popup = null;
        if (this.textarea) {
            this.textarea.removeAttribute("aria-controls");
            this.textarea.removeAttribute("aria-activedescendant");
            this.textarea.setAttribute("aria-expanded", "false");
        }
    }
}

/**
 * A package's documentation page from a definition the language server gave (<c>frogpkg-docs:/docs/…</c>), as a path on
 * this site; null for anything else. The shape is checked: the link can only be a registry documentation page.
 */
export function documentationPage(uri) {
    if (typeof uri !== "string" || !uri.startsWith("frogpkg-docs:")) return null;
    const path = uri.slice("frogpkg-docs:".length);
    return /^\/docs\/[a-z][a-z0-9_-]{0,63}\/[0-9A-Za-z.+-]{1,64}\/api\/[A-Za-z_][A-Za-z0-9_.]{0,127}(#sym-[A-Za-z0-9_.-]{1,200})?$/.test(path) ? path : null;
}

/** What a hover answer shows, as pieces of text: the signature (code), the doc, the package, the page's link. */
export function hoverParts(answer) {
    const parts = [];
    const extra = answer?.frogpkg;
    if (extra && typeof extra.signature === "string") {
        parts.push({ text: extra.signature, code: true });
        if (typeof extra.doc === "string" && extra.doc) parts.push({ text: extra.doc });
        const page = documentationPage(`frogpkg-docs:${extra.path}`);
        if (page && typeof extra.package === "string" && typeof extra.version === "string")
            parts.push({ text: `${extra.package} ${extra.version} · documentation`, href: page });
        return parts;
    }
    const value = typeof answer?.contents === "string" ? answer.contents : answer?.contents?.value;
    if (typeof value !== "string") return parts;
    // The desktop server's Markdown: a fenced signature, then the doc. Shown as text.
    const fence = /^```\w*\n([\s\S]*?)\n```\s*/.exec(value);
    if (fence) parts.push({ text: fence[1], code: true });
    const rest = (fence ? value.slice(fence[0].length) : value).trim();
    if (rest) parts.push({ text: rest.split("\n\n")[0] });
    return parts;
}

/** The first paragraph of a completion item's documentation, as text. */
export function documentationOf(item) {
    const doc = typeof item?.documentation === "string" ? item.documentation : item?.documentation?.value;
    if (typeof doc !== "string" || !doc.trim()) return null;
    return doc.trim().split("\n\n")[0].replace(/\s+/g, " ").slice(0, 240);
}

function normalise(source) {
    return String(source).replace(/\r\n?/g, "\n");
}

/** Where a line's text ends, relative to the stack: its last box's right edge. */
function lineEnd(span, origin) {
    const rects = span.getClientRects();
    if (rects.length === 0) {
        // An empty line: an empty inline span has no box; measure a zero-width piece.
        const probe = document.createTextNode("​");
        span.append(probe);
        const range = document.createRange();
        range.selectNodeContents(span);
        const box = range.getBoundingClientRect();
        probe.remove();
        return { top: box.top - origin.top, left: box.left - origin.left, height: box.height };
    }
    const last = rects[rects.length - 1];
    return { top: last.top - origin.top, left: last.right - origin.left, height: last.height };
}

/** The text area takes the <pre>'s font, spacing and padding, so its (transparent) text lies on the coloured one. */
function copyMetrics(pre, area) {
    const style = getComputedStyle(pre);
    for (const property of [
        "font-family", "font-size", "font-weight", "font-style", "font-variant-ligatures", "line-height", "letter-spacing",
        "word-spacing", "tab-size", "text-indent", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
    ]) {
        area.style.setProperty(property, style.getPropertyValue(property));
    }
}
