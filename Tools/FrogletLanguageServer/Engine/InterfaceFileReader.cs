using System.Text;
using System.Text.RegularExpressions;
using Froglet.LanguageServer.Language;

namespace Froglet.LanguageServer.Engine;

/// <summary>One declared parameter of a native function, member or event.</summary>
public sealed record InterfaceParameter(string Name, string TypeName, bool IsOptional, string? Description);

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
}

/// <summary>Parses a declared parameter list such as <c>x: Number, texture?: Any</c>.</summary>
public static class InterfaceParameters
{
    public static IReadOnlyList<InterfaceParameter> Parse(string declaration, IReadOnlyDictionary<string, string> docs)
    {
        string inside = declaration.Trim();
        if (inside.Length == 0)
            return [];

        List<InterfaceParameter> parameters = [];

        foreach (string part in inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string text = part;
            string name = text;
            string type = "Any";

            int colon = text.IndexOf(':');
            if (colon > 0)
            {
                name = text[..colon].Trim();
                type = text[(colon + 1)..].Trim();
            }

            bool optional = name.EndsWith('?') || type.EndsWith('?');
            name = name.TrimEnd('?').Trim();
            type = type.TrimEnd('?').Trim();

            if (name.Length == 0)
                continue;

            parameters.Add(new InterfaceParameter(
                name, type.Length == 0 ? "Any" : type, optional, docs.GetValueOrDefault(name)));
        }

        return parameters;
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
    // native fun createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite;
    // The return type may be generic: native fun range(start: Int, end: Int, step?: Int): List<Int>;
    private static readonly Regex FunctionPattern = new(
        @"^\s*native\s+fun\s+(?<name>[\w.]+)\s*\((?<parameters>[^)]*)\)\s*(:\s*(?<returns>[\w?\[\]<>, ]+?))?\s*;",
        RegexOptions.Compiled);

    // native event game.update(dt: Float);
    private static readonly Regex EventPattern = new(
        @"^\s*native\s+event\s+(?<name>[\w.]+)\s*\((?<parameters>[^)]*)\)\s*;",
        RegexOptions.Compiled);

    // native type Sprite { … }
    private static readonly Regex TypePattern = new(
        @"^\s*native\s+(type|class|struct)\s+(?<name>\w+)\s*\{?",
        RegexOptions.Compiled);

    // Inside a type block: native fun move(...): Void;  /  native var x: Float;
    private static readonly Regex MemberFunctionPattern = new(
        @"^\s*native\s+(fun\s+)?(?<name>\w+)\s*\((?<parameters>[^)]*)\)\s*(:\s*(?<returns>[\w?\[\]<>, ]+?))?\s*;",
        RegexOptions.Compiled);

    private static readonly Regex MemberPropertyPattern = new(
        @"^\s*native\s+(var|val|property)\s+(?<name>\w+)\s*:\s*(?<type>[\w?\[\]]+)\s*;",
        RegexOptions.Compiled);

    private static readonly Regex ModulePattern = new(@"^\s*module\s+(?<name>[\w.]+)\s*;", RegexOptions.Compiled);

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

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            string trimmed = line.Trim();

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

                // `@param nom Description.` documents one parameter; the rest documents the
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
                    currentType = null;
                    depth = 0;
                    documentation.Clear();
                    continue;
                }

                AddMember(members, currentType, moduleName, trimmed, Take(documentation));
                continue;
            }

            if (TypePattern.Match(line) is { Success: true } type)
            {
                currentType = type.Groups["name"].Value;
                depth = Math.Max(1, Count(trimmed, '{') - Count(trimmed, '}'));

                globals.Add(new LibraryEntry(
                    currentType, moduleName, LibraryEntryKind.Type, currentType, Take(documentation), null, null));
                continue;
            }

            if (EventPattern.Match(line) is { Success: true } @event)
            {
                string name = @event.Groups["name"].Value;
                string summary = Take(documentation) ?? $"Native event '{name}'.";

                result.ParametersByName[name] =
                    InterfaceParameters.Parse(@event.Groups["parameters"].Value, parameterDocs);
                result.SummaryByName[name] = summary;
                parameterDocs.Clear();

                globals.Add(new LibraryEntry(
                    name, moduleName, LibraryEntryKind.Event,
                    $"{name}({@event.Groups["parameters"].Value.Trim()})", summary, null, null));
                continue;
            }

            if (FunctionPattern.Match(line) is { Success: true } function)
            {
                string name = function.Groups["name"].Value;
                string returns = function.Groups["returns"].Value;

                result.ParametersByName[name] =
                    InterfaceParameters.Parse(function.Groups["parameters"].Value, parameterDocs);
                parameterDocs.Clear();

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

        return parsed;
    }

    private static void AddMember(
        Dictionary<string, List<LibraryEntry>> members,
        string typeName,
        string moduleName,
        string line,
        string? documentation)
    {
        if (!members.TryGetValue(typeName, out List<LibraryEntry>? list))
            members[typeName] = list = [];

        if (MemberPropertyPattern.Match(line) is { Success: true } property)
        {
            string name = property.Groups["name"].Value;
            list.Add(new LibraryEntry(
                name, moduleName, LibraryEntryKind.Property,
                $"{name}: {property.Groups["type"].Value}", documentation,
                property.Groups["type"].Value, typeName));
            return;
        }

        if (MemberFunctionPattern.Match(line) is { Success: true } method)
        {
            string name = method.Groups["name"].Value;
            string returns = method.Groups["returns"].Value;

            list.Add(new LibraryEntry(
                name, moduleName, LibraryEntryKind.Method,
                $"{name}({method.Groups["parameters"].Value.Trim()})"
                    + (returns.Length > 0 ? $": {returns}" : string.Empty),
                documentation,
                returns.Length > 0 ? returns : null,
                typeName));
        }
    }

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

    private static IReadOnlyList<string> DiscoverUncached(string sourceFilePath)
    {
        List<string> found = [];

        try
        {
            DirectoryInfo? directory = new FileInfo(Path.GetFullPath(sourceFilePath)).Directory;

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
}
