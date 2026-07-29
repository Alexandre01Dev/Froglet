using System.Collections.Concurrent;
using Froglet.LanguageServer.Language;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Engine;

/// <summary>What kind of engine value belongs in a given string argument.</summary>
public enum EngineValueKind
{
    None,
    EntityName,
    ComponentType,
    ComponentProperty,
    AssetPath,
}

/// <summary>A string argument the caret is inside, and what belongs there.</summary>
public sealed record EngineSlot(EngineValueKind Kind, TextSpan Span, string CurrentText, string? ComponentHint);

/// <summary>
/// The part of this server a generic language server cannot replace.
/// </summary>
/// <remarks>
/// <para>
/// A generic server can say <c>find</c> takes a string. Only this one can say <i>which</i>
/// strings will match something in the scene the user has open, which asset paths exist on
/// disk, and which component names the project actually uses.
/// </para>
/// <para>
/// Which argument means what is decided from the <b>parameter names the host declares</b>
/// (<c>name</c>, <c>component</c>, <c>property</c>, <c>texture</c>), not from a hardcoded list
/// of function names. A new engine function that declares a <c>texture</c> parameter gets
/// asset completion without anything here changing.
/// </para>
/// </remarks>
public sealed class EngineAwareness
{
    /// <summary>Host parameter names that denote an asset path.</summary>
    private static readonly string[] AssetParameterNames =
        ["texture", "path", "asset", "file", "sound", "image", "sprite", "font", "model"];

    private readonly StandardLibraryIndex _library;
    private readonly ConcurrentDictionary<string, CachedProject> _projects = new(StringComparer.Ordinal);

    public EngineAwareness(StandardLibraryIndex library) => _library = library;

    /// <summary>
    /// The project governing a file, reloaded when its manifest or scenes changed on disk.
    /// </summary>
    /// <remarks>
    /// Cached because scanning asset roots touches the file system, and invalidated by the
    /// newest write time under the project rather than by a timer: renaming an entity in the
    /// Studio should show up in completion on the next keystroke, not thirty seconds later.
    /// </remarks>
    public StudioProject? ProjectFor(string sourceFilePath)
    {
        StudioProject? discovered = _projects.TryGetValue(sourceFilePath, out CachedProject? cached)
            ? cached.Project
            : StudioProject.Discover(sourceFilePath);

        if (discovered is null)
            return null;

        DateTime stamp = NewestWrite(discovered);

        if (cached is not null && cached.Project is not null && cached.Stamp == stamp)
            return cached.Project;

        StudioProject? reloaded = StudioProject.Load(discovered.ManifestPath) ?? discovered;
        _projects[sourceFilePath] = new CachedProject(reloaded, NewestWrite(reloaded));
        return reloaded;
    }

    /// <summary>The string argument the caret sits in, and what belongs there.</summary>
    public EngineSlot? SlotAt(SyntaxTree tree, int offset)
    {
        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);
        CallExpressionSyntax? call = SyntaxNavigator.NearestAncestor<CallExpressionSyntax>(path);

        if (call is null || offset <= call.OpenParenthesisToken.Span.Start)
            return null;

        // Which argument the caret is in, and the literal it is inside (which may be an
        // unterminated string the user is still typing).
        int index = -1;
        LiteralExpressionSyntax? literal = null;

        for (int position = 0; position < call.Arguments.Count; position++)
        {
            ExpressionSyntax argument = call.Arguments[position];
            if (!SyntaxNavigator.Contains(argument.Span, offset))
                continue;

            index = position;
            literal = argument as LiteralExpressionSyntax;
            break;
        }

        if (index < 0)
        {
            // Typing the first character of a brand-new argument: count the commas instead.
            index = CountArgumentsBefore(call, offset);
        }

        (string? function, string? receiverHint) = DescribeTarget(call);
        if (function is null)
            return null;

        string? parameterName = ParameterNameAt(function, index);
        if (parameterName is null)
            return null;

        EngineValueKind kind = ClassifyParameter(function, parameterName);
        if (kind == EngineValueKind.None)
            return null;

        TextSpan span = literal?.Span ?? new TextSpan(offset, 0);
        string text = literal is null ? string.Empty : Unquote(literal.LiteralToken.Text);

        return new EngineSlot(kind, span, text, ComponentHintFor(call, kind) ?? receiverHint);
    }

    /// <summary>Engine-aware completion for a slot.</summary>
    public IReadOnlyList<CompletionEntry> Complete(EngineSlot slot, StudioProject? project)
    {
        if (project is null)
            return [];

        return slot.Kind switch
        {
            EngineValueKind.EntityName => project.Entities
                .DistinctBy(entity => entity.Name, StringComparer.Ordinal)
                .Select(entity => new CompletionEntry(
                    entity.Name,
                    CompletionEntryKind.Variable,
                    $"entité de « {entity.SceneName} »",
                    entity.ComponentTypes.Count == 0
                        ? null
                        : $"Composants : {string.Join(", ", entity.ComponentTypes)}"))
                .ToArray(),

            EngineValueKind.ComponentType => project.ComponentTypes
                .Select(component => new CompletionEntry(
                    component, CompletionEntryKind.Class, "composant du projet", null))
                .ToArray(),

            EngineValueKind.ComponentProperty => PropertiesFor(project, slot.ComponentHint)
                .Select(property => new CompletionEntry(
                    property, CompletionEntryKind.Property, slot.ComponentHint, null))
                .ToArray(),

            EngineValueKind.AssetPath => project.Assets
                .Select(asset => new CompletionEntry(
                    asset, CompletionEntryKind.Field, "asset du projet", null))
                .ToArray(),

            _ => [],
        };
    }

    /// <summary>
    /// Diagnostics only this server can produce: a script naming an asset that is not there.
    /// </summary>
    /// <remarks>
    /// Restricted to asset paths on purpose. An entity name that matches nothing today is not
    /// necessarily wrong — entities are created at runtime by <c>spawn</c> — whereas an asset
    /// path is resolved against the file system and a missing file is a certain failure.
    /// </remarks>
    public IReadOnlyList<(TextSpan Span, string Message)> MissingAssets(SyntaxTree tree, StudioProject? project)
    {
        if (project is null)
            return [];

        List<(TextSpan, string)> problems = [];

        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            if (node is not CallExpressionSyntax call)
                continue;

            (string? function, _) = DescribeTarget(call);
            if (function is null)
                continue;

            for (int index = 0; index < call.Arguments.Count; index++)
            {
                if (call.Arguments[index] is not LiteralExpressionSyntax literal
                    || literal.LiteralToken.Kind != SyntaxKind.StringToken)
                {
                    continue;
                }

                string? parameterName = ParameterNameAt(function, index);
                if (parameterName is null || ClassifyParameter(function, parameterName) != EngineValueKind.AssetPath)
                    continue;

                string path = Unquote(literal.LiteralToken.Text);
                if (path.Length == 0 || project.HasAsset(path))
                    continue;

                problems.Add((
                    literal.Span,
                    $"L'asset « {path} » est introuvable dans le projet « {project.Name} »."));
            }
        }

        return problems;
    }

    private static IReadOnlyList<string> PropertiesFor(StudioProject project, string? component)
    {
        if (component is not null
            && project.PropertiesByComponent.TryGetValue(component, out IReadOnlyList<string>? properties))
        {
            return properties;
        }

        // No component named yet: every property the project uses, which is still far better
        // than the nothing a generic server would offer.
        return project.PropertiesByComponent.Values
            .SelectMany(names => names)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The function or method being called, and the component named earlier if any.</summary>
    private static (string? Name, string? Receiver) DescribeTarget(CallExpressionSyntax call) => call.Target switch
    {
        NameExpressionSyntax name => (name.IdentifierToken.Text, null),
        MemberAccessExpressionSyntax member => (member.NameToken.Text, null),
        _ => (null, null),
    };

    /// <summary>
    /// For <c>entity.set("Sprite", "Layer", …)</c>, the component named in the first argument,
    /// so the property list can be narrowed to it.
    /// </summary>
    private static string? ComponentHintFor(CallExpressionSyntax call, EngineValueKind kind)
    {
        if (kind != EngineValueKind.ComponentProperty || call.Arguments.Count == 0)
            return null;

        return call.Arguments[0] is LiteralExpressionSyntax first
            ? Unquote(first.LiteralToken.Text)
            : null;
    }

    private static int CountArgumentsBefore(CallExpressionSyntax call, int offset) =>
        call.Arguments.Count(argument => argument.Span.End <= offset && argument.Span.Length > 0);

    /// <summary>
    /// The name the host gave to a function's nth parameter.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="EngineSignatures"/> is consulted first, and that ordering was forced by a
    /// collision: the standard library also has a member called <c>set</c>, so asking the host
    /// first made <c>entity.set("Sprite", …)</c> resolve to the wrong signature and lose
    /// component completion entirely.
    /// </para>
    /// <para>
    /// Disambiguating properly needs the receiver's type, which this server cannot infer on a
    /// partial tree. Preferring the engine meaning for the handful of names in that table is
    /// the better default for a file inside a Studio project, and those names are few and
    /// explicit precisely so the guess stays small.
    /// </para>
    /// </remarks>
    private string? ParameterNameAt(string function, int index)
    {
        if (EngineSignatures.ParameterAt(function, index) is { } engineParameter)
            return engineParameter;

        LibraryEntry? entry = _library.FindGlobal(function) ?? _library.FindAnyMember(function);
        if (entry is null)
            return null;

        // The host's declared signature is the source of truth for parameter names, so this
        // never drifts from what the engine actually exposes.
        int open = entry.Signature.IndexOf('(');
        int close = entry.Signature.LastIndexOf(')');
        if (open < 0 || close <= open)
            return null;

        string[] parameters = entry.Signature[(open + 1)..close]
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (index < 0 || index >= parameters.Length)
            return null;

        string parameter = parameters[index];
        int colon = parameter.IndexOf(':');
        return (colon > 0 ? parameter[..colon] : parameter).Trim().TrimEnd('?');
    }

    private static EngineValueKind ClassifyParameter(string function, string parameterName)
    {
        if (AssetParameterNames.Contains(parameterName, StringComparer.OrdinalIgnoreCase))
            return EngineValueKind.AssetPath;

        return parameterName.ToLowerInvariant() switch
        {
            "component" => EngineValueKind.ComponentType,
            "property" => EngineValueKind.ComponentProperty,
            // `name` means an entity only where the engine uses it that way; elsewhere it is
            // an ordinary string and offering scene entities would be noise.
            "name" when function is "find" or "spawn" => EngineValueKind.EntityName,
            _ => EngineValueKind.None,
        };
    }

    private static string Unquote(string literal)
    {
        string text = literal;

        if (text.StartsWith('"'))
            text = text[1..];
        if (text.EndsWith('"') && text.Length > 0)
            text = text[..^1];

        return text;
    }

    private sealed record CachedProject(StudioProject? Project, DateTime Stamp);

    /// <summary>
    /// Newest write time across the manifest, the scenes, and every directory in the project.
    /// </summary>
    /// <remarks>
    /// Directories are included because adding or removing a file updates its parent's write
    /// time and nothing else: watching only the manifest and the scenes meant a newly dropped
    /// asset never showed up in completion.
    /// </remarks>
    private static DateTime NewestWrite(StudioProject project)
    {
        try
        {
            DateTime newest = File.GetLastWriteTimeUtc(project.ManifestPath);

            foreach (string scene in Directory
                         .EnumerateFiles(project.Directory, "*.frogscene", SearchOption.AllDirectories))
            {
                DateTime written = File.GetLastWriteTimeUtc(scene);
                if (written > newest)
                    newest = written;
            }

            foreach (string folder in Directory
                         .EnumerateDirectories(project.Directory, "*", SearchOption.AllDirectories)
                         .Append(project.Directory))
            {
                DateTime written = Directory.GetLastWriteTimeUtc(folder);
                if (written > newest)
                    newest = written;
            }

            return newest;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }
}
