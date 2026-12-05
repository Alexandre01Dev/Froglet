using System.Text.RegularExpressions;
using Froglet.Packages;

namespace Froglet.Playground.Wasm.Lsp;

/// <summary>
/// What a runnable example's packages declare, for the language server: the same model <c>frog doc</c> reads
/// (<see cref="FrogDocModel"/>: parsed, never compiled or run), indexed by module. It answers what the desktop
/// server's features do not see yet, a package's own functions: completion after <c>import</c>, inside
/// <c>import m.{…}</c>, after <c>m.</c> and for imported names; their signature and doc on hover; the signature of
/// the call being typed; and where their documentation page is (<c>/docs/{package}/{version}/api/{module}#…</c>).
/// </summary>
internal sealed partial class PackageSymbols
{
    /// <summary>One documented function, type or member, with the package and module it comes from.</summary>
    internal sealed record Symbol(string Package, string Version, string Module, FrogDocItem Item)
    {
        public string QualifiedName => Module + "." + Item.Name;

        /// <summary>The anchor of its entry on the module's API page (DocBuilder.Anchor, for a symbol without overloads).</summary>
        public string Anchor => "sym-" + new string(QualifiedName.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-').ToArray());
    }

    private readonly Dictionary<string, (string Package, string Version, FrogDocModule Module)> _modules = new(StringComparer.Ordinal);

    public static PackageSymbols Empty { get; } = new();

    public bool IsEmpty => _modules.Count == 0;

    /// <summary>Indexes the packages unpacked under a workspace: <c>(name, version, folder)</c> each.</summary>
    public static PackageSymbols Build(IEnumerable<(string Name, string Version, string Folder)> packages)
    {
        PackageSymbols symbols = new();
        foreach ((string name, string version, string folder) in packages)
        {
            FrogDocModel model;
            try
            {
                model = FrogDocModel.FromDirectory(folder);
            }
            catch (Exception exception) when (exception is FrogPackageException or IOException)
            {
                continue;   // a package the model cannot read still runs; it just gets no help
            }
            foreach (FrogDocModule module in model.Modules)
                symbols._modules.TryAdd(module.Name, (name, version, module));
        }
        return symbols;
    }

    /// <summary>The module names, for completion after <c>import</c>.</summary>
    public IEnumerable<string> ModuleNames => _modules.Keys.Order(StringComparer.Ordinal);

    /// <summary>What a module exports, as an importer sees it.</summary>
    public IEnumerable<Symbol> Exports(string module) =>
        _modules.TryGetValue(module, out var entry)
            ? entry.Module.Items.Where(item => item.Exported).Select(item => new Symbol(entry.Package, entry.Version, module, item))
            : [];

    [GeneratedRegex(@"^\s*import\s+([A-Za-z_][\w.]*?)(?:\.\{([^}]*)\}|\.\*)?\s*;?\s*$", RegexOptions.Multiline)]
    private static partial Regex ImportLine();

    // The caret's line and the text before a call are the user's own, but a pathological one must not freeze the page:
    // past this a pattern gives up and the request gets no package help (Complete, CallAt).
    private const int MatchTimeoutMilliseconds = 1000;

    [GeneratedRegex(@"^\s*import\s+([A-Za-z_][\w.]*)\.\{[^}]*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex ImportBraceBeforeCaret();

    [GeneratedRegex(@"^\s*import\s+[\w.]*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex ImportModuleBeforeCaret();

    [GeneratedRegex(@"([A-Za-z_][\w.]*)\.(\w*)$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex MemberBeforeCaret();

    [GeneratedRegex(@"(?:([A-Za-z_][\w.]*)\.)?([A-Za-z_]\w*)\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex CalleeBeforeParenthesis();

    /// <summary>The imports of a source: each module, and the names it brings (null for <c>import m;</c>, all for <c>m.*</c>).</summary>
    public IReadOnlyList<(string Module, IReadOnlyList<string>? Names)> Imports(string source)
    {
        List<(string, IReadOnlyList<string>?)> imports = [];
        foreach (Match match in ImportLine().Matches(source))
        {
            string module = match.Groups[1].Value;
            if (!_modules.ContainsKey(module))
                continue;
            IReadOnlyList<string>? names = match.Groups[2].Success
                ? match.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : match.Value.TrimEnd().TrimEnd(';').EndsWith(".*", StringComparison.Ordinal)
                    ? Exports(module).Select(symbol => symbol.Item.Name).ToArray()
                    : null;
            imports.Add((module, names));
        }
        return imports;
    }

    /// <summary>The package symbol a name means in this source: imported by name, or written <c>module.name</c>.</summary>
    public Symbol? Resolve(string source, string? qualifier, string name)
    {
        if (qualifier is not null)
        {
            string? module = ModuleFor(source, qualifier);
            return module is null ? null : Exports(module).FirstOrDefault(symbol => symbol.Item.Name == name);
        }
        foreach ((string module, IReadOnlyList<string>? names) in Imports(source))
        {
            if (names is not null && names.Contains(name))
                return Exports(module).FirstOrDefault(symbol => symbol.Item.Name == name);
        }
        return null;
    }

    /// <summary>The module a qualifier written before a dot stands for: the module itself, or its last segment if imported.</summary>
    public string? ModuleFor(string source, string qualifier)
    {
        if (_modules.ContainsKey(qualifier))
            return qualifier;
        foreach ((string module, _) in Imports(source))
        {
            if (module == qualifier || module.EndsWith("." + qualifier, StringComparison.Ordinal))
                return module;
        }
        return null;
    }

    /// <summary>Completion where the caret is, or null when the place is not one this index knows.</summary>
    /// <returns>
    /// The symbols to offer, the modules to offer (after <c>import</c>), and whether they are all there is to offer: after
    /// <c>import</c>, inside <c>import m.{…}</c> and after <c>m.</c> nothing else fits.
    /// </returns>
    public (IReadOnlyList<Symbol> Symbols, IReadOnlyList<string> Modules, bool Exclusive)? Complete(string source, int offset)
    {
        try
        {
            return CompleteBefore(source, offset);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private (IReadOnlyList<Symbol> Symbols, IReadOnlyList<string> Modules, bool Exclusive)? CompleteBefore(string source, int offset)
    {
        if (IsEmpty)
            return null;
        int lineStart = source.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        if (offset <= 0)
            lineStart = 0;
        string before = source[lineStart..offset];

        Match brace = ImportBraceBeforeCaret().Match(before);
        if (brace.Success)
            return (Exports(brace.Groups[1].Value).ToArray(), [], true);
        if (ImportModuleBeforeCaret().IsMatch(before))
            return ([], ModuleNames.ToArray(), true);

        Match member = MemberBeforeCaret().Match(before);
        if (member.Success && ModuleFor(source, member.Groups[1].Value) is { } module)
            return (Exports(module).ToArray(), [], true);

        List<Symbol> imported = [];
        foreach ((string importedModule, IReadOnlyList<string>? names) in Imports(source))
        {
            if (names is null)
                continue;
            imported.AddRange(Exports(importedModule).Where(symbol => names.Contains(symbol.Item.Name)));
        }
        return (imported, [], false);
    }

    /// <summary>
    /// The package function whose call the caret is in, and which argument: scanning back to the open parenthesis no
    /// closing one matches, outside strings.
    /// </summary>
    public (Symbol Symbol, int Argument)? CallAt(string source, int offset)
    {
        try
        {
            return CallBefore(source, offset);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private (Symbol Symbol, int Argument)? CallBefore(string source, int offset)
    {
        int depth = 0;
        int commas = 0;
        for (int index = Math.Min(offset, source.Length) - 1; index >= 0 && offset - index < 4000; index--)
        {
            char character = source[index];
            if (character == ';' && depth == 0)
                return null;
            if (character == '"')
            {
                int open = source.LastIndexOf('"', Math.Max(0, index - 1));
                if (open < 0)
                    return null;
                index = open;
                continue;
            }
            if (character is ')' or ']' or '}')
                depth++;
            else if (character is '[' or '{')
            {
                if (depth == 0)
                    return null;
                depth--;
            }
            else if (character == '(')
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }
                Match callee = CalleeBeforeParenthesis().Match(source[..index]);
                if (!callee.Success)
                    return null;
                Symbol? symbol = Resolve(source, callee.Groups[1].Success ? callee.Groups[1].Value : null, callee.Groups[2].Value);
                return symbol is null ? null : (symbol, commas);
            }
            else if (character == ',' && depth == 0)
                commas++;
        }
        return null;
    }

    /// <summary>A function's label for signature help, <c>field(name: String, value: String): String</c>, and its parameters' labels.</summary>
    public static (string Label, IReadOnlyList<string> Parameters) SignatureOf(FrogDocItem item)
    {
        if (item.Params.Count == 0 && !item.Signature.Contains('('))
            return (item.Signature, []);
        string[] parameters = item.Params.Select(parameter => parameter.Type is null ? parameter.Name : $"{parameter.Name}: {parameter.Type}").ToArray();
        string label = $"{item.Name}({string.Join(", ", parameters)})" + (item.Returns is null ? "" : $": {item.Returns}");
        return (label, parameters);
    }

    /// <summary>The first paragraph of a doc comment, for a completion list or a hover.</summary>
    public static string? FirstParagraph(string? doc)
    {
        if (string.IsNullOrWhiteSpace(doc))
            return null;
        string text = doc.Trim().Replace("\r\n", "\n");
        int end = text.IndexOf("\n\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }
}
