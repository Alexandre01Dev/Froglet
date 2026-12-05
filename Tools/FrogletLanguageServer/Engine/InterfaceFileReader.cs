using Froglet.ProjectSystem;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.LanguageServer.Language;
using Froglet.Text;

namespace Froglet.LanguageServer.Engine;

/// <summary>One declared parameter of a native function, member or event.</summary>
/// <param name="Name">The parameter's name, without its <c>?</c> or <c>ref</c> markers.</param>
/// <param name="TypeName">
/// Its declared type as written, a nullable <c>String?</c> keeping its <c>?</c>; <c>Any</c> when undeclared.
/// </param>
/// <param name="IsOptional">Declared <c>name?: T</c>, or with a default value.</param>
/// <param name="Description">Its <c>@param</c> documentation.</param>
/// <param name="IsReference">Declared <c>ref name: T</c>.</param>
/// <param name="IsVariadic">Declared <c>name: T...</c>: it takes every remaining argument.</param>
public sealed record InterfaceParameter(
    string Name,
    string TypeName,
    bool IsOptional,
    string? Description,
    bool IsReference = false,
    bool IsVariadic = false);

/// <summary>Everything one <c>.fleti</c> interface file declares.</summary>
public sealed record InterfaceModule(
    string ModuleName,
    IReadOnlyList<LibraryEntry> Globals,
    IReadOnlyDictionary<string, IReadOnlyList<LibraryEntry>> MembersByType)
{
    /// <summary>
    /// Parameters of each declared name, keyed by <c>name</c> or <c>Type.member</c>.
    /// </summary>
    /// <remarks>
    /// Kept beside the entries rather than re-derived from the formatted signature: registering
    /// a native event needs real parameter names and types, and re-splitting a display string
    /// to get them back is how the two drift apart.
    /// </remarks>
    public Dictionary<string, IReadOnlyList<InterfaceParameter>> ParametersByName { get; } =
        new(StringComparer.Ordinal);

    /// <summary>Documentation of each declared name, keyed the same way.</summary>
    public Dictionary<string, string> SummaryByName { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The properties documented <c>Writable: yes.</c>, keyed <c>Type.property</c>.
    /// </summary>
    /// <remarks>
    /// The renderer states writability in a doc line rather than in the declaration, so it is read from there.
    /// Only <c>ref server.port</c> cares: the compiler refuses a reference to a property it cannot write.
    /// </remarks>
    public HashSet<string> WritableProperties { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Where each declaration sits in the text, keyed by <see cref="NativeTarget.Key"/>: <c>print()</c>,
    /// <c>List</c>, <c>List.add</c>, <c>HttpServer.init</c>, <c>game.update</c>.
    /// </summary>
    /// <remarks>
    /// Recorded by the same pass that reads the declarations, so the line go-to-definition opens is the line
    /// the editor's hover and completion were read from. A repeated key keeps its first declaration.
    /// </remarks>
    public Dictionary<string, InterfaceDeclaration> Declarations { get; } = new(StringComparer.Ordinal);

    /// <summary>The <c>module name;</c> line, when the file has one.</summary>
    public InterfaceDeclaration? ModuleDeclaration { get; set; }

    /// <summary>
    /// The declaration at an offset: the one whose name contains it, else the one whose line or block does,
    /// innermost first. <see langword="null"/> between declarations.
    /// </summary>
    public InterfaceDeclaration? DeclarationAt(int offset)
    {
        InterfaceDeclaration? byName = null;
        InterfaceDeclaration? byExtent = null;

        foreach (InterfaceDeclaration declaration in Declarations.Values.Append(ModuleDeclaration).OfType<InterfaceDeclaration>())
        {
            if (offset >= declaration.NameSpan.Start && offset <= declaration.NameSpan.End)
                byName = declaration;
            else if (offset >= declaration.FullSpan.Start && offset <= declaration.FullSpan.End &&
                     declaration.Kind != NativeTargetKind.Module &&
                     (byExtent is null || declaration.FullSpan.Length < byExtent.FullSpan.Length))
                byExtent = declaration;
        }

        return byName ?? byExtent;
    }
}

/// <summary>One declaration of a <c>.fleti</c> contract, with its place in the text.</summary>
/// <param name="Kind">What it declares.</param>
/// <param name="Name">Its own name, as <see cref="NativeTarget.Name"/> spells it.</param>
/// <param name="TypeName">The type a member or constructor belongs to.</param>
/// <param name="NameSpan">The name itself — what an editor selects when it opens the declaration.</param>
/// <param name="FullSpan">The declaration: its line, or a type's whole block.</param>
/// <param name="IsProperty">A member declared with <c>property</c>, <c>var</c> or <c>val</c>.</param>
public sealed record InterfaceDeclaration(
    NativeTargetKind Kind,
    string Name,
    string? TypeName,
    TextSpan NameSpan,
    TextSpan FullSpan,
    bool IsProperty = false)
{
    public string Key => NativeTarget.KeyOf(Kind, Name, TypeName);

    /// <summary>The declaration as a native target of <paramref name="moduleName"/>.</summary>
    public NativeTarget ToTarget(string moduleName) => new(moduleName, Kind, Name, TypeName);
}

/// <summary>Parses a declared parameter list such as <c>x: Number, texture?: Any</c>.</summary>
public static class InterfaceParameters
{
    /// <summary>
    /// Parses the text between a declaration's parentheses: <c>name?: T</c> is optional, <c>ref name: T</c> a
    /// reference, <c>name: T...</c> variadic, and <c>name: T?</c> a required parameter of a nullable type.
    /// </summary>
    /// <remarks>
    /// Split on top-level commas only. The http contract's
    /// <c>get(path: String, handler: fun(HttpRequest, HttpResponse): Void)</c> has two parameters, not three:
    /// splitting on every comma made <c>server.get("/", handler)</c> an arity error in the editor.
    /// </remarks>
    public static IReadOnlyList<InterfaceParameter> Parse(string declaration, IReadOnlyDictionary<string, string> docs)
    {
        List<InterfaceParameter> parameters = [];

        foreach (string part in SplitTopLevel(declaration))
        {
            string text = part;

            // `count: Int = 1` — hand-written contracts may give a default, which makes the parameter optional.
            bool hasDefault = false;
            int equals = TopLevelIndexOf(text, '=');
            if (equals >= 0)
            {
                hasDefault = true;
                text = text[..equals].TrimEnd();
            }

            string name = text;
            string type = "Any";

            int colon = text.IndexOf(':');
            if (colon > 0)
            {
                name = text[..colon].Trim();
                type = text[(colon + 1)..].Trim();
            }

            bool reference = false;
            if (name.StartsWith("ref ", StringComparison.Ordinal))
            {
                reference = true;
                name = name[4..].Trim();
            }

            bool variadic = type.EndsWith("...", StringComparison.Ordinal);
            if (variadic)
                type = type[..^3].TrimEnd();

            bool optional = hasDefault || name.EndsWith('?');
            name = name.TrimEnd('?').Trim();

            if (name.Length == 0)
                continue;

            parameters.Add(new InterfaceParameter(
                name, type.Length == 0 ? "Any" : type, optional, docs.GetValueOrDefault(name), reference, variadic));
        }

        return parameters;
    }

    /// <summary>Splits on the commas that are not inside <c>()</c>, <c>&lt;&gt;</c> or <c>[]</c>.</summary>
    internal static IEnumerable<string> SplitTopLevel(string text)
    {
        int depth = 0;
        int start = 0;

        for (int index = 0; index <= text.Length; index++)
        {
            char character = index < text.Length ? text[index] : ',';
            switch (character)
            {
                case '(' or '<' or '[':
                    depth++;
                    break;
                case ')' or '>' or ']':
                    depth = Math.Max(0, depth - 1);
                    break;
                case ',' when depth == 0:
                    string part = text[start..index].Trim();
                    if (part.Length > 0)
                        yield return part;
                    start = index + 1;
                    break;
            }
        }
    }

    private static int TopLevelIndexOf(string text, char target)
    {
        int depth = 0;
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character is '(' or '<' or '[')
                depth++;
            else if (character is ')' or '>' or ']')
                depth = Math.Max(0, depth - 1);
            else if (character == target && depth == 0)
                return index;
        }

        return -1;
    }
}

/// <summary>
/// Reads the generated <c>.fleti</c> interface files that describe a host's native surface.
/// </summary>
/// <remarks>
/// <para>
/// This is what closes the gap recorded against increment 7. The server builds its host from
/// <c>StandardFletModule</c> alone, so every engine call — <c>createSprite</c>, <c>keyDown</c>,
/// <c>find</c> — was reported as an undefined name in a Studio project. Referencing the engine
/// assemblies would drag a renderer and a C++ rebuild into a language server; reading the
/// declarations the engine already generates costs neither.
/// </para>
/// <para>
/// It is also the consolidation this whole project is for: the VS Code and JetBrains plugins
/// each read these files themselves today. Reading them <b>here</b> means one reader instead of
/// three, behind the same protocol every editor already speaks.
/// </para>
/// </remarks>
public static class InterfaceFileReader
{
    // A parameter list whose parentheses balance, so a parameter of function type —
    // `handler: fun(HttpRequest, HttpResponse): Void` — does not end the list at its own `)`.
    // The balancing groups of Parameters need the backtracking engine; a line that would keep it busy longer than this
    // is not a declaration it reads (see MatchLine). The other patterns run on the linear, non-backtracking engine.
    internal static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private const string Parameters = @"\((?<parameters>(?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!)))\)";

    // A declared type: a name, generic arguments, nullability, or a function type.
    private const string TypeText = @"[\w?\[\]<>, ():.]+?";

    // native fun createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite;
    // The return type may be generic: native fun range(start: Int, end: Int, step?: Int): List<Int>;
    private static readonly Regex FunctionPattern = new(
        $@"^\s*native\s+fun\s+(?<name>[\w.]+)\s*{Parameters}\s*(:\s*(?<returns>{TypeText}))?\s*;",
        RegexOptions.Compiled, MatchTimeout);

    // native event game.update(dt: Float);
    private static readonly Regex EventPattern = new(
        $@"^\s*native\s+event\s+(?<name>[\w.]+)\s*{Parameters}\s*;",
        RegexOptions.Compiled, MatchTimeout);

    // native type Sprite { … }
    private static readonly Regex TypePattern = new(
        @"^\s*native\s+(type|class|struct)\s+(?<name>\w+)\s*\{?",
        RegexOptions.NonBacktracking);

    // Inside a type block: native fun move(...): Void;  /  native init(...);  /  native property x: Float;
    private static readonly Regex MemberFunctionPattern = new(
        $@"^\s*native\s+(?<fun>fun\s+)?(?<name>\w+)\s*{Parameters}\s*(:\s*(?<returns>{TypeText}))?\s*;",
        RegexOptions.Compiled, MatchTimeout);

    private static readonly Regex MemberPropertyPattern = new(
        $@"^\s*native\s+(var|val|property)\s+(?<name>\w+)\s*:\s*(?<type>{TypeText})\s*;",
        RegexOptions.NonBacktracking);

    private static readonly Regex ModulePattern = new(@"^\s*module\s+(?<name>[\w.]+)\s*;", RegexOptions.NonBacktracking);

    /// <summary>
    /// The match of a backtracking pattern on one line, or no match when the line takes longer than
    /// <see cref="MatchTimeout"/>: a contract line built to stall the engine is skipped, not the whole contract.
    /// </summary>
    internal static Match MatchLine(Regex pattern, string line)
    {
        try
        {
            return pattern.Match(line);
        }
        catch (RegexMatchTimeoutException)
        {
            ServerLog.Warning($"an interface line of {line.Length} characters took too long to read and was skipped");
            return Match.Empty;
        }
    }

    /// <summary>Reads one interface file, or <see langword="null"/> if it cannot be read.</summary>
    public static InterfaceModule? Read(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ServerLog.Warning($"could not read the interface file '{path}': {exception.Message}");
            return null;
        }
    }

    /// <summary>Parses interface declarations from text.</summary>
    public static InterfaceModule Parse(string text, string fallbackModuleName)
    {
        string moduleName = fallbackModuleName;
        List<LibraryEntry> globals = [];
        Dictionary<string, List<LibraryEntry>> members = new(StringComparer.Ordinal);

        StringBuilder documentation = new();
        Dictionary<string, string> parameterDocs = new(StringComparer.Ordinal);
        string? currentType = null;
        int depth = 0;
        bool readingModuleHeaders = false;
        InterfaceModule result = new(fallbackModuleName, [], new Dictionary<string, IReadOnlyList<LibraryEntry>>());
        int nextLineStart = 0;
        int typeStart = 0;

        foreach (string raw in text.Split('\n'))
        {
            int lineStart = nextLineStart;
            nextLineStart += raw.Length + 1;
            string line = raw.TrimEnd('\r');
            string trimmed = line.Trim();
            int indent = line.Length - line.TrimStart().Length;
            // A line of spaces only has its indent past its trimmed end: an empty span there, not an exception
            // that cost the whole contract.
            TextSpan lineSpan = TextSpan.FromBounds(
                lineStart + indent, lineStart + Math.Max(indent, line.TrimEnd().Length));
            TextSpan NameAt(Group group, int origin = 0) => new(lineStart + origin + group.Index, group.Length);

            // Doc comments accumulate until the declaration they belong to consumes them.
            if (trimmed.StartsWith("///", StringComparison.Ordinal))
            {
                string comment = trimmed[3..].Trim();
                // Renderer headers describe the module, not the following declaration.
                if (readingModuleHeaders && (comment.StartsWith("Library version: ", StringComparison.Ordinal) ||
                    comment.StartsWith("Froglet API: ", StringComparison.Ordinal)))
                {
                    continue;
                }

                // `@param name Description.` documents one parameter; the rest documents the
                // declaration itself.
                if (comment.StartsWith("@param ", StringComparison.Ordinal))
                {
                    string[] split = comment[7..].Split(' ', 2);
                    if (split.Length == 2)
                        parameterDocs[split[0].Trim()] = split[1].Trim();
                }
                else
                {
                    documentation.AppendLine(comment);
                }

                continue;
            }

            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;

            if (ModulePattern.Match(line) is { Success: true } module)
            {
                moduleName = module.Groups["name"].Value;
                result.ModuleDeclaration = new InterfaceDeclaration(
                    NativeTargetKind.Module, moduleName, null, NameAt(module.Groups["name"]),
                    TextSpan.FromBounds(0, text.Length));
                documentation.Clear();
                readingModuleHeaders = true;
                continue;
            }

            readingModuleHeaders = false;
            if (currentType is not null)
            {
                depth += Count(trimmed, '{') - Count(trimmed, '}');
                if (depth <= 0)
                {
                    // The block ends here: the type's declaration covers it whole, which is what an outline
                    // folds and what places a member inside its type.
                    if (result.Declarations.TryGetValue(currentType, out InterfaceDeclaration? block) &&
                        block.Kind == NativeTargetKind.Type && block.FullSpan.Start == typeStart)
                    {
                        result.Declarations[currentType] =
                            block with { FullSpan = TextSpan.FromBounds(typeStart, lineSpan.End) };
                    }

                    currentType = null;
                    depth = 0;
                    documentation.Clear();
                    parameterDocs.Clear();
                    continue;
                }

                AddMember(members, result, currentType, moduleName, trimmed, lineStart + indent, lineSpan,
                    Take(documentation), parameterDocs);
                // A member's @param lines are its own: left over, they documented the next member's parameters.
                parameterDocs.Clear();
                continue;
            }

            if (TypePattern.Match(line) is { Success: true } type)
            {
                currentType = type.Groups["name"].Value;
                depth = Math.Max(1, Count(trimmed, '{') - Count(trimmed, '}'));
                typeStart = lineSpan.Start;
                result.Declarations.TryAdd(currentType, new InterfaceDeclaration(
                    NativeTargetKind.Type, currentType, null, NameAt(type.Groups["name"]), lineSpan));

                globals.Add(new LibraryEntry(
                    currentType, moduleName, LibraryEntryKind.Type, currentType, Take(documentation), null, null));
                continue;
            }

            if (MatchLine(EventPattern, line) is { Success: true } @event)
            {
                string name = @event.Groups["name"].Value;
                string summary = Take(documentation) ?? $"Native event '{name}'.";

                result.ParametersByName[name] =
                    InterfaceParameters.Parse(@event.Groups["parameters"].Value, parameterDocs);
                result.SummaryByName[name] = summary;
                parameterDocs.Clear();
                result.Declarations.TryAdd(name, new InterfaceDeclaration(
                    NativeTargetKind.Event, name, null, NameAt(@event.Groups["name"]), lineSpan));

                globals.Add(new LibraryEntry(
                    name, moduleName, LibraryEntryKind.Event,
                    $"{name}({@event.Groups["parameters"].Value.Trim()})", summary, null, null));
                continue;
            }

            if (MatchLine(FunctionPattern, line) is { Success: true } function)
            {
                string name = function.Groups["name"].Value;
                string returns = function.Groups["returns"].Value;

                result.ParametersByName[name] =
                    InterfaceParameters.Parse(function.Groups["parameters"].Value, parameterDocs);
                parameterDocs.Clear();
                result.Declarations.TryAdd(NativeTarget.KeyOf(NativeTargetKind.Function, name, null), new InterfaceDeclaration(
                    NativeTargetKind.Function, name, null, NameAt(function.Groups["name"]), lineSpan));

                globals.Add(new LibraryEntry(
                    name,
                    moduleName,
                    LibraryEntryKind.Function,
                    $"{name}({function.Groups["parameters"].Value.Trim()})"
                        + (returns.Length > 0 ? $": {returns}" : string.Empty),
                    Take(documentation),
                    returns.Length > 0 ? returns : null,
                    null));
                continue;
            }

            documentation.Clear();
            parameterDocs.Clear();
        }

        InterfaceModule parsed = new(
            moduleName,
            globals,
            members.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<LibraryEntry>)pair.Value,
                StringComparer.Ordinal));

        foreach ((string key, IReadOnlyList<InterfaceParameter> value) in result.ParametersByName)
            parsed.ParametersByName[key] = value;
        foreach ((string key, string value) in result.SummaryByName)
            parsed.SummaryByName[key] = value;
        parsed.WritableProperties.UnionWith(result.WritableProperties);
        foreach ((string key, InterfaceDeclaration value) in result.Declarations)
            parsed.Declarations[key] = value;
        parsed.ModuleDeclaration = result.ModuleDeclaration;

        return parsed;
    }

    private static void AddMember(
        Dictionary<string, List<LibraryEntry>> members,
        InterfaceModule result,
        string typeName,
        string moduleName,
        string line,
        int lineOffset,
        TextSpan lineSpan,
        string? documentation,
        IReadOnlyDictionary<string, string> parameterDocs)
    {
        if (!members.TryGetValue(typeName, out List<LibraryEntry>? list))
            members[typeName] = list = [];

        if (MemberPropertyPattern.Match(line) is { Success: true } property)
        {
            string name = property.Groups["name"].Value;
            string type = property.Groups["type"].Value.Trim();
            Group nameGroup = property.Groups["name"];
            result.Declarations.TryAdd($"{typeName}.{name}", new InterfaceDeclaration(
                NativeTargetKind.Member, name, typeName, new TextSpan(lineOffset + nameGroup.Index, nameGroup.Length),
                lineSpan, IsProperty: true));
            if (IsDocumentedWritable(documentation))
                result.WritableProperties.Add($"{typeName}.{name}");
            list.Add(new LibraryEntry(
                name, moduleName, LibraryEntryKind.Property,
                $"{name}: {type}", documentation,
                type, typeName));
            return;
        }

        if (MatchLine(MemberFunctionPattern, line) is { Success: true } method)
        {
            string name = method.Groups["name"].Value;
            string returns = method.Groups["returns"].Value.Trim();
            Group nameGroup = method.Groups["name"];

            // `native init(…)` — no `fun` — is the type's constructor.
            NativeTargetKind kind = !method.Groups["fun"].Success &&
                string.Equals(name, NativeTarget.ConstructorName, StringComparison.Ordinal)
                    ? NativeTargetKind.Constructor
                    : NativeTargetKind.Member;
            string key = NativeTarget.KeyOf(kind, name, typeName);
            result.Declarations.TryAdd(key, new InterfaceDeclaration(
                kind, name, typeName, new TextSpan(lineOffset + nameGroup.Index, nameGroup.Length), lineSpan));

            // Under `Type.member` — `HttpServer.init` for the constructor — like a global's under its name, so
            // registering a constructor keeps the declared names, types and optionality. The first declaration
            // of a name keeps them, as it keeps the place navigation opens.
            result.ParametersByName.TryAdd(key, InterfaceParameters.Parse(method.Groups["parameters"].Value, parameterDocs));
            if (documentation is not null)
                result.SummaryByName.TryAdd(key, documentation);

            list.Add(new LibraryEntry(
                name, moduleName, LibraryEntryKind.Method,
                $"{name}({method.Groups["parameters"].Value.Trim()})"
                    + (returns.Length > 0 ? $": {returns}" : string.Empty),
                documentation,
                returns.Length > 0 ? returns : null,
                typeName));
        }
    }

    /// <summary>Whether a property's documentation carries the renderer's <c>Writable: yes.</c> line.</summary>
    private static bool IsDocumentedWritable(string? documentation) =>
        documentation is not null &&
        documentation.Split('\n').Any(line => line.Trim() is "Writable: yes." or "Writable: yes");

    private static int Count(string text, char character) => text.Count(candidate => candidate == character);

    private static string? Take(StringBuilder documentation)
    {
        if (documentation.Length == 0)
            return null;

        string text = documentation.ToString().Trim();
        documentation.Clear();
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Finds the interface files that apply to a source file.
    /// </summary>
    /// <remarks>
    /// Searched in the places the engine and its tooling actually put them: the generated
    /// output of the project being edited first, then the copies the repository keeps. Explicit
    /// paths from client settings take precedence over both and are passed in separately.
    /// </remarks>
    public static IReadOnlyList<string> Discover(string sourceFilePath)
    {
        // Cached per directory: this walks the tree upward and enumerates files, and it is
        // called on every analysis — that is, on every keystroke. Doing the file system work
        // each time showed up as the analysis budget wobbling under load.
        string directoryKey;
        try
        {
            directoryKey = Path.GetDirectoryName(Path.GetFullPath(sourceFilePath)) ?? sourceFilePath;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return [];
        }

        return DiscoveryCache.GetOrAdd(directoryKey, DiscoverUncached);
    }

    /// <summary>
    /// Interface files found per directory.
    /// </summary>
    /// <remarks>
    /// Never invalidated on purpose: which <c>.fleti</c> files a project has changes when the
    /// project is rebuilt, not while someone types, and a server restart is the natural moment
    /// to notice. Watching for it would cost more than it is worth.
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<string>>
        DiscoveryCache = new(StringComparer.Ordinal);

    /// <remarks>
    /// Receives the source file's <i>directory</i> — the cache key — and starts the walk there. It used to treat
    /// that directory as a file and start at its parent, so a script at the root of a project never saw the
    /// project's own <c>obj/Froglet/interfaces</c>; only scripts in a sub-folder (a Studio <c>Scripts/</c>) did.
    /// </remarks>
    private static IReadOnlyList<string> DiscoverUncached(string sourceDirectory)
    {
        List<string> found = [];

        try
        {
            DirectoryInfo? directory = new(Path.GetFullPath(sourceDirectory));

            while (directory is not null)
            {
                foreach (string relative in new[]
                         {
                             Path.Combine("obj", "Froglet", "interfaces"),
                             Path.Combine("Editors", "VSCode", "interfaces"),
                             Path.Combine("Froglet", "Interfaces"),
                             "interfaces",
                         })
                {
                    string candidate = Path.Combine(directory.FullName, relative);
                    if (Directory.Exists(candidate))
                        found.AddRange(Directory.GetFiles(candidate, "*.fleti"));
                }

                if (found.Count > 0)
                    break;

                directory = directory.Parent;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // No interfaces is a normal state for a loose script.
        }

        // Installed packages may ship the contracts of the natives their host provides, in the package folder
        // or its interfaces/ folder. They come after the project's own generated contracts and before the
        // bundled first-party ones.
        try
        {
            string? project = ProjectDirectoryOf(Path.Combine(sourceDirectory, "_"));
            string packages = project is null ? string.Empty : Path.Combine(project, ".frog", "packages");
            if (project is not null && Directory.Exists(packages))
            {
                foreach (string package in Directory.GetDirectories(packages).Order(StringComparer.Ordinal))
                {
                    found.AddRange(Directory.GetFiles(package, "*.fleti").Order(StringComparer.Ordinal));
                    string shipped = Path.Combine(package, "interfaces");
                    if (Directory.Exists(shipped))
                        found.AddRange(Directory.GetFiles(shipped, "*.fleti").Order(StringComparer.Ordinal));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // A package folder that cannot be read contributes nothing; the compiler reports the install.
        }

        // First-party interfaces travel with the server. They are a fallback
        // for fresh/external Studio projects, which do not have obj/Froglet yet.
        // Project-generated contracts remain in the list and take precedence
        // during module loading; Distinct removes a copied duplicate.
        try
        {
            string bundled = Path.Combine(AppContext.BaseDirectory, "interfaces");
            if (Directory.Exists(bundled))
            {
                var existingNames = found.Select(Path.GetFileName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                found.AddRange(Directory.GetFiles(bundled, "*.fleti")
                    .Where(path => !existingNames.Contains(Path.GetFileName(path))));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // Missing bundled contracts is reported by normal diagnostics.
        }

        return found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Discovered contracts in precedence order: the project's generated <c>obj/Froglet/interfaces</c> first,
    /// then the rest as discovered. When two files declare one module — a project's generated copy and a
    /// repository's or the server's — the first is the one registered and the one navigation opens.
    /// </summary>
    public static IReadOnlyList<string> ByPrecedence(IReadOnlyList<string> discovered)
    {
        string generated = Path.Combine("obj", "Froglet", "interfaces");
        return discovered
            .Where(path => path.Contains(generated, StringComparison.OrdinalIgnoreCase))
            .Concat(discovered.Where(path => !path.Contains(generated, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    /// <summary>Whether a path names a <c>.fleti</c> contract rather than Froglet source.</summary>
    public static bool IsInterfacePath(string path) =>
        string.Equals(Path.GetExtension(path), ".fleti", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The project a file belongs to: the folder of the nearest <c>project.pad</c> or <c>*.frogproj</c>
    /// above it — and, for a file inside an installed package (<c>.frog/packages/&lt;name&gt;/</c>), the project
    /// that installed it, not the package's own manifest. <see langword="null"/> for a loose file.
    /// </summary>
    public static string? ProjectDirectoryOf(string filePath)
    {
        try
        {
            string full = Path.GetFullPath(filePath);
            string marker = $"{Path.DirectorySeparatorChar}.frog{Path.DirectorySeparatorChar}packages{Path.DirectorySeparatorChar}";
            int installed = full.IndexOf(marker, StringComparison.Ordinal);
            if (installed > 0)
                return full[..installed];

            for (DirectoryInfo? directory = new FileInfo(full).Directory; directory is not null; directory = directory.Parent)
            {
                if (FletProjectManifest.ExistsIn(directory.FullName) ||
                    directory.EnumerateFiles("*.frogproj").Any())
                {
                    return directory.FullName;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // No readable project above: the file is treated as loose.
        }

        return null;
    }
}
