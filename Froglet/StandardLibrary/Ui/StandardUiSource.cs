namespace Froglet.StandardLibrary.Ui;

/// <summary>
/// std.ui: the Froglet a <c>.fletx</c> file's markup compiles to, and the <c>Style</c> a MOSS module's styles are
/// (LILYFRAME_FLETX_MOSS_PLAN.md §2.2, §3.1). It is ordinary Froglet over std.dom, so the web build and the C
/// backend run the same code; the compiler knows the module by name wherever std.dom is.
/// </summary>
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
            const root: Element = first;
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

        export fun fx_on(h: List<Element>, i: Int, type: String, listener: fun(Event)): List<Element> {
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

        """;
}
