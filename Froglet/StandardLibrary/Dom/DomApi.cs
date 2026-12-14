using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Dom;

/// <summary>What one entry of <see cref="DomApi"/> is in Froglet source.</summary>
public enum DomMemberKind
{
    /// <summary>A name read without parentheses: <c>document</c>, <c>window</c>, <c>console</c>.</summary>
    Global,

    /// <summary>A function of the module: <c>setTimeout(f, 10)</c>.</summary>
    Function,

    /// <summary>A property read: <c>element.textContent</c>.</summary>
    Get,

    /// <summary>A property write: <c>element.textContent = "…"</c>.</summary>
    Set,

    /// <summary>A method: <c>element.append(child)</c>.</summary>
    Method
}

/// <summary>One parameter of a DOM member: its Froglet name and type.</summary>
public sealed record DomParameter(string Name, string Type, bool Optional = false);

/// <summary>
/// One member of std.dom: where it is (<paramref name="Type"/>, <paramref name="Name"/>, <paramref name="Kind"/>), its
/// Froglet signature, the host operation it is natively (<paramref name="Op"/>, the <c>op</c> of a
/// <c>FrogletDomCall</c>; 0 when it needs no host call) and the JavaScript it is on the web (<paramref name="Js"/>:
/// <c>$0</c> is the receiver, <c>$1</c>… the arguments; for a function, <c>$1</c> is its first argument too).
/// </summary>
public sealed record DomMember(
    string Type,
    string Name,
    DomMemberKind Kind,
    int Op,
    string Return,
    DomParameter[] Parameters,
    string Js,
    string Summary)
{
    /// <summary>The flat native the compiler calls for this member (FletModuleBuilder, BytecodeCompiler.TryGetFlatNative).</summary>
    public string FlatName => Kind switch
    {
        DomMemberKind.Global or DomMemberKind.Function => Name,
        DomMemberKind.Set => "$" + Type + "." + Name + "=",
        _ => "$" + Type + "." + Name
    };

    /// <summary>The flat native's arguments: the receiver first for a member of a type.</summary>
    public int FlatArity => Parameters.Length + (Kind is DomMemberKind.Global or DomMemberKind.Function ? 0 : 1);

    /// <summary>How many of the parameters a call must give (the others are optional, at the end).</summary>
    public int RequiredParameters => Parameters.Count(parameter => !parameter.Optional);
}

/// <summary>
/// std.dom's members, the one table from which the module is registered (<see cref="StandardDomModule"/>), the C
/// backend's host calls are generated (FletCDom) and the web build's JavaScript is chosen (Froglet.Js). Names and
/// behaviour are the web's (LILYFRAME_PLAN.md: the web API keeps the web's names).
/// </summary>
public static class DomApi
{
    /// <summary>The module's name: <c>include std.dom;</c>.</summary>
    public const string ModuleName = "std.dom";

    /// <summary>The handle types and the tag each carries natively (FrogletValue.auxiliary of a FROGLET_HANDLE).</summary>
    public static readonly IReadOnlyDictionary<string, int> Types = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Document"] = 1,
        ["Element"] = 2,
        ["Event"] = 3,
        ["DOMTokenList"] = 4,
        ["CSSStyleDeclaration"] = 5,
        ["Window"] = 6,
        ["Console"] = 7,
        // (8 is std.json's Json natively: FletCDom.JsonTag.)
        ["Text"] = 9,
        ["DocumentFragment"] = 10,
        ["Node"] = 11,
        ["DOMStringMap"] = 12,
        // (A DOMRect is its element natively: each of its members asks the host for the element's box as drawn.)
        ["DOMRect"] = 13,
        ["History"] = 14,
        ["Location"] = 15
    };

    /// <summary>The types whose values a <c>Node</c> parameter takes (natively: their tags).</summary>
    public static readonly IReadOnlyList<string> NodeTypes = ["Element", "Text", "DocumentFragment"];

    /// <summary>
    /// <c>bind(element, value)</c>: the compiler encodes the value as JSON (FletDomSynthesis) and calls this host
    /// operation with the element and the text; it fills the element's <c>data-text</c>, <c>data-attr-*</c>,
    /// <c>data-class-*</c> and <c>data-show</c> attributes from it (Docs/froglet/dom.md).
    /// </summary>
    public const string BindJsonName = "__bindJson";

    /// <summary>A String that names a node for as long as it lives, without a host call (dom.list's state).</summary>
    public const string NodeKeyName = "__nodeKey";

    /// <summary>
    /// The global <c>history</c>; <c>location</c> is the next, then History's pushState, replaceState, back, length,
    /// state, Location's pathname, search, hash, href and Event.state, then Location's hash setter and Event's oldURL
    /// and newURL (c-abi.md). 180 to 183 are std.trace's, 190, 191 and 192 std.system's, std.project's and std.unbound's.
    /// </summary>
    public const int OpHistory = 200;

    /// <summary>The host operation of <see cref="BindJsonName"/>.</summary>
    public const int OpBind = 170;

    /// <summary>append(String) and prepend(String): a text node made and put in one host call.</summary>
    public const int OpAppendText = 160;

    /// <summary>A page call on a null receiver (an element getElementById did not find).</summary>
    public const string NullReceiverCode = "FLET3304";

    /// <summary>A page call the host refuses: an event handler attribute, a script URL, a script element, a bound.</summary>
    public const string RefusedCode = "FLET3305";

    /// <summary>More timers at once than a page may have.</summary>
    public const string TimerBoundCode = "FLET3306";

    /// <summary>
    /// A DOMRect's left (and x); top (and y), width, height, right and bottom are the next five. The host answers each
    /// from the element's box as drawn when it is read (a browser's DOMRect keeps the box getBoundingClientRect saw).
    /// </summary>
    public const int OpRectLeft = 142;

    /// <summary>Host operations that are not one member's: a listener's removal is the logic's own bookkeeping.</summary>
    public const int OpLog = 150;

    private static DomParameter P(string name, string type) => new(name, type);

    private static readonly DomParameter[] None = [];

    private static IEnumerable<DomMember> Property(string type, string name, int getOp, int setOp, string valueType,
        string jsGet, string? jsSet, string summary)
    {
        yield return new DomMember(type, name, DomMemberKind.Get, getOp, valueType, None, jsGet, summary);
        if (jsSet is not null)
            yield return new DomMember(type, name, DomMemberKind.Set, setOp, valueType, [P("value", valueType)], jsSet, summary);
    }

    private static DomMember Method(string type, string name, int op, string returns, DomParameter[] parameters,
        string js, string summary) => new(type, name, DomMemberKind.Method, op, returns, parameters, js, summary);

    private static IEnumerable<DomMember> Listeners(string type) =>
    [
        Method(type, "addEventListener", 30, "Void", [P("type", "String"), P("listener", "Any")],
            "$fl.on($0,$1,$2)", "Calls the listener, a fun(e: Event), for each event of this type on this node."),
        Method(type, "removeEventListener", 31, "Void", [P("type", "String"), P("listener", "Any")],
            "$fl.off($0,$1,$2)", "Stops calling the listener for this type, if it was added.")
    ];

    /// <summary>Every member, in a fixed order.</summary>
    public static readonly IReadOnlyList<DomMember> Members = Build();

    private static List<DomMember> Build()
    {
        List<DomMember> members =
        [
            new("", "document", DomMemberKind.Global, 1, "Document", None, "document", "The page's document."),
            new("", "window", DomMemberKind.Global, 7, "Window", None, "window", "The page's window."),
            new("", "console", DomMemberKind.Global, 0, "Console", None, "console", "The page's console."),
            new("", "history", DomMemberKind.Global, OpHistory, "History", None, "history",
                "The page's session history: pushState, replaceState, back; a popstate event on window when it moves."),
            new("", "location", DomMemberKind.Global, OpHistory + 1, "Location", None, "location",
                "The page's address: pathname, search, hash, href."),
            new("", "setTimeout", DomMemberKind.Function, 2, "Int", [P("callback", "Any"), P("ms", "Int")],
                "$fl.timer($1,$2,false)", "Calls the callback, a fun(), once after ms milliseconds; answers its id."),
            new("", "setInterval", DomMemberKind.Function, 3, "Int", [P("callback", "Any"), P("ms", "Int")],
                "$fl.timer($1,$2,true)", "Calls the callback, a fun(), every ms milliseconds; answers its id."),
            new("", "clearTimeout", DomMemberKind.Function, 4, "Void", [P("id", "Int")],
                "$fl.clear($1)", "Cancels a timer set by setTimeout."),
            new("", "clearInterval", DomMemberKind.Function, 4, "Void", [P("id", "Int")],
                "$fl.clear($1)", "Cancels a timer set by setInterval."),
            new("", "send", DomMemberKind.Function, 5, "Void", [P("channel", "String"), P("payload", "String")],
                "$fl.send($1,$2)", "Sends a message to the host on a channel (an app's main process, or the console)."),
            new("", "onMessage", DomMemberKind.Function, 6, "Void", [P("listener", "Any")],
                "$fl.onMessage($1)", "Calls the listener, a fun(channel: String, payload: String), for each message the host sends the page."),
            new("", "bind", DomMemberKind.Function, 0, "Void", [P("element", "Element"), P("value", "Any")],
                "", "Fills the element's data-text, data-attr-*, data-class-* and data-show attributes, and its descendants', from a record, a Map<String, …> or a Json."),
            new("", "list", DomMemberKind.Function, 0, "Void",
                [P("parent", "Element"), P("items", "Any"), P("key", "Any"), P("render", "Any")],
                "", "Makes the parent's children the items' elements, in order, by key: renders the new and the changed items, removes the gone ones, moves the others, keeps their nodes."),
            new("", BindJsonName, DomMemberKind.Function, OpBind, "Void", [P("element", "Element"), P("json", "String")],
                "$fg($1,$2)", "bind's host call: the value as JSON text."),
            new("", NodeKeyName, DomMemberKind.Function, 0, "String", [P("node", "Element")],
                "$fl.key($1)", "A String naming the node while it lives."),

            Method("Document", "getElementById", 10, "Element?", [P("id", "String")],
                "$0.getElementById($1)", "The element with this id, or null."),
            Method("Document", "querySelector", 11, "Element?", [P("selectors", "String")],
                "$0.querySelector($1)", "The first element the selectors match, or null."),
            Method("Document", "querySelectorAll", 12, "List<Element>", [P("selectors", "String")],
                "Array.from($0.querySelectorAll($1))", "Every element the selectors match, in the document's order."),
            Method("Document", "createElement", 13, "Element", [P("tagName", "String")],
                "$fl.create($0,$1)", "A new element, not in the page yet (script, frame and plug-in elements are refused)."),
            Method("Document", "createTextNode", 19, "Text", [P("data", "String")],
                "$0.createTextNode($1)", "A new text node, not in the page yet."),
            Method("Document", "createDocumentFragment", 20, "DocumentFragment", None,
                "$0.createDocumentFragment()", "A new empty fragment, to fill and put in the page at once."),
            .. Property("Document", "body", 14, 0, "Element", "$0.body", null, "The body element."),
            .. Property("Document", "documentElement", 15, 0, "Element", "$0.documentElement", null, "The root element."),
            .. Property("Document", "title", 16, 17, "String", "$0.title", "($0.title=$1)", "The page's title."),
            .. Property("Document", "activeElement", 18, 0, "Element?", "$fl.active($0)", null,
                "The element that has the focus, or null."),
            .. Listeners("Document"),

            .. Property("Element", "textContent", 40, 41, "String", "$0.textContent", "$fl.text($0,$1)",
                "The text of the element and its descendants; setting it replaces the children with that text."),
            .. Property("Element", "id", 42, 43, "String", "$0.id", "($0.id=$1)", "The element's id."),
            .. Property("Element", "className", 44, 45, "String", "$0.className", "($0.className=$1)",
                "The element's class attribute."),
            .. Property("Element", "tagName", 46, 0, "String", "$0.tagName", null, "The element's tag, in upper case for HTML."),
            Method("Element", "getAttribute", 47, "String?", [P("name", "String")],
                "$0.getAttribute($1)", "The attribute's value, or null."),
            Method("Element", "setAttribute", 48, "Void", [P("name", "String"), P("value", "String")],
                "$fl.setAttribute($0,$1,$2)", "Sets an attribute (event handler attributes and script URLs are refused)."),
            Method("Element", "removeAttribute", 49, "Void", [P("name", "String")],
                "$0.removeAttribute($1)", "Removes an attribute."),
            Method("Element", "hasAttribute", 50, "Bool", [P("name", "String")],
                "$0.hasAttribute($1)", "Whether the element has the attribute."),
            Method("Element", "toggleAttribute", 51, "Bool", [P("name", "String"), new("force", "Bool", true)],
                "$fl.toggleAttribute($0,$1,$2)", "Adds the (empty) attribute when it is absent (or force is true), removes it otherwise; answers whether it is there."),
            .. Property("Element", "classList", 0, 0, "DOMTokenList", "$0.classList", null, "The element's classes."),
            .. Property("Element", "style", 0, 0, "CSSStyleDeclaration", "$0.style", null, "The element's inline style."),
            Method("Element", "append", 52, "Void", [P("node", "Any")], "$fl.append($0,$1)",
                "Puts the node (an Element, a Text, a fragment's children) or a String's text at the end of the element's children."),
            Method("Element", "appendChild", 52, "Node", [P("node", "Node")], "$fl.appendChild($0,$1)",
                "Puts the node at the end of the element's children; answers it."),
            Method("Element", "prepend", 53, "Void", [P("node", "Any")], "$fl.prepend($0,$1)",
                "Puts the node (an Element, a Text, a fragment's children) or a String's text first among the element's children."),
            Method("Element", "remove", 54, "Void", None, "$0.remove()", "Takes the element out of its parent."),
            Method("Element", "replaceChildren", 55, "Void", None, "$fl.empty($0)", "Removes every child."),
            Method("Element", "insertBefore", 56, "Node", [P("node", "Node"), P("child", "Node?")],
                "$fl.insertBefore($0,$1,$2)", "Puts the node before the child (at the end when the child is null); answers it."),
            Method("Element", "replaceWith", 57, "Void", [P("node", "Node")], "$fl.replaceWith($0,$1)",
                "Puts the node where the element is, and takes the element out."),
            Method("Element", "before", 58, "Void", [P("node", "Node")], "$fl.before($0,$1)",
                "Puts the node just before the element."),
            Method("Element", "after", 59, "Void", [P("node", "Node")], "$fl.after($0,$1)",
                "Puts the node just after the element."),
            Method("Element", "querySelector", 60, "Element?", [P("selectors", "String")],
                "$0.querySelector($1)", "The first descendant the selectors match, or null."),
            Method("Element", "querySelectorAll", 61, "List<Element>", [P("selectors", "String")],
                "Array.from($0.querySelectorAll($1))", "Every descendant the selectors match."),
            Method("Element", "closest", 62, "Element?", [P("selectors", "String")],
                "$fl.closest($0,$1)", "The element itself or its nearest ancestor the selectors match, or null."),
            Method("Element", "matches", 63, "Bool", [P("selectors", "String")],
                "$fl.matches($0,$1)", "Whether the selectors match the element."),
            .. Property("Element", "parentElement", 64, 0, "Element?", "$0.parentElement", null, "The parent element, or null."),
            .. Property("Element", "children", 65, 0, "List<Element>", "Array.from($0.children)", null, "The child elements."),
            .. Property("Element", "firstElementChild", 66, 0, "Element?", "$0.firstElementChild", null, "The first child element."),
            .. Property("Element", "lastElementChild", 67, 0, "Element?", "$0.lastElementChild", null, "The last child element."),
            .. Property("Element", "nextElementSibling", 68, 0, "Element?", "$0.nextElementSibling", null, "The next sibling element."),
            .. Property("Element", "previousElementSibling", 69, 0, "Element?", "$0.previousElementSibling", null,
                "The previous sibling element."),
            .. Property("Element", "childElementCount", 70, 0, "Int", "$0.childElementCount", null, "How many child elements."),
            Method("Element", "cloneNode", 71, "Element", [P("deep", "Bool")], "$0.cloneNode($1)",
                "A copy of the element, with its descendants when deep (listeners are not copied)."),
            .. Property("Element", "content", 72, 0, "DocumentFragment", "$fl.content($0)", null,
                "A template's contents, a fragment to clone (cloneNode(true)) and append."),
            .. Property("Element", "dataset", 0, 0, "DOMStringMap", "$0", null,
                "The element's data-* attributes by their names in camel case (data-row-id is rowId)."),
            .. Property("Element", "value", 73, 74, "String", "$fl.value($0)", "$fl.setValue($0,$1)",
                "An input's, a textarea's or a select's value."),
            .. Property("Element", "checked", 75, 76, "Bool", "($0.checked===true)", "($0.checked=$1)",
                "Whether a checkbox or a radio button is checked."),
            .. Property("Element", "disabled", 77, 78, "Bool", "$0.hasAttribute(\"disabled\")",
                "$fl.flag($0,\"disabled\",$1)", "Whether the element has the disabled attribute."),
            .. Property("Element", "hidden", 79, 80, "Bool", "$0.hasAttribute(\"hidden\")",
                "$fl.flag($0,\"hidden\",$1)", "Whether the element has the hidden attribute."),
            Method("Element", "focus", 81, "Void", None, "$fl.focus($0)", "Gives the element the focus."),
            Method("Element", "blur", 82, "Void", None, "$fl.blur($0)", "Takes the focus from the element."),
            Method("Element", "scrollIntoView", 83, "Void", None, "$0.scrollIntoView({block:\"nearest\",inline:\"nearest\"})",
                "Scrolls what scrolls around the element so that it is in sight, by the nearest edge."),
            .. Property("Element", "scrollTop", 84, 85, "Int", "Math.round($0.scrollTop)", "($0.scrollTop=$1)",
                "How far the element is scrolled down, in CSS pixels."),
            .. Property("Element", "scrollLeft", 86, 87, "Int", "Math.round($0.scrollLeft)", "($0.scrollLeft=$1)",
                "How far the element is scrolled right, in CSS pixels."),
            .. Property("Element", "clientWidth", 89, 0, "Int", "$0.clientWidth", null,
                "The element's inner width in CSS pixels (0 where the host does not lay it out yet)."),
            .. Property("Element", "clientHeight", 90, 0, "Int", "$0.clientHeight", null,
                "The element's inner height in CSS pixels (0 where the host does not lay it out yet)."),
            .. Property("Element", "offsetLeft", 91, 0, "Int", "Math.round($0.offsetLeft??0)", null,
                "The element's border box's left edge from its offset parent's, in CSS pixels (0 where not laid out)."),
            .. Property("Element", "offsetTop", 92, 0, "Int", "Math.round($0.offsetTop??0)", null,
                "The element's border box's top edge from its offset parent's, in CSS pixels (0 where not laid out)."),
            .. Property("Element", "offsetWidth", 93, 0, "Int", "Math.round($0.offsetWidth??0)", null,
                "The element's border box's width in CSS pixels (0 where not laid out)."),
            .. Property("Element", "offsetHeight", 94, 0, "Int", "Math.round($0.offsetHeight??0)", null,
                "The element's border box's height in CSS pixels (0 where not laid out)."),
            Method("Element", "getBoundingClientRect", 0, "DOMRect", None, "$0.getBoundingClientRect()",
                "The element's border box as drawn (its transforms applied), in the viewport's CSS pixels."),
            .. Property("DOMRect", "left", OpRectLeft, 0, "Int", "Math.round($0.left)", null,
                "The box's left edge from the viewport's, rounded to a CSS pixel (0 where not laid out)."),
            .. Property("DOMRect", "x", OpRectLeft, 0, "Int", "Math.round($0.x)", null, "The box's left edge: left."),
            .. Property("DOMRect", "top", OpRectLeft + 1, 0, "Int", "Math.round($0.top)", null,
                "The box's top edge from the viewport's, rounded to a CSS pixel (0 where not laid out)."),
            .. Property("DOMRect", "y", OpRectLeft + 1, 0, "Int", "Math.round($0.y)", null, "The box's top edge: top."),
            .. Property("DOMRect", "width", OpRectLeft + 2, 0, "Int", "Math.round($0.width)", null, "The box's width."),
            .. Property("DOMRect", "height", OpRectLeft + 3, 0, "Int", "Math.round($0.height)", null, "The box's height."),
            .. Property("DOMRect", "right", OpRectLeft + 4, 0, "Int", "Math.round($0.right)", null,
                "The box's right edge from the viewport's left one."),
            .. Property("DOMRect", "bottom", OpRectLeft + 5, 0, "Int", "Math.round($0.bottom)", null,
                "The box's bottom edge from the viewport's top one."),
            .. Listeners("Element"),

            Method("DOMTokenList", "add", 100, "Void", [P("token", "String")], "$0.add($1)", "Adds the class."),
            Method("DOMTokenList", "remove", 101, "Void", [P("token", "String")], "$0.remove($1)", "Removes the class."),
            Method("DOMTokenList", "toggle", 102, "Bool", [P("token", "String"), new("force", "Bool", true)],
                "$0.toggle($1,$2)", "Adds the class when it is absent (or force is true), removes it otherwise; answers whether it is there."),
            Method("DOMTokenList", "contains", 103, "Bool", [P("token", "String")], "$0.contains($1)",
                "Whether the element has the class."),
            Method("DOMTokenList", "replace", 104, "Bool", [P("token", "String"), P("newToken", "String")],
                "$0.replace($1,$2)", "Replaces a class by another; answers whether it was there."),

            Method("DOMStringMap", "get", 165, "String?", [P("name", "String")], "$fl.dget($0,$1)",
                "The data-* attribute of this camel-case name (rowId reads data-row-id), or null."),
            Method("DOMStringMap", "set", 166, "Void", [P("name", "String"), P("value", "String")], "$fl.dset($0,$1,$2)",
                "Sets the data-* attribute of this camel-case name."),
            Method("DOMStringMap", "delete", 167, "Void", [P("name", "String")], "$fl.ddel($0,$1)",
                "Removes the data-* attribute of this camel-case name."),
            Method("DOMStringMap", "has", 168, "Bool", [P("name", "String")], "$fl.dhas($0,$1)",
                "Whether the element has the data-* attribute of this camel-case name."),

            .. Property("Text", "data", 40, 41, "String", "$0.data", "$fl.tdata($0,$1)", "The text node's text."),
            .. Property("Text", "textContent", 40, 41, "String", "$0.data", "$fl.tdata($0,$1)", "The text node's text."),
            Method("Text", "remove", 54, "Void", None, "$0.remove()", "Takes the text node out of its parent."),
            .. Property("Text", "parentElement", 64, 0, "Element?", "$0.parentElement", null, "The parent element, or null."),

            // Any node (an Element, a Text): what std.ui's regions remove without knowing which it is.
            Method("Node", "remove", 54, "Void", None, "($0.remove&&$0.remove())", "Takes the node out of its parent."),

            .. Property("DocumentFragment", "textContent", 40, 0, "String", "$0.textContent", null,
                "The text of the fragment's descendants."),
            Method("DocumentFragment", "append", 52, "Void", [P("node", "Any")], "$fl.append($0,$1)",
                "Puts the node (an Element, a Text, a fragment's children) or a String's text at the end of the fragment."),
            Method("DocumentFragment", "prepend", 53, "Void", [P("node", "Any")], "$fl.prepend($0,$1)",
                "Puts the node (an Element, a Text, a fragment's children) or a String's text first in the fragment."),
            Method("DocumentFragment", "replaceChildren", 55, "Void", None, "$0.replaceChildren()", "Removes every child."),
            Method("DocumentFragment", "querySelector", 60, "Element?", [P("selectors", "String")],
                "$0.querySelector($1)", "The first descendant the selectors match, or null."),
            Method("DocumentFragment", "querySelectorAll", 61, "List<Element>", [P("selectors", "String")],
                "Array.from($0.querySelectorAll($1))", "Every descendant the selectors match."),
            .. Property("DocumentFragment", "children", 65, 0, "List<Element>", "Array.from($0.children)", null,
                "The child elements."),
            .. Property("DocumentFragment", "firstElementChild", 66, 0, "Element?", "$0.firstElementChild", null,
                "The first child element."),
            .. Property("DocumentFragment", "lastElementChild", 67, 0, "Element?", "$0.lastElementChild", null,
                "The last child element."),
            .. Property("DocumentFragment", "childElementCount", 70, 0, "Int", "$0.childElementCount", null,
                "How many child elements."),
            Method("DocumentFragment", "cloneNode", 71, "DocumentFragment", [P("deep", "Bool")], "$0.cloneNode($1)",
                "A copy of the fragment, with its descendants when deep."),

            Method("CSSStyleDeclaration", "setProperty", 110, "Void", [P("property", "String"), P("value", "String")],
                "$fl.setStyle($0,$1,$2)", "Sets a property of the inline style (custom properties --name too)."),
            Method("CSSStyleDeclaration", "removeProperty", 111, "String", [P("property", "String")],
                "$0.removeProperty($1)", "Removes a property of the inline style; answers its old value."),
            Method("CSSStyleDeclaration", "getPropertyValue", 112, "String", [P("property", "String")],
                "$0.getPropertyValue($1)", "A property of the inline style, or \"\"."),

            .. Property("Event", "type", 120, 0, "String", "$0.type", null, "The event's type: click, keydown…"),
            .. Property("Event", "target", 121, 0, "Element?", "$fl.element($0.target)", null, "The element the event is for."),
            .. Property("Event", "currentTarget", 122, 0, "Element?", "$fl.element($0.currentTarget)", null,
                "The element whose listener is running."),
            .. Property("Event", "key", 123, 0, "String", "($0.key??\"\")", null, "A key event's key: a, Enter, ArrowDown…"),
            .. Property("Event", "code", 124, 0, "String", "($0.code??\"\")", null, "A key event's physical key: KeyA…"),
            .. Property("Event", "shiftKey", 125, 0, "Bool", "($0.shiftKey===true)", null, "Whether Shift was down."),
            .. Property("Event", "ctrlKey", 126, 0, "Bool", "($0.ctrlKey===true)", null, "Whether Control was down."),
            .. Property("Event", "altKey", 127, 0, "Bool", "($0.altKey===true)", null, "Whether Alt was down."),
            .. Property("Event", "metaKey", 128, 0, "Bool", "($0.metaKey===true)", null, "Whether the Meta key was down."),
            .. Property("Event", "clientX", 129, 0, "Int", "Math.round($0.clientX??0)", null, "The pointer's x in the viewport."),
            .. Property("Event", "clientY", 130, 0, "Int", "Math.round($0.clientY??0)", null, "The pointer's y in the viewport."),
            .. Property("Event", "button", 131, 0, "Int", "($0.button??0)", null, "The mouse button: 0 main, 1 middle, 2 secondary."),
            .. Property("Event", "deltaY", 132, 0, "Int", "Math.round($0.deltaY??0)", null, "A wheel event's vertical amount."),
            Method("Event", "preventDefault", 133, "Void", None, "$0.preventDefault()",
                "Cancels what the page would do by default (type the key, follow the link…)."),
            Method("Event", "stopPropagation", 134, "Void", None, "$0.stopPropagation()",
                "Stops the event before the listeners of the ancestors."),
            .. Property("Event", "data", 135, 0, "String?", "($0.data??null)", null, "An input event's typed text, or null."),
            .. Property("Event", "detail", 136, 0, "Int", "($0.detail??0)", null, "A click's count."),
            .. Property("Event", "repeat", 137, 0, "Bool", "($0.repeat===true)", null, "Whether a key event repeats a held key."),
            .. Property("Event", "deltaX", 138, 0, "Int", "Math.round($0.deltaX??0)", null, "A wheel event's horizontal amount."),

            .. Property("Window", "innerWidth", 140, 0, "Int", "$0.innerWidth", null, "The viewport's width."),
            .. Property("Window", "innerHeight", 141, 0, "Int", "$0.innerHeight", null, "The viewport's height."),
            .. Listeners("Window"),

            // The session history: an address per step of the page, without loading anything. The browser's Back
            // moves to the step before and fires popstate on window, with the state that step was pushed with.
            Method("History", "pushState", OpHistory + 2, "Void", [P("state", "String"), P("url", "String")],
                "$0.pushState($1,\"\",$2)", "Adds a step to the history with this state and address (the page stays)."),
            Method("History", "replaceState", OpHistory + 3, "Void", [P("state", "String"), P("url", "String")],
                "$0.replaceState($1,\"\",$2)", "Gives the current step this state and address (the page stays)."),
            Method("History", "back", OpHistory + 4, "Void", None, "$0.back()",
                "Moves to the step before, as the browser's Back: popstate follows on window."),
            .. Property("History", "length", OpHistory + 5, 0, "Int", "$0.length", null, "How many steps the history holds."),
            .. Property("History", "state", OpHistory + 6, 0, "String?", "(typeof $0.state==\"string\"?$0.state:null)", null,
                "The current step's state, or null (a step the page did not push, or a state that is not a String)."),
            .. Property("Location", "pathname", OpHistory + 7, 0, "String", "$0.pathname", null, "The address's path: /parametres/compte."),
            .. Property("Location", "search", OpHistory + 8, 0, "String", "$0.search", null, "The address's query, with its ?, or \"\"."),
            .. Property("Location", "hash", OpHistory + 9, OpHistory + 12, "String", "$0.hash", "($0.hash=$1)",
                "The address's fragment, with its #, or \"\". Set, a new step with that fragment: popstate, then hashchange on window."),
            .. Property("Location", "href", OpHistory + 10, 0, "String", "$0.href", null, "The whole address."),
            .. Property("Event", "state", OpHistory + 11, 0, "String?", "(typeof $0.state==\"string\"?$0.state:null)", null,
                "A popstate event's state: what the step it moves to was pushed with, or null."),
            .. Property("Event", "oldURL", OpHistory + 13, 0, "String", "($0.oldURL??\"\")", null,
                "A hashchange event's address before the fragment changed (\"\" for another event)."),
            .. Property("Event", "newURL", OpHistory + 14, 0, "String", "($0.newURL??\"\")", null,
                "A hashchange event's address once the fragment changed (\"\" for another event)."),

            Method("Console", "log", OpLog, "Void", [P("value", "Any")], "$fl.log($1)", "Writes the value on the console."),
            Method("Console", "error", OpLog + 1, "Void", [P("value", "Any")], "$fl.error($1)", "Writes the value on the console as an error.")
        ];
        return members;
    }

    /// <summary>Whether a type name is one of std.dom's handle types.</summary>
    public static bool IsHandleType(string typeName) => Types.ContainsKey(typeName);
}

/// <summary>
/// <c>std.dom</c>: a page's script finds elements, changes their text, classes and attributes, clones templates and
/// listens to events with function values, as JavaScript does, under the web's names (Docs/froglet/dom.md). The
/// members are those of <see cref="DomApi"/>. A native build calls the page's host through the table it attaches
/// (<c>&lt;lib&gt;_dom_attach</c>, c-abi.md); a web build calls the browser's DOM. The virtual machine has no page:
/// its calls fail with FLET3301, unless the module is given an implementation of its members: the server page
/// (<see cref="Froglet.StandardLibrary.Dom.Server.FletServerDom"/>) gives one that builds a document in memory.
/// </summary>
public sealed class StandardDomModule : IFletModule
{
    private readonly Func<DomMember, FletNativeFunction?>? _implementation;

    /// <summary>std.dom without a page: every call fails with FLET3301 (the compiler only needs its shapes).</summary>
    public StandardDomModule()
    {
    }

    /// <summary>
    /// std.dom whose members run <paramref name="implementation"/>'s function for each (called with the receiver
    /// first, then the arguments, as the flat natives are); a member it answers null for fails with FLET3301.
    /// </summary>
    public StandardDomModule(Func<DomMember, FletNativeFunction?> implementation)
    {
        _implementation = implementation;
    }

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(DomApi.ModuleName, new Version(1, 0, 0), FletApiVersion.V1);

    private FletNativeFunction Implementation(DomMember member) => _implementation?.Invoke(member) ?? NoPage;

    private FletNativeFunction? Setter(DomMember member) =>
        DomApi.Members.FirstOrDefault(other => other.Kind == DomMemberKind.Set && other.Type == member.Type && other.Name == member.Name)
            is { } setter ? Implementation(setter) : null;

    /// <summary>The failure of every call on a host without a page.</summary>
    public const string NoPageCode = "FLET3301";

    private static FletCallResult NoPage(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Failure(NoPageCode,
            "std.dom needs a page: build the logic with frog build --lib (a page host) or frog build --target web.");

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        foreach (string type in DomApi.Types.Keys)
        {
            if (DomApi.NodeTypes.Contains(type))
                module.NativeType(type, $"A page's {type}, as the web names it (std.dom).", ["Node"]);
            else
                module.NativeType(type, $"A page's {type}, as the web names it (std.dom).");
        }
        HashSet<(string, string)> properties = [];
        foreach (DomMember member in DomApi.Members)
        {
            FletNativeParameterInfo[] parameters = member.Parameters
                .Select(parameter => new FletNativeParameterInfo(parameter.Name, parameter.Type, parameter.Optional)).ToArray();
            int required = member.RequiredParameters;
            switch (member.Kind)
            {
                case DomMemberKind.Global:
                    module.NativeGlobal(member.Name, member.Return, Implementation(member), member.Summary);
                    continue;
                case DomMemberKind.Function:
                    module.NativeFunction(member.Name, required, parameters.Length, Implementation(member), false, true,
                        new FletNativeFunctionInterface(member.Summary, member.Return, parameters));
                    continue;
                case DomMemberKind.Get:
                {
                    if (properties.Add((member.Type, member.Name)))
                        module.NativeProperty(member.Type, member.Name, Implementation(member), false, true,
                            new FletNativeMemberInterface(member.Summary, member.Return), Setter(member));
                    break;
                }
                case DomMemberKind.Method:
                    module.NativeMethod(member.Type, member.Name, required, parameters.Length, Implementation(member), false, true,
                        new FletNativeMemberInterface(member.Summary, member.Return, parameters));
                    break;
            }
            // The flat native the compiler calls: the receiver, then the arguments (BytecodeCompiler.TryGetFlatNative).
            FletNativeParameterInfo[] flat =
                [new FletNativeParameterInfo("receiver", member.Type), .. parameters];
            module.NativeFunction(member.FlatName, required + 1, flat.Length, Implementation(member), false, true,
                new FletNativeFunctionInterface(member.Summary, member.Kind == DomMemberKind.Set ? member.Parameters[0].Type : member.Return, flat));
        }
    }
}
