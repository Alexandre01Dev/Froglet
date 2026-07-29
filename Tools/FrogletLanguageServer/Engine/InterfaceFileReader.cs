using System.Text;
using System.Text.RegularExpressions;
using Froglet.LanguageServer.Language;

namespace Froglet.LanguageServer.Engine;

/// <summary>Everything one <c>.fleti</c> interface file declares.</summary>
public sealed record InterfaceModule(
    string ModuleName,
    IReadOnlyList<LibraryEntry> Globals,
    IReadOnlyDictionary<string, IReadOnlyList<LibraryEntry>> MembersByType);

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
    private static readonly Regex FunctionPattern = new(
        @"^\s*native\s+fun\s+(?<name>[\w.]+)\s*\((?<parameters>[^)]*)\)\s*(:\s*(?<returns>[\w?\[\]]+))?\s*;",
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
        @"^\s*native\s+(fun\s+)?(?<name>\w+)\s*\((?<parameters>[^)]*)\)\s*(:\s*(?<returns>[\w?\[\]]+))?\s*;",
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
        string? currentType = null;
        int depth = 0;

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            string trimmed = line.Trim();

            // Doc comments accumulate until the declaration they belong to consumes them.
            if (trimmed.StartsWith("///", StringComparison.Ordinal))
            {
                documentation.AppendLine(trimmed[3..].Trim());
                continue;
            }

            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;

            if (ModulePattern.Match(line) is { Success: true } module)
            {
                moduleName = module.Groups["name"].Value;
                documentation.Clear();
                continue;
            }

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
                globals.Add(new LibraryEntry(
                    name, moduleName, LibraryEntryKind.Event,
                    $"{name}({@event.Groups["parameters"].Value.Trim()})", Take(documentation), null, null));
                continue;
            }

            if (FunctionPattern.Match(line) is { Success: true } function)
            {
                string name = function.Groups["name"].Value;
                string returns = function.Groups["returns"].Value;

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
        }

        return new InterfaceModule(
            moduleName,
            globals,
            members.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<LibraryEntry>)pair.Value,
                StringComparer.Ordinal));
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

        return found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
    }
}
