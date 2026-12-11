using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Dom.Server;

/// <summary>
/// std.dom on a server: the document a <c>.fletx</c> page builds while it renders, in memory, written out as HTML
/// afterwards (<see cref="FletServerPage"/>). Its templates are the compiler's (<c>fx-…</c> ids); its nodes are named by
/// handles that live as long as one render. What a server has no use for does nothing: listeners are never called,
/// timers never fire, the focus and scrolling are ignored. What it cannot answer (the window's size, the active
/// element) fails with FLET3301, as on a host without a page.
/// </summary>
/// <remarks>
/// A render runs on one thread from start to end (the virtual machine is synchronous), so the document being built is
/// the thread's (<see cref="Current"/>): the natives, registered once in the host, find it there.
/// </remarks>
public sealed class FletServerDom
{
    [ThreadStatic]
    private static FletServerDom? _current;

    private readonly List<FletServerNode> _nodes = [];
    private readonly IReadOnlyDictionary<string, FletServerNode> _templates;
    private readonly Dictionary<string, FletServerNode> _templateElements = new(StringComparer.Ordinal);

    /// <summary>A document whose templates are <paramref name="templates"/> (id to parsed content).</summary>
    public FletServerDom(IReadOnlyDictionary<string, FletServerNode> templates)
    {
        _templates = templates;
        Body = FletServerNode.Element("body");
        Register(Body);
    }

    /// <summary>The document being built on this thread, or null outside a render.</summary>
    public static FletServerDom? Current => _current;

    /// <summary>The body element (a page's <c>start</c> appends there).</summary>
    public FletServerNode Body { get; }

    /// <summary>
    /// The page's address, as <c>location</c> reads it: the request's path (and query), which the server sets before
    /// the render; <c>history.pushState</c> and <c>replaceState</c> change it, as they change a browser's.
    /// </summary>
    public Uri Address { get; set; } = new("http://localhost/");

    private readonly List<string?> _states = [null];

    /// <summary>The title a script set (<c>document.title = …</c>), or null.</summary>
    public string? Title { get; private set; }

    /// <summary>Makes this the thread's document until the returned scope is disposed.</summary>
    public IDisposable Enter()
    {
        FletServerDom? before = _current;
        _current = this;
        return new Scope(before);
    }

    private sealed class Scope(FletServerDom? before) : IDisposable
    {
        public void Dispose() => _current = before;
    }

    /// <summary>The node a value names: an Element, a Text or a DocumentFragment of this document.</summary>
    public FletServerNode? NodeOf(FletValue value)
    {
        if (value.Kind != FletValueKind.NativeObject)
            return null;
        long handle = value.AsNativeHandle();
        return handle >= 1 && handle <= _nodes.Count ? _nodes[(int)(handle - 1)] : null;
    }

    /// <summary>A value naming <paramref name="node"/>, of the std.dom type its kind is.</summary>
    public FletValue ValueOf(FletServerNode node) => FletValue.FromNativeObject(TypeOf(node), Register(node));

    private static string TypeOf(FletServerNode node) => node.Kind switch
    {
        FletServerNodeKind.Text => "Text",
        FletServerNodeKind.Fragment => "DocumentFragment",
        _ => "Element"
    };

    private long Register(FletServerNode node)
    {
        if (node.Handle > 0 && node.Handle <= _nodes.Count && ReferenceEquals(_nodes[(int)node.Handle - 1], node))
            return node.Handle;
        _nodes.Add(node);
        node.Handle = _nodes.Count;
        return node.Handle;
    }

    private FletServerNode? Template(string id)
    {
        if (_templateElements.TryGetValue(id, out FletServerNode? element))
            return element;
        if (!_templates.TryGetValue(id, out FletServerNode? content))
            return null;
        element = FletServerNode.Element("template");
        element.SetAttribute("id", id);
        element.Content = content;
        _templateElements[id] = element;
        return element;
    }

    // ───────────────────────────── the natives ─────────────────────────────

    private const string NoPage = StandardDomModule.NoPageCode;

    /// <summary>The implementation of one member (the receiver first), for <see cref="StandardDomModule(Func{DomMember, FletNativeFunction})"/>.</summary>
    public static FletNativeFunction? Implementation(DomMember member)
    {
        string key = member.Kind switch
        {
            DomMemberKind.Global or DomMemberKind.Function => member.Name,
            DomMemberKind.Set => member.Type + "." + member.Name + "=",
            _ => member.Type + "." + member.Name
        };
        return (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            if (_current is not { } document)
                return FletCallResult.Failure(NoPage, "std.dom on a server needs a render in progress (FletServerPage).");
            try
            {
                return document.Call(key, ref context, arguments);
            }
            catch (InvalidOperationException exception)
            {
                return FletCallResult.Failure(DomApi.RefusedCode, exception.Message);
            }
        };
    }

    private static FletCallResult Ok(FletValue value) => FletCallResult.Success(value);

    private static FletCallResult Done => FletCallResult.Success(FletValue.Null);

    private static FletCallResult Unavailable(string key) =>
        FletCallResult.Failure(NoPage, $"{key} has no meaning when a page is rendered on a server.");

    private FletServerNode Node(ReadOnlySpan<FletValue> arguments, int index) =>
        NodeOf(arguments[index]) ?? throw new InvalidOperationException(
            arguments[index].Kind == FletValueKind.Null ? "A page call on null." : "Not a node of this page.");

    private FletCallResult Maybe(FletServerNode? node) => node is null ? Ok(FletValue.Null) : Ok(ValueOf(node));

    private FletCallResult List(ref FletCallContext context, IEnumerable<FletServerNode> nodes)
    {
        FletValue[] items = nodes.Select(ValueOf).ToArray();
        if (context.Runtime is not { } runtime)
            return FletCallResult.Failure(NoPage, "A list needs the runtime that runs the page.");
        return Ok(runtime.AdoptList(items));
    }

    private FletServerNode Insertable(FletValue value) => value.Kind == FletValueKind.String
        ? FletServerNode.Text(value.AsString())
        : NodeOf(value) ?? throw new InvalidOperationException("Not a node of this page.");

    private FletCallResult Call(string key, ref FletCallContext context, ReadOnlySpan<FletValue> a)
    {
        switch (key)
        {
            case "document":
                return Ok(FletValue.FromNativeObject("Document", 1));
            case "window":
                return Ok(FletValue.FromNativeObject("Window", 1));
            case "console":
                return Ok(FletValue.FromNativeObject("Console", 1));
            case "history":
                return Ok(FletValue.FromNativeObject("History", 1));
            case "location":
                return Ok(FletValue.FromNativeObject("Location", 1));
            case "History.pushState" or "History.replaceState":
                Address = new Uri(Address, a[2].AsString());
                if (key == "History.pushState")
                    _states.Add(a[1].AsString());
                else
                    _states[^1] = a[1].AsString();
                return Done;
            case "History.back":
                // Nothing to go back to on a server: the render is one step.
                return Done;
            case "History.length":
                return Ok(FletValue.FromInteger(_states.Count));
            case "History.state":
                return Ok(_states[^1] is { } state ? FletValue.FromString(state) : FletValue.Null);
            case "Location.pathname":
                return Ok(FletValue.FromString(Address.AbsolutePath));
            case "Location.search":
                return Ok(FletValue.FromString(Address.Query));
            case "Location.hash":
                return Ok(FletValue.FromString(Address.Fragment));
            case "Location.hash=":
            {
                // A new step with that fragment, as pushState with "#…" (no event: nothing listens on a server).
                string fragment = a[1].AsString();
                fragment = fragment.StartsWith('#') ? fragment[1..] : fragment;
                Uri moved = new UriBuilder(Address) { Fragment = fragment }.Uri;
                if (moved.Fragment != Address.Fragment)
                {
                    Address = moved;
                    _states.Add(null);
                }
                return Done;
            }
            case "Location.href":
                return Ok(FletValue.FromString(Address.ToString()));
            case "Event.state":
                return Ok(FletValue.Null);
            case "Event.oldURL" or "Event.newURL":
                return Ok(FletValue.FromString(""));
            case "setTimeout" or "setInterval":
                return Ok(FletValue.FromInteger(0));
            case "clearTimeout" or "clearInterval" or "send" or "onMessage":
                return Done;

            case "Document.getElementById":
            {
                string id = a[1].AsString();
                return Maybe(Template(id) ?? Body.Descendants().FirstOrDefault(node => node.GetAttribute("id") == id));
            }
            case "Document.querySelector":
                return Maybe(FletServerSelector.Parse(a[1].AsString()).All(Body).FirstOrDefault());
            case "Document.querySelectorAll":
                return List(ref context, FletServerSelector.Parse(a[1].AsString()).All(Body));
            case "Document.createElement":
            {
                string tag = a[1].AsString().ToLowerInvariant();
                if (tag is "script" or "iframe" or "frame" or "object" or "embed" or "base" or "meta" or "link" or "style")
                    throw new InvalidOperationException($"<{tag}> is refused.");
                FletServerNode element = FletServerNode.Element(tag);
                if (tag == "template")
                    element.Content = FletServerNode.Fragment();
                return Ok(ValueOf(element));
            }
            case "Document.createTextNode":
                return Ok(ValueOf(FletServerNode.Text(a[1].AsString())));
            case "Document.createDocumentFragment":
                return Ok(ValueOf(FletServerNode.Fragment()));
            case "Document.body" or "Document.documentElement":
                return Ok(ValueOf(Body));
            case "Document.title":
                return Ok(FletValue.FromString(Title ?? ""));
            case "Document.title=":
                Title = a[1].AsString();
                return Done;
            case "Document.addEventListener" or "Document.removeEventListener" or "Window.addEventListener"
                or "Window.removeEventListener" or "Element.addEventListener" or "Element.removeEventListener"
                or "Element.focus" or "Element.blur" or "Element.scrollIntoView" or "Console.log" or "Console.error"
                or "Event.preventDefault" or "Event.stopPropagation":
                return Done;

            case "Element.checked" or "Element.disabled" or "Element.hidden":
                return Ok(FletValue.FromBoolean(Node(a, 0).GetAttribute(key[8..]) is not null));
            case "Element.checked=" or "Element.disabled=" or "Element.hidden=":
            {
                FletServerNode element = Node(a, 0);
                string name = key[8..^1];
                if (a[1].AsBoolean())
                    SetAttribute(element, name, "");
                else
                    element.RemoveAttribute(name);
                return Done;
            }
            case "Element.textContent" or "Text.textContent" or "DocumentFragment.textContent":
                return Ok(FletValue.FromString(Node(a, 0).TextContent));
            case "Element.textContent=":
            {
                FletServerNode element = Node(a, 0);
                foreach (FletServerNode child in element.Children.ToArray())
                    child.Remove();
                if (a[1].AsString().Length > 0)
                    element.Append(FletServerNode.Text(a[1].AsString()));
                return Done;
            }
            case "Text.data":
                return Ok(FletValue.FromString(Node(a, 0).Data));
            case "Text.data=":
                Node(a, 0).Data = a[1].AsString();
                return Done;
            case "Element.id":
                return Ok(FletValue.FromString(Node(a, 0).GetAttribute("id") ?? ""));
            case "Element.id=":
                SetAttribute(Node(a, 0), "id", a[1].AsString());
                return Done;
            case "Element.className":
                return Ok(FletValue.FromString(Node(a, 0).GetAttribute("class") ?? ""));
            case "Element.className=":
                SetAttribute(Node(a, 0), "class", a[1].AsString());
                return Done;
            case "Element.tagName":
            {
                FletServerNode element = Node(a, 0);
                return Ok(FletValue.FromString(element.IsSvg ? element.Name : element.Name.ToUpperInvariant()));
            }
            case "Element.getAttribute":
            {
                string? value = Node(a, 0).GetAttribute(a[1].AsString());
                return Ok(value is null ? FletValue.Null : FletValue.FromString(value));
            }
            case "Element.setAttribute":
                SetAttribute(Node(a, 0), a[1].AsString(), a[2].AsString());
                return Done;
            case "Element.removeAttribute":
                Node(a, 0).RemoveAttribute(a[1].AsString());
                return Done;
            case "Element.hasAttribute":
                return Ok(FletValue.FromBoolean(Node(a, 0).GetAttribute(a[1].AsString()) is not null));
            case "Element.toggleAttribute":
            {
                FletServerNode element = Node(a, 0);
                string name = a[1].AsString();
                bool present = element.GetAttribute(name) is not null;
                bool want = a.Length > 2 && a[2].Kind == FletValueKind.Bool ? a[2].AsBoolean() : !present;
                if (want && !present)
                    SetAttribute(element, name, "");
                else if (!want && present)
                    element.RemoveAttribute(name);
                return Ok(FletValue.FromBoolean(want));
            }
            case "Element.classList" or "Element.style" or "Element.dataset":
            {
                FletServerNode element = Node(a, 0);
                string type = key == "Element.classList" ? "DOMTokenList" : key == "Element.style" ? "CSSStyleDeclaration" : "DOMStringMap";
                return Ok(FletValue.FromNativeObject(type, Register(element)));
            }
            case "Element.value=":
                SetAttribute(Node(a, 0), "value", a[1].AsString());
                return Done;
            case "Element.value":
                return Ok(FletValue.FromString(Node(a, 0).GetAttribute("value") ?? ""));
            case "Element.append" or "DocumentFragment.append" or "Element.appendChild":
            {
                FletServerNode parent = Node(a, 0);
                FletServerNode child = Insertable(a[1]);
                parent.Append(child);
                return key == "Element.appendChild" ? Ok(ValueOf(child)) : Done;
            }
            case "Element.prepend" or "DocumentFragment.prepend":
                Node(a, 0).Insert(0, Insertable(a[1]));
                return Done;
            case "Element.remove" or "Text.remove" or "Node.remove":
                Node(a, 0).Remove();
                return Done;
            case "Element.replaceChildren" or "DocumentFragment.replaceChildren":
                foreach (FletServerNode child in Node(a, 0).Children.ToArray())
                    child.Remove();
                return Done;
            case "Element.insertBefore":
            {
                FletServerNode parent = Node(a, 0);
                FletServerNode node = Node(a, 1);
                FletServerNode? reference = a[2].Kind == FletValueKind.Null ? null : Node(a, 2);
                int index = reference is null ? parent.Children.Count : parent.Children.IndexOf(reference);
                if (index < 0)
                    throw new InvalidOperationException("insertBefore: the child is not the element's.");
                parent.Insert(index, node);
                return Ok(ValueOf(node));
            }
            case "Element.replaceWith":
            {
                FletServerNode element = Node(a, 0);
                FletServerNode node = Node(a, 1);
                if (element.Parent is not { } parent || ReferenceEquals(element, node))
                    return Done;
                int index = parent.Children.IndexOf(element);
                parent.Insert(index, node);
                element.Remove();
                return Done;
            }
            case "Element.before" or "Element.after":
            {
                FletServerNode element = Node(a, 0);
                FletServerNode node = Node(a, 1);
                if (element.Parent is not { } parent)
                    return Done;
                int index = parent.Children.IndexOf(element) + (key == "Element.after" ? 1 : 0);
                parent.Insert(index, node);
                return Done;
            }
            case "Element.querySelector" or "DocumentFragment.querySelector":
                return Maybe(FletServerSelector.Parse(a[1].AsString()).All(Node(a, 0)).FirstOrDefault());
            case "Element.querySelectorAll" or "DocumentFragment.querySelectorAll":
                return List(ref context, FletServerSelector.Parse(a[1].AsString()).All(Node(a, 0)));
            case "Element.closest":
            {
                FletServerSelector selector = FletServerSelector.Parse(a[1].AsString());
                for (FletServerNode? node = Node(a, 0); node is not null; node = node.Parent)
                {
                    if (node.Kind == FletServerNodeKind.Element && selector.Matches(node))
                        return Ok(ValueOf(node));
                }
                return Ok(FletValue.Null);
            }
            case "Element.matches":
                return Ok(FletValue.FromBoolean(FletServerSelector.Parse(a[1].AsString()).Matches(Node(a, 0))));
            case "Element.parentElement" or "Text.parentElement":
                return Maybe(Node(a, 0).Parent is { Kind: FletServerNodeKind.Element } parentElement ? parentElement : null);
            case "Element.children" or "DocumentFragment.children":
                return List(ref context, Node(a, 0).Children.Where(IsElement));
            case "Element.firstElementChild" or "DocumentFragment.firstElementChild":
                return Maybe(Node(a, 0).Children.FirstOrDefault(IsElement));
            case "Element.lastElementChild" or "DocumentFragment.lastElementChild":
                return Maybe(Node(a, 0).Children.LastOrDefault(IsElement));
            case "Element.nextElementSibling" or "Element.previousElementSibling":
            {
                FletServerNode element = Node(a, 0);
                if (element.Parent is not { } parent)
                    return Ok(FletValue.Null);
                List<FletServerNode> siblings = parent.Children;
                int at = siblings.IndexOf(element);
                IEnumerable<FletServerNode> candidates = key == "Element.nextElementSibling"
                    ? siblings.Skip(at + 1)
                    : siblings.Take(at).Reverse();
                return Maybe(candidates.FirstOrDefault(IsElement));
            }
            case "Element.childElementCount" or "DocumentFragment.childElementCount":
                return Ok(FletValue.FromInteger(Node(a, 0).Children.Count(IsElement)));
            case "Element.cloneNode" or "DocumentFragment.cloneNode":
                return Ok(ValueOf(Node(a, 0).Clone(a.Length > 1 && a[1].AsBoolean())));
            case "Element.content":
                return Maybe(Node(a, 0).Content);

            case "DOMTokenList.add":
            {
                FletServerNode element = Node(a, 0);
                string token = a[1].AsString();
                if (!element.Classes.Contains(token))
                    SetAttribute(element, "class", string.Join(' ', element.Classes.Append(token)));
                return Done;
            }
            case "DOMTokenList.remove":
            {
                FletServerNode element = Node(a, 0);
                string token = a[1].AsString();
                if (element.GetAttribute("class") is not null)
                    SetAttribute(element, "class", string.Join(' ', element.Classes.Where(name => name != token)));
                return Done;
            }
            case "DOMTokenList.contains":
                return Ok(FletValue.FromBoolean(Node(a, 0).Classes.Contains(a[1].AsString())));
            case "DOMTokenList.toggle":
            {
                FletServerNode element = Node(a, 0);
                string token = a[1].AsString();
                bool present = element.Classes.Contains(token);
                bool want = a.Length > 2 && a[2].Kind == FletValueKind.Bool ? a[2].AsBoolean() : !present;
                if (want != present)
                {
                    IEnumerable<string> classes = want ? element.Classes.Append(token) : element.Classes.Where(name => name != token);
                    SetAttribute(element, "class", string.Join(' ', classes));
                }
                return Ok(FletValue.FromBoolean(want));
            }
            case "DOMTokenList.replace":
            {
                FletServerNode element = Node(a, 0);
                string token = a[1].AsString();
                if (!element.Classes.Contains(token))
                    return Ok(FletValue.False);
                string replacement = a[2].AsString();
                SetAttribute(element, "class", string.Join(' ', element.Classes.Select(name => name == token ? replacement : name).Distinct()));
                return Ok(FletValue.True);
            }
            case "DOMStringMap.get":
            {
                string? value = Node(a, 0).GetAttribute(DataName(a[1].AsString()));
                return Ok(value is null ? FletValue.Null : FletValue.FromString(value));
            }
            case "DOMStringMap.set":
                SetAttribute(Node(a, 0), DataName(a[1].AsString()), a[2].AsString());
                return Done;
            case "DOMStringMap.delete":
                Node(a, 0).RemoveAttribute(DataName(a[1].AsString()));
                return Done;
            case "DOMStringMap.has":
                return Ok(FletValue.FromBoolean(Node(a, 0).GetAttribute(DataName(a[1].AsString())) is not null));

            case "CSSStyleDeclaration.setProperty":
            {
                FletServerNode element = Node(a, 0);
                string property = a[1].AsString();
                string value = a[2].AsString();
                if (Froglet.Lexing.FletMarkupFacts.IsUnsafeStyle(value) || property.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '-')))
                    throw new InvalidOperationException($"The style {property}: {value} is refused.");
                Dictionary<string, string> styles = ReadStyle(element);
                styles[property] = value;
                WriteStyle(element, styles);
                return Done;
            }
            case "CSSStyleDeclaration.removeProperty":
            {
                FletServerNode element = Node(a, 0);
                Dictionary<string, string> styles = ReadStyle(element);
                styles.Remove(a[1].AsString(), out string? removed);
                WriteStyle(element, styles);
                return Ok(FletValue.FromString(removed ?? ""));
            }
            case "CSSStyleDeclaration.getPropertyValue":
                return Ok(FletValue.FromString(ReadStyle(Node(a, 0)).GetValueOrDefault(a[1].AsString(), "")));

            case "__bindJson" or "bind" or "list":
                return Unavailable(key);
            case "__nodeKey":
                return Ok(FletValue.FromString("n" + Register(Node(a, 0))));
        }
        return Unavailable(key);
    }

    private static bool IsElement(FletServerNode node) => node.Kind == FletServerNodeKind.Element;

    private static string DataName(string name)
    {
        System.Text.StringBuilder attribute = new("data-");
        foreach (char character in name)
        {
            if (char.IsAsciiLetterUpper(character))
                attribute.Append('-').Append(char.ToLowerInvariant(character));
            else
                attribute.Append(character);
        }
        return attribute.ToString();
    }

    /// <summary>
    /// The host's checks on an attribute, as LilyFrame's page host and the web runtime make them: no event handler
    /// attribute, no script address in an attribute that holds one, no unsafe inline style.
    /// </summary>
    private static void SetAttribute(FletServerNode element, string name, string value)
    {
        string lower = name.ToLowerInvariant();
        if (lower.StartsWith("on", StringComparison.Ordinal))
            throw new InvalidOperationException($"The event handler attribute {name} is refused: use addEventListener.");
        if (Froglet.Lexing.FletMarkupFacts.IsUrlAttribute(lower) && Froglet.Lexing.FletMarkupFacts.IsScriptUrl(value))
            throw new InvalidOperationException($"A script address in {name} is refused.");
        if (lower == "style" && Froglet.Lexing.FletMarkupFacts.IsUnsafeStyle(value))
            throw new InvalidOperationException("This inline style is refused.");
        if (name.Length == 0 || name.Any(ch => char.IsWhiteSpace(ch) || ch is '"' or '\'' or '>' or '/' or '=' or '<'))
            throw new InvalidOperationException($"'{name}' is not an attribute name.");
        element.SetAttribute(name, value);
    }

    private static Dictionary<string, string> ReadStyle(FletServerNode element)
    {
        Dictionary<string, string> styles = new(StringComparer.Ordinal);
        foreach (string declaration in (element.GetAttribute("style") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = declaration.IndexOf(':');
            if (colon > 0)
                styles[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim();
        }
        return styles;
    }

    private static void WriteStyle(FletServerNode element, Dictionary<string, string> styles)
    {
        if (styles.Count == 0)
            element.RemoveAttribute("style");
        else
            element.SetAttribute("style", string.Join(" ", styles.Select(pair => pair.Key + ": " + pair.Value + ";")));
    }
}
