using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Dom.Server;

/// <summary>
/// <c>.fletx</c> pages rendered on a server: the entry compiled once with std.dom over an in-memory document
/// (<see cref="FletServerDom"/>), then any exported function that answers a <c>Node</c> called per request on a fresh
/// virtual machine, its node written as HTML. The same components build for a browser; on the server nothing runs in
/// the reader's browser to draw the page (no script needed, the first paint is the HTML).
/// </summary>
/// <example>
/// <code>
/// // page.fletx
/// include std.dom;
/// export fun Hello(name: String): Node { return &lt;p class="hello"&gt;Hello {name}&lt;/p&gt;; }
///
/// // C#
/// FletServerPage page = FletServerPage.Compile("page.fletx");
/// string html = page.Render("Hello", "Lily").Html;   // &lt;p class="hello"&gt;Hello Lily&lt;/p&gt;
/// </code>
/// </example>
public sealed class FletServerPage
{
    /// <summary>The instructions one render may run before it is stopped (FLET2015, the budget's own error).</summary>
    public const long DefaultInstructionBudget = 200_000_000;

    private readonly Froglet.Bytecode.BytecodeModule _module;
    private readonly FletHost _host;
    private readonly IReadOnlyDictionary<string, FletServerNode> _templates;

    private FletServerPage(Froglet.Bytecode.BytecodeModule module, FletHost host, IReadOnlyDictionary<string, string> styleSheets,
        IReadOnlyList<Diagnostic> warnings)
    {
        _module = module;
        _host = host;
        StyleSheets = styleSheets;
        Warnings = warnings;
        _templates = FletPage.TemplatesOf(module).ToDictionary(pair => pair.Key, pair => FletServerNode.ParseTemplate(pair.Value),
            StringComparer.Ordinal);
    }

    /// <summary>The CSS of the MOSS files the pages include: file name (<c>site.css</c> for <c>site.moss</c>) to text.</summary>
    public IReadOnlyDictionary<string, string> StyleSheets { get; }

    /// <summary>The compiler's warnings.</summary>
    public IReadOnlyList<Diagnostic> Warnings { get; }

    /// <summary>How many instructions one render may run.</summary>
    public long InstructionBudget { get; init; } = DefaultInstructionBudget;

    /// <summary>The host the pages compile and run on: the standard library, std.json, and std.dom over a server document.</summary>
    public static FletHost CreateHost(IEnumerable<IFletSourceModuleProvider>? sourceModuleProviders = null, TextWriter? output = null)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output ?? TextWriter.Null), exposeGlobally: true)
            .AddModule(new StandardDomModule(FletServerDom.Implementation))
            .AddModule(new StandardJsonModule());
        foreach (IFletSourceModuleProvider provider in sourceModuleProviders ?? [])
            builder.AddSourceModuleProvider(provider);
        return builder.Build();
    }

    /// <summary>
    /// Compiles the page module at <paramref name="entryPath"/> (with what it imports and includes). A MOSS include
    /// needs its provider in <paramref name="sourceModuleProviders"/> (Froglet.Moss's).
    /// </summary>
    /// <exception cref="FletServerPageException">The module does not compile; the message lists the errors.</exception>
    public static FletServerPage Compile(string entryPath, IEnumerable<IFletSourceModuleProvider>? sourceModuleProviders = null)
    {
        string path = Path.GetFullPath(entryPath);
        return CompileSource(File.ReadAllText(path), path, sourceModuleProviders);
    }

    /// <summary>Compiles page source; <paramref name="filePath"/> (a <c>.fletx</c> name) is where includes resolve from.</summary>
    public static FletServerPage CompileSource(string source, string filePath, IEnumerable<IFletSourceModuleProvider>? sourceModuleProviders = null)
    {
        FletHost host = CreateHost(sourceModuleProviders);
        FletCompilation compilation = FletCompilation.Create(source, filePath);
        FletCompilationResult compiled = compilation.Compile(host);
        if (!compiled.IsSuccess || compiled.Module is null)
        {
            throw new FletServerPageException("The page does not compile:\n" + string.Join("\n",
                compiled.Diagnostics.Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString())));
        }
        return new FletServerPage(compiled.Module, host, FletPage.StyleSheetsOf(compiled),
            compiled.Diagnostics.Where(diagnostic => diagnostic.Severity != FletDiagnosticSeverity.Error).ToArray());
    }

    /// <summary>The address a render's <c>location</c> reads (the request's path and query): <c>http://localhost/</c> by default.</summary>
    public Uri Address { get; set; } = new("http://localhost/");

    /// <summary>
    /// Calls the exported <paramref name="function"/> with <paramref name="arguments"/> (Strings) on a fresh virtual
    /// machine, and answers the node it returns, as HTML.
    /// </summary>
    /// <exception cref="FletServerPageException">The function failed or answered no node of the page.</exception>
    public FletServerRender Render(string function, params string[] arguments)
    {
        FletServerDom document = new(_templates) { Address = Address };
        using IDisposable scope = document.Enter();
        using FletVirtualMachine machine = new(_module, _host);
        FletExecutionOptions options = new() { InstructionBudget = InstructionBudget };
        FletExecutionResult initialized = machine.Execute(options);
        if (!initialized.IsSuccess)
            throw new FletServerPageException($"The page module failed to start: {initialized.Error}");
        FletValue[] values = arguments.Select(FletValue.FromString).ToArray();
        FletExecutionResult result = machine.InvokeFunction(function, values, options);
        if (!result.IsSuccess)
            throw new FletServerPageException($"{function} failed: {result.Error}");
        FletServerNode node = document.NodeOf(result.Value)
            ?? throw new FletServerPageException($"{function} answered no node of the page ({result.Value.Kind}).");
        return new FletServerRender(node.ToHtml(), document.Title, result.ExecutedInstructionCount) { Root = node };
    }

    /// <summary>
    /// A whole document: the doctype, <c>&lt;html lang&gt;</c>, a head made of <paramref name="head"/> (escaped, and
    /// only the elements a head takes), and <paramref name="body"/>'s HTML (a render's) inside <c>&lt;body&gt;</c>.
    /// </summary>
    public static string Document(FletServerHead head, string body)
    {
        StringBuilder html = new("<!doctype html>\n<html lang=\"");
        FletServerNode.EscapeAttribute(html, head.Lang);
        html.Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
        foreach (FletServerHeadElement element in head.Elements)
        {
            if (element.Tag is not ("meta" or "link" or "script" or "title"))
                throw new ArgumentException($"<{element.Tag}> does not go in a server page's head.", nameof(head));
            if (element.Tag == "script" && !element.Attributes.Any(attribute => attribute.Key == "src"))
                throw new ArgumentException("A script in a server page's head is a file (src), never inline.", nameof(head));
            html.Append('<').Append(element.Tag);
            foreach (KeyValuePair<string, string> attribute in element.Attributes)
            {
                if (attribute.Key.Length == 0 || attribute.Key.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '-')) ||
                    attribute.Key.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"'{attribute.Key}' is not an attribute a head element takes here.", nameof(head));
                html.Append(' ').Append(attribute.Key);
                if (attribute.Value.Length > 0 || attribute.Key is not ("defer" or "async"))
                {
                    html.Append("=\"");
                    FletServerNode.EscapeAttribute(html, attribute.Value);
                    html.Append('"');
                }
            }
            html.Append('>');
            if (element.Tag == "title")
            {
                FletServerNode.EscapeText(html, element.Text ?? "");
                html.Append("</title>");
            }
            else if (element.Tag == "script")
            {
                html.Append("</script>");
            }
            html.Append('\n');
        }
        html.Append("</head>\n<body>\n").Append(body).Append("\n</body>\n</html>\n");
        return html.ToString();
    }
}

/// <summary>One element of a server page's head: <c>meta</c>, <c>link</c>, <c>script</c> (a file) or <c>title</c>.</summary>
public sealed record FletServerHeadElement(string Tag, IReadOnlyList<KeyValuePair<string, string>> Attributes, string? Text = null)
{
    /// <summary>An element with attributes given as name, value pairs.</summary>
    public static FletServerHeadElement Of(string tag, params (string Name, string Value)[] attributes) =>
        new(tag, attributes.Select(pair => new KeyValuePair<string, string>(pair.Name, pair.Value)).ToArray());

    /// <summary>The page's title.</summary>
    public static FletServerHeadElement Title(string text) => new("title", [], text);
}

/// <summary>A server page's head: its language and its elements, in order.</summary>
public sealed record FletServerHead(string Lang, IReadOnlyList<FletServerHeadElement> Elements);

/// <summary>A render: the node's HTML, the title the page set (if any), the instructions it ran.</summary>
public sealed record FletServerRender(string Html, string? Title, long Instructions)
{
    /// <summary>The node the function answered (its <see cref="FletServerNode.InnerHtml"/> is its children's HTML).</summary>
    public FletServerNode? Root { get; init; }

    /// <summary>The children of the node the function answered, as HTML.</summary>
    public string InnerHtml => Root?.InnerHtml() ?? "";
}

/// <summary>A page that does not compile, or a render that failed.</summary>
public sealed class FletServerPageException(string message) : Exception(message);
