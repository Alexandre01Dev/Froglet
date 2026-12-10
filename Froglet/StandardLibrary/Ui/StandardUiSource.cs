namespace Froglet.StandardLibrary.Ui;

/// <summary>
/// std.ui: the Froglet a <c>.fletx</c> file's markup compiles to, and the <c>Style</c> a MOSS module's styles are
/// (LILYFRAME_FLETX_MOSS_PLAN.md §2.2, §3.1). It is ordinary Froglet over std.dom, so the web build and the C
/// backend run the same code; the compiler knows the module by name wherever std.dom is.
/// </summary>
/// <example>
/// <code>
/// // What `return &lt;p&gt;Clicked {count} times&lt;/p&gt;;` becomes, count a state (an Int):
/// // __ui.fx_root(__ui.fx_rI(__ui.fx_open("fx-…"), 0, false, fun(): Int =&gt; if (__ui.sg_t(count__s)) count else count))
/// // fx_open clones the template, fx_rI makes the hole a text node and an effect that rewrites it ("0", then "1"
/// // after `count += 1;` and the next flush), fx_root answers the &lt;p&gt;.
/// </code>
/// </example>
/// <remarks>
/// <para>
/// The <c>fx_*</c> functions are what <see cref="Froglet.Lexing.Lexer"/> writes for markup. A template's clone is a
/// list: its marked elements in document order (<c>data-fx</c>), then its root. Each operation fills one hole and
/// hands the list on, so an element is one expression: <c>fx_root(fx_c…(fx_a…(fx_open(id), …), …))</c>.
/// </para>
/// <para>
/// The functions the compiler picks by the type of a value end with that type's letters (the table is
/// <c>BytecodeCompiler.Ui</c>): S String, I Int, F Float, B Bool, N a node, L List&lt;Node&gt;, E List&lt;Element&gt;,
/// Y Style, and O before a letter for the optional type.
/// </para>
/// </remarks>
public static class StandardUiSource
{
    /// <summary>The module's name: <c>include std.ui;</c>.</summary>
    public const string ModuleName = "std.ui";

    /// <summary>The path its diagnostics are reported against.</summary>
    public const string VirtualPath = "<std.ui>";

    /// <summary>The module's Froglet source.</summary>
    public const string Source = """

        include std.dom;

        /// A style of a MOSS module: the class names it is, never a string written by hand.
        export type Style = String

        /// The class attribute's value for a style.
        export fun className(style: Style): String { return style.value; }

        /// Adds a style's classes to an element (classList.add takes one name at a time).
        export fun addStyle(element: Element, style: Style) {
            for (name in fx_words(style.value)) { element.classList.add(name); }
        }

        /// Removes a style's classes from an element.
        export fun removeStyle(element: Element, style: Style) {
            for (name in fx_words(style.value)) { element.classList.remove(name); }
        }

        fun fx_words(text: String): List<String> {
            var words: List<String> = [];
            var rest = text.trim();
            while (rest.length > 0) {
                const space = rest.indexOf(" ");
                if (space < 0) {
                    words.add(rest);
                    rest = "";
                } else {
                    if (space > 0) { words.add(rest.substring(0, space)); }
                    rest = rest.substring(space + 1, rest.length - space - 1).trim();
                }
            }
            return words;
        }

        // ---- A template's clone. ----

        export fun fx_open(id: String): List<Element> {
            const found = document.getElementById(id);
            if (found == null) {
                throw Error("FLET3307", "The page has no template '" + id + "': build the page with its .fletx files (frog build).");
            }
            const template: Element = found;
            const copy = template.content.cloneNode(true);
            var holes = copy.querySelectorAll("[data-fx]");
            const first = copy.firstElementChild;
            if (first == null) {
                throw Error("FLET3307", "The template '" + id + "' is empty.");
            }
            var root: Element = first;
            // An SVG root (<g>, <path>…) is written inside an <svg data-fx-svg> for the parser: the root is its child.
            if (root.hasAttribute("data-fx-svg")) {
                const inner = root.firstElementChild;
                if (inner == null) {
                    throw Error("FLET3307", "The template '" + id + "' is empty.");
                }
                root = inner;
            }
            holes.add(root);
            return holes;
        }

        export fun fx_root(h: List<Element>): Element { return h[h.length - 1]; }

        // ---- A child: a hole that is its parent's only child (sole) fills the parent; another takes its placeholder's place. ----

        export fun fx_cS(h: List<Element>, i: Int, sole: Bool, v: String): List<Element> {
            if (sole) { h[i].append(v); } else { h[i].replaceWith(document.createTextNode(v)); }
            return h;
        }
        export fun fx_cI(h: List<Element>, i: Int, sole: Bool, v: Int): List<Element> { return fx_cS(h, i, sole, str(v)); }
        export fun fx_cF(h: List<Element>, i: Int, sole: Bool, v: Float): List<Element> { return fx_cS(h, i, sole, str(v)); }
        export fun fx_cN(h: List<Element>, i: Int, sole: Bool, v: Node): List<Element> {
            if (sole) { h[i].appendChild(v); } else { h[i].replaceWith(v); }
            return h;
        }
        export fun fx_cL(h: List<Element>, i: Int, sole: Bool, v: List<Node>): List<Element> {
            const at = h[i];
            for (node in v) {
                if (sole) { at.appendChild(node); } else { at.before(node); }
            }
            if (!sole) { at.remove(); }
            return h;
        }
        export fun fx_cE(h: List<Element>, i: Int, sole: Bool, v: List<Element>): List<Element> {
            const at = h[i];
            for (node in v) {
                if (sole) { at.appendChild(node); } else { at.before(node); }
            }
            if (!sole) { at.remove(); }
            return h;
        }
        fun fx_none(h: List<Element>, i: Int, sole: Bool): List<Element> {
            if (!sole) { h[i].remove(); }
            return h;
        }
        export fun fx_cOS(h: List<Element>, i: Int, sole: Bool, v: String?): List<Element> {
            if (v == null) { return fx_none(h, i, sole); }
            const s: String = v;
            return fx_cS(h, i, sole, s);
        }
        export fun fx_cOI(h: List<Element>, i: Int, sole: Bool, v: Int?): List<Element> {
            if (v == null) { return fx_none(h, i, sole); }
            const n: Int = v;
            return fx_cS(h, i, sole, str(n));
        }
        export fun fx_cOF(h: List<Element>, i: Int, sole: Bool, v: Float?): List<Element> {
            if (v == null) { return fx_none(h, i, sole); }
            const n: Float = v;
            return fx_cS(h, i, sole, str(n));
        }
        export fun fx_cON(h: List<Element>, i: Int, sole: Bool, v: Node?): List<Element> {
            if (v == null) { return fx_none(h, i, sole); }
            const n: Node = v;
            return fx_cN(h, i, sole, n);
        }

        // ---- An attribute. ----

        export fun fx_aS(h: List<Element>, i: Int, name: String, v: String): List<Element> {
            h[i].setAttribute(name, v);
            return h;
        }
        export fun fx_aI(h: List<Element>, i: Int, name: String, v: Int): List<Element> { return fx_aS(h, i, name, str(v)); }
        export fun fx_aF(h: List<Element>, i: Int, name: String, v: Float): List<Element> { return fx_aS(h, i, name, str(v)); }
        /// A Bool: the attribute is there or not (hidden, disabled); aria-* and data-* say "true" or "false".
        export fun fx_aB(h: List<Element>, i: Int, name: String, v: Bool): List<Element> {
            if (name.startsWith("aria-") || name.startsWith("data-")) {
                if (v) { h[i].setAttribute(name, "true"); } else { h[i].setAttribute(name, "false"); }
            } else {
                h[i].toggleAttribute(name, v);
            }
            return h;
        }
        export fun fx_aY(h: List<Element>, i: Int, name: String, v: Style): List<Element> { return fx_aS(h, i, name, v.value); }
        export fun fx_aOS(h: List<Element>, i: Int, name: String, v: String?): List<Element> {
            if (v == null) {
                h[i].removeAttribute(name);
                return h;
            }
            const s: String = v;
            return fx_aS(h, i, name, s);
        }

        /// (The listener is whatever function the markup gives: addEventListener checks it.)
        export fun fx_on(h: List<Element>, i: Int, type: String, listener: Any): List<Element> {
            h[i].addEventListener(type, listener);
            return h;
        }

        export fun fx_style(h: List<Element>, i: Int, v: Map<String, String>): List<Element> {
            const style = h[i].style;
            for (property in v) { style.setProperty(property, v[property]); }
            return h;
        }

        export fun fx_value(h: List<Element>, i: Int, v: String): List<Element> {
            h[i].value = v;
            return h;
        }

        // ---- What an if shows, or nothing. ----

        export fun fx_optS(v: String): String? { return v; }
        export fun fx_optI(v: Int): Int? { return v; }
        export fun fx_optF(v: Float): Float? { return v; }
        export fun fx_optN(v: Node): Node? { return v; }
        export fun fx_optOS(v: String?): String? { return v; }
        export fun fx_optOI(v: Int?): Int? { return v; }
        export fun fx_optOF(v: Float?): Float? { return v; }
        export fun fx_optON(v: Node?): Node? { return v; }
        export fun fx_nilS(): String? { return null; }
        export fun fx_nilI(): Int? { return null; }
        export fun fx_nilF(): Float? { return null; }
        export fun fx_nilN(): Node? { return null; }

        // ---- A list of nodes: a component's children, and what a for shows. ----

        export fun fx_kids(): List<Node> {
            var nodes: List<Node> = [];
            return nodes;
        }
        export fun fx_kS(o: List<Node>, v: String): List<Node> {
            o.add(document.createTextNode(v));
            return o;
        }
        export fun fx_kI(o: List<Node>, v: Int): List<Node> { return fx_kS(o, str(v)); }
        export fun fx_kF(o: List<Node>, v: Float): List<Node> { return fx_kS(o, str(v)); }
        export fun fx_kN(o: List<Node>, v: Node): List<Node> {
            o.add(v);
            return o;
        }
        export fun fx_kL(o: List<Node>, v: List<Node>): List<Node> {
            for (node in v) { o.add(node); }
            return o;
        }
        export fun fx_kE(o: List<Node>, v: List<Element>): List<Node> {
            for (node in v) { o.add(node); }
            return o;
        }
        export fun fx_kOS(o: List<Node>, v: String?): List<Node> {
            if (v == null) { return o; }
            const s: String = v;
            return fx_kS(o, s);
        }
        export fun fx_kOI(o: List<Node>, v: Int?): List<Node> {
            if (v == null) { return o; }
            const n: Int = v;
            return fx_kS(o, str(n));
        }
        export fun fx_kOF(o: List<Node>, v: Float?): List<Node> {
            if (v == null) { return o; }
            const n: Float = v;
            return fx_kS(o, str(n));
        }
        export fun fx_kON(o: List<Node>, v: Node?): List<Node> {
            if (v == null) { return o; }
            const n: Node = v;
            o.add(n);
            return o;
        }
        /// An item of a keyed for: its element carries the key (data-key).
        export fun fx_pushE(o: List<Node>, key: String, v: Element): List<Node> {
            v.setAttribute("data-key", key);
            o.add(v);
            return o;
        }
        export fun fx_pushN(o: List<Node>, key: String, v: Node): List<Node> {
            o.add(v);
            return o;
        }
        export fun fx_pushS(o: List<Node>, key: String, v: String): List<Node> { return fx_kS(o, v); }

        // ---- Signals (LILYFRAME_FLETX_MOSS_PLAN.md §2.3): a state is a variable and a number that names it. ----
        // Reading a state while an effect or a derived value runs makes that observer depend on it; writing it
        // queues the effects that read it, which run once at the next flush (a timer of 0 ms, or flush()).

        var sg_ids = 0;
        var sg_now = 0;
        var sg_owner = 0;
        var sg_subs: Map<Int, List<Int>> = {};
        var sg_reads: Map<Int, List<Int>> = {};
        var sg_code: Map<Int, fun(): Void> = {};
        var sg_stale: Map<Int, Int> = {};
        var sg_owned: Map<Int, List<Int>> = {};
        var sg_queue: List<Int> = [];
        var sg_queued: Map<Int, Int> = {};
        var sg_timer = false;

        export fun sg_new(): Int {
            sg_ids += 1;
            return sg_ids;
        }

        fun sg_link(id: Int, observer: Int) {
            if (!sg_reads.containsKey(observer)) { return; }
            const reads = sg_reads[observer];
            if (reads.contains(id)) { return; }
            reads.add(id);
            if (!sg_subs.containsKey(id)) {
                var first: List<Int> = [];
                first.add(observer);
                sg_subs[id] = first;
            } else {
                const subs = sg_subs[id];
                subs.add(observer);
            }
        }

        /// A read of the state `id`: the running observer depends on it. Always true (it is an if's condition).
        export fun sg_t(id: Int): Bool {
            if (sg_now != 0) { sg_link(id, sg_now); }
            return true;
        }

        fun sg_mark(id: Int) {
            if (!sg_subs.containsKey(id)) { return; }
            const subs = sg_subs[id];
            var derived: List<Int> = [];
            for (observer in subs) {
                if (sg_stale.containsKey(observer)) {
                    if ((sg_stale.get(observer) ?? 0) == 0) {
                        sg_stale[observer] = 1;
                        derived.add(observer);
                    }
                } else if (!sg_queued.containsKey(observer)) {
                    sg_queued[observer] = 1;
                    sg_queue.add(observer);
                }
            }
            for (observer in derived) { sg_mark(observer); }
        }

        /// A write of the state `id`: what read it runs again at the next flush. Always true.
        export fun sg_w(id: Int): Bool {
            sg_mark(id);
            if (sg_queue.length > 0 && !sg_timer) {
                sg_timer = true;
                setTimeout(fun() { flush(); }, 0);
            }
            return true;
        }

        fun sg_clear(id: Int) {
            if (sg_reads.containsKey(id)) {
                const reads = sg_reads[id];
                for (signal in reads) {
                    if (sg_subs.containsKey(signal)) {
                        const subs = sg_subs[signal];
                        const at = subs.indexOf(id);
                        if (at >= 0) { subs.removeAt(at); }
                        if (subs.length == 0) { sg_subs.remove(signal); }
                    }
                }
                reads.clear();
            }
            if (sg_owned.containsKey(id)) {
                const owned = sg_owned[id];
                sg_owned.remove(id);
                for (child in owned) { sg_dispose(child); }
            }
        }

        /// Ends an effect or a derived value, and those made while it ran.
        export fun sg_dispose(id: Int) {
            sg_clear(id);
            sg_reads.remove(id);
            sg_code.remove(id);
            sg_stale.remove(id);
            sg_queued.remove(id);
            sg_subs.remove(id);
        }

        fun sg_own(id: Int) {
            if (sg_owner == 0) { return; }
            if (!sg_owned.containsKey(sg_owner)) {
                var first: List<Int> = [];
                first.add(id);
                sg_owned[sg_owner] = first;
            } else {
                const owned = sg_owned[sg_owner];
                owned.add(id);
            }
        }

        fun sg_run(id: Int) {
            sg_clear(id);
            if (!sg_code.containsKey(id)) { return; }
            const code = sg_code[id];
            const before = sg_now;
            const owner = sg_owner;
            sg_now = id;
            sg_owner = id;
            code();
            sg_now = before;
            sg_owner = owner;
        }

        /// Runs `code` now, and again whenever a state it read changes. An effect that read none is ended at once.
        export fun sg_effect(code: fun(): Void): Int {
            const id = sg_new();
            var reads: List<Int> = [];
            sg_reads[id] = reads;
            sg_code[id] = code;
            sg_own(id);
            sg_run(id);
            if (reads.length == 0 && !sg_owned.containsKey(id)) { sg_dispose(id); }
            return id;
        }

        /// A derived value: `code` computes it again, the first time it is read after a state it read changed.
        export fun sg_derive(id: Int, code: fun(): Void) {
            var reads: List<Int> = [];
            sg_reads[id] = reads;
            sg_code[id] = code;
            sg_stale[id] = 1;
            sg_own(id);
        }

        /// A read of the derived value `id`: computed again first when it is stale. Always true.
        export fun sg_d(id: Int): Bool {
            if ((sg_stale.get(id) ?? 0) == 1) {
                sg_stale[id] = 0;
                sg_run(id);
            }
            if (sg_now != 0) { sg_link(id, sg_now); }
            return true;
        }

        /// Runs the effects whose states changed, until none is left. A write schedules it; call it to see the page
        /// changed at once.
        export fun flush() {
            sg_timer = false;
            sg_now = 0;
            sg_owner = 0;
            var rounds = 0;
            while (sg_queue.length > 0) {
                rounds += 1;
                if (rounds > 1000) {
                    sg_queue.clear();
                    sg_queued.clear();
                    throw Error("FLET3308", "Effects keep writing the state they read: 1000 rounds in one flush.");
                }
                const batch = sg_queue;
                var next: List<Int> = [];
                sg_queue = next;
                for (effect in batch) {
                    sg_queued.remove(effect);
                    if (sg_code.containsKey(effect)) { sg_run(effect); }
                }
            }
        }

        /// A component runs without an observer: what it reads outside its markup makes nothing depend on it.
        export fun sg_off(): Int {
            const before = sg_now;
            sg_now = 0;
            return before;
        }
        export fun sg_onN(before: Int, v: Node): Node {
            sg_now = before;
            return v;
        }
        export fun sg_onE(before: Int, v: Element): Element {
            sg_now = before;
            return v;
        }

        // ---- Holes that follow the states they read: each is an effect that rewrites its own node. ----

        fun fx_textAt(h: List<Element>, i: Int, sole: Bool): Text {
            const text = document.createTextNode("");
            if (sole) { h[i].appendChild(text); } else { h[i].replaceWith(text); }
            return text;
        }
        export fun fx_rS(h: List<Element>, i: Int, sole: Bool, f: fun(): String): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: String = f();
                text.data = v;
            });
            return h;
        }
        export fun fx_rI(h: List<Element>, i: Int, sole: Bool, f: fun(): Int): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: Int = f();
                text.data = str(v);
            });
            return h;
        }
        export fun fx_rF(h: List<Element>, i: Int, sole: Bool, f: fun(): Float): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: Float = f();
                text.data = str(v);
            });
            return h;
        }
        export fun fx_rOS(h: List<Element>, i: Int, sole: Bool, f: fun(): String?): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: String? = f();
                text.data = v ?? "";
            });
            return h;
        }
        export fun fx_rOI(h: List<Element>, i: Int, sole: Bool, f: fun(): Int?): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: Int? = f();
                if (v == null) { text.data = ""; } else { text.data = str(v); }
            });
            return h;
        }
        export fun fx_rOF(h: List<Element>, i: Int, sole: Bool, f: fun(): Float?): List<Element> {
            const text = fx_textAt(h, i, sole);
            sg_effect(fun(): Void {
                const v: Float? = f();
                if (v == null) { text.data = ""; } else { text.data = str(v); }
            });
            return h;
        }

        /// The nodes a hole shows, replaced when the effect runs again: in a parent of its own (sole), or before
        /// the placeholder, which stays as the place.
        fun fx_region(at: Element, sole: Bool, make: fun(List<Node>): Void) {
            var shown: List<Node> = [];
            sg_effect(fun(): Void {
                var next: List<Node> = [];
                make(next);
                for (node in shown) { node.remove(); }
                shown.clear();
                for (node in next) {
                    if (sole) { at.appendChild(node); } else { at.before(node); }
                    shown.add(node);
                }
            });
        }
        export fun fx_rN(h: List<Element>, i: Int, sole: Bool, f: fun(): Node): List<Element> {
            fx_region(h[i], sole, fun(out: List<Node>): Void {
                const v: Node = f();
                out.add(v);
            });
            return h;
        }
        export fun fx_rON(h: List<Element>, i: Int, sole: Bool, f: fun(): Node?): List<Element> {
            fx_region(h[i], sole, fun(out: List<Node>): Void {
                const v: Node? = f();
                fx_kON(out, v);
            });
            return h;
        }
        export fun fx_rL(h: List<Element>, i: Int, sole: Bool, f: fun(List<Node>): Void): List<Element> {
            fx_region(h[i], sole, f);
            return h;
        }
        export fun fx_rE(h: List<Element>, i: Int, sole: Bool, f: fun(List<Node>): Void): List<Element> {
            fx_region(h[i], sole, f);
            return h;
        }

        // ---- Holes among a component's children that follow the states they read: the list the component receives
        // holds a text it rewrites, or a placeholder its nodes stay before. ----

        export fun fx_qS(o: List<Node>, f: fun(): String): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: String = f();
                text.data = v;
            });
            return o;
        }
        export fun fx_qI(o: List<Node>, f: fun(): Int): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: Int = f();
                text.data = str(v);
            });
            return o;
        }
        export fun fx_qF(o: List<Node>, f: fun(): Float): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: Float = f();
                text.data = str(v);
            });
            return o;
        }
        export fun fx_qOS(o: List<Node>, f: fun(): String?): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: String? = f();
                text.data = v ?? "";
            });
            return o;
        }
        export fun fx_qOI(o: List<Node>, f: fun(): Int?): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: Int? = f();
                if (v == null) { text.data = ""; } else { text.data = str(v); }
            });
            return o;
        }
        export fun fx_qOF(o: List<Node>, f: fun(): Float?): List<Node> {
            const text = document.createTextNode("");
            o.add(text);
            sg_effect(fun(): Void {
                const v: Float? = f();
                if (v == null) { text.data = ""; } else { text.data = str(v); }
            });
            return o;
        }

        /// The nodes a hole among a component's children shows: the first time in the list, before the placeholder
        /// that follows them there; then, the list's nodes placed by the component, replaced before the placeholder.
        fun fx_qRegion(o: List<Node>, make: fun(List<Node>): Void): List<Node> {
            const at = document.createElement("template");
            at.setAttribute("data-fx", "");
            var shown: List<Node> = [];
            var first: List<Bool> = [true];
            sg_effect(fun(): Void {
                var next: List<Node> = [];
                make(next);
                for (node in shown) { node.remove(); }
                shown.clear();
                for (node in next) {
                    if (first.length > 0) { o.add(node); } else { at.before(node); }
                    shown.add(node);
                }
                first.clear();
            });
            o.add(at);
            return o;
        }
        export fun fx_qN(o: List<Node>, f: fun(): Node): List<Node> {
            return fx_qRegion(o, fun(out: List<Node>): Void {
                const v: Node = f();
                out.add(v);
            });
        }
        export fun fx_qON(o: List<Node>, f: fun(): Node?): List<Node> {
            return fx_qRegion(o, fun(out: List<Node>): Void {
                const v: Node? = f();
                fx_kON(out, v);
            });
        }
        export fun fx_qL(o: List<Node>, f: fun(List<Node>): Void): List<Node> { return fx_qRegion(o, f); }
        export fun fx_qE(o: List<Node>, f: fun(List<Node>): Void): List<Node> { return fx_qRegion(o, f); }

        /// What a list hole that follows a state shows, put in the list its region gives (a function value's result in the
        /// C backend has no type a list could be read as: the list is filled instead).
        export fun fx_fillL(out: List<Node>, v: List<Node>) { for (node in v) { out.add(node); } }
        export fun fx_fillE(out: List<Node>, v: List<Element>) { for (node in v) { out.add(node); } }

        /// An element whose holes are filled by statements: `make` puts its root in the list.
        export fun fx_build(make: fun(List<Element>): Void): Element {
            var made: List<Element> = [];
            make(made);
            return made[0];
        }

        export fun fx_bS(h: List<Element>, i: Int, name: String, f: fun(): String): List<Element> {
            sg_effect(fun(): Void {
                const v: String = f();
                fx_aS(h, i, name, v);
            });
            return h;
        }
        export fun fx_bI(h: List<Element>, i: Int, name: String, f: fun(): Int): List<Element> {
            sg_effect(fun(): Void {
                const v: Int = f();
                fx_aI(h, i, name, v);
            });
            return h;
        }
        export fun fx_bF(h: List<Element>, i: Int, name: String, f: fun(): Float): List<Element> {
            sg_effect(fun(): Void {
                const v: Float = f();
                fx_aF(h, i, name, v);
            });
            return h;
        }
        export fun fx_bB(h: List<Element>, i: Int, name: String, f: fun(): Bool): List<Element> {
            sg_effect(fun(): Void {
                const v: Bool = f();
                fx_aB(h, i, name, v);
            });
            return h;
        }
        export fun fx_bOS(h: List<Element>, i: Int, name: String, f: fun(): String?): List<Element> {
            sg_effect(fun(): Void {
                const v: String? = f();
                fx_aOS(h, i, name, v);
            });
            return h;
        }

        // ---- A for: each item's nodes kept by its key while the item is unchanged (the list reconciled, §2.3). ----
        // The markup lists its items into two maps, in order: key to what the item is (str of the item: a change
        // renders it again), and key to the function that renders it.

        // A for lists its items into what it is given: the keys in order, each key's mark (the item's str: a change renders
        // it again), and the function that renders it, kept here by the list's id and the key. (The C backend takes neither
        // a map of functions as a function value's parameter nor a key read by iterating a map: hence these three.)
        var fx_renders: Map<String, fun(): Node> = {};

        export fun fx_item(list: Int, keys: List<String>, marks: Map<String, String>, key: String, mark: String, render: fun(): Node) {
            if (marks.containsKey(key)) {
                throw Error("FLET3305", "Two items of a for have the key '" + key + "'.");
            }
            keys.add(key);
            marks[key] = mark;
            fx_renders[str(list) + "\n" + key] = render;
        }

        fun fx_render(list: Int, key: String): Node {
            const at = str(list) + "\n" + key;
            if (!fx_renders.containsKey(at)) {
                throw Error("FLET3305", "A for lost the item '" + key + "'.");
            }
            const render = fx_renders[at];
            const node: Node = render();
            return node;
        }

        /// Forgets the renderers of a list's keys.
        fun fx_forget(list: Int, keys: List<String>) {
            for (key in keys) { fx_renders.remove(str(list) + "\n" + key); }
        }

        /// The longest run of kept items already in order: the others are the ones moved.
        fun fx_stay(at: List<Int>): List<Bool> {
            var stay: List<Bool> = [];
            var tails: List<Int> = [];
            var previous: List<Int> = [];
            for (value in at) {
                stay.add(false);
                previous.add(-1);
            }
            var i = 0;
            while (i < at.length) {
                const value = at[i];
                if (value >= 0) {
                    var low = 0;
                    var high = tails.length;
                    while (low < high) {
                        const middle = (low + high) / 2;
                        if (at[tails[middle]] < value) { low = middle + 1; } else { high = middle; }
                    }
                    if (low > 0) { previous[i] = tails[low - 1]; }
                    if (low == tails.length) { tails.add(i); } else { tails[low] = i; }
                }
                i += 1;
            }
            if (tails.length > 0) {
                var j = tails[tails.length - 1];
                while (j >= 0) {
                    stay[j] = true;
                    j = previous[j];
                }
            }
            return stay;
        }

        /// Shows the items once: no state is read to list them.
        export fun fx_each(h: List<Element>, i: Int, sole: Bool, make: fun(Int, List<String>, Map<String, String>): Void): List<Element> {
            const list = sg_new();
            var keys: List<String> = [];
            var marks: Map<String, String> = {};
            make(list, keys, marks);
            const at = h[i];
            for (key in keys) {
                const node = fx_render(list, key);
                if (sole) { at.appendChild(node); } else { at.before(node); }
            }
            fx_forget(list, keys);
            if (!sole) { at.remove(); }
            return h;
        }

        /// The items' nodes, rendered once: a for among a component's children.
        export fun fx_list(make: fun(Int, List<String>, Map<String, String>): Void): List<Node> {
            const list = sg_new();
            var keys: List<String> = [];
            var marks: Map<String, String> = {};
            make(list, keys, marks);
            var nodes: List<Node> = [];
            for (key in keys) { nodes.add(fx_render(list, key)); }
            fx_forget(list, keys);
            return nodes;
        }

        /// Shows the items and follows the states read to list them: by key, a new item is rendered, a changed
        /// one rendered again, a gone one removed, the others keep their nodes and only those out of order move.
        export fun fx_eachR(h: List<Element>, i: Int, sole: Bool, make: fun(Int, List<String>, Map<String, String>): Void): List<Element> {
            const at = h[i];
            const list = sg_new();
            var keys: List<String> = [];
            var nodes: Map<String, Node> = {};
            var marks: Map<String, String> = {};
            var owners: Map<String, Int> = {};
            // The items' effects are owned by this holder, not by the effect that lists them: listing again ends the
            // effects it made, and a kept item keeps its own. The holder ends with what owns the list.
            const holder = sg_new();
            sg_own(holder);
            sg_effect(fun(): Void {
                var order: List<String> = [];
                var given: Map<String, String> = {};
                make(list, order, given);
                var oldAt: Map<String, Int> = {};
                var position = 0;
                for (key in keys) {
                    oldAt[key] = position;
                    position += 1;
                }
                var places: List<Int> = [];
                for (key in order) {
                    const mark = given.get(key) ?? "";
                    const before = nodes.get(key);
                    if (before != null && (marks.get(key) ?? "") == mark) {
                        places.add(oldAt.get(key) ?? -1);
                    } else {
                        // Rendered with no observer, and owned apart: an item's own effects end with the item.
                        if (owners.containsKey(key)) { sg_dispose(owners.get(key) ?? 0); }
                        var made: List<Node> = [];
                        const listing = sg_owner;
                        sg_owner = holder;
                        const item: String = key;
                        const owner = sg_effect(fun(): Void {
                            const reading = sg_off();
                            made.add(fx_render(list, item));
                            sg_now = reading;
                        });
                        sg_owner = listing;
                        owners[key] = owner;
                        if (before != null) {
                            const old: Node = before;
                            old.remove();
                        }
                        nodes[key] = made[0];
                        marks[key] = mark;
                        places.add(-1);
                    }
                }
                for (key in keys) {
                    if (!given.containsKey(key)) {
                        const gone = nodes.get(key);
                        if (gone != null) {
                            const old: Node = gone;
                            old.remove();
                        }
                        if (owners.containsKey(key)) { sg_dispose(owners.get(key) ?? 0); }
                        nodes.remove(key);
                        marks.remove(key);
                        owners.remove(key);
                        fx_renders.remove(str(list) + "\n" + key);
                    }
                }
                // From the last to the first, each node not staying is put before the one after it.
                const stay = fx_stay(places);
                var index = order.length - 1;
                var after: Node? = null;
                while (index >= 0) {
                    const moving = nodes.get(order[index]);
                    if (moving != null) {
                        const node: Node = moving;
                        if (!stay[index]) { fx_place(at, sole, node, after); }
                        after = node;
                    }
                    index -= 1;
                }
                keys = order;
            });
            return h;
        }

        /// Puts a node before another of the same for, or last: at the parent's end (sole), else before the placeholder.
        fun fx_place(at: Element, sole: Bool, node: Node, after: Node?) {
            if (sole) {
                at.insertBefore(node, after);
            } else if (after == null) {
                at.before(node);
            } else {
                const parent = at.parentElement;
                if (parent != null) {
                    const p: Element = parent;
                    p.insertBefore(node, after);
                }
            }
        }

        /// What a for's item shows, as a node.
        export fun fx_nodeN(v: Node): Node { return v; }
        export fun fx_nodeS(v: String): Node { return document.createTextNode(v); }
        export fun fx_nodeI(v: Int): Node { return document.createTextNode(str(v)); }
        export fun fx_nodeF(v: Float): Node { return document.createTextNode(str(v)); }
        """;
}
