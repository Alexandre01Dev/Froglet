using Froglet.LanguageServer.Documents;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>One entry offered in a completion list, before it becomes protocol.</summary>
public sealed record CompletionEntry(
    string Label,
    CompletionEntryKind Kind,
    string? Detail,
    string? Documentation);

/// <summary>What a completion entry denotes.</summary>
public enum CompletionEntryKind
{
    Keyword,
    Variable,
    Constant,
    Function,
    Method,
    Property,
    Class,
    Interface,
    Parameter,
    Field,
    Event,
    Module,
}

/// <summary>What hovering a name produces.</summary>
public sealed record HoverInfo(string Signature, string? Documentation, TextSpan Span);

/// <summary>
/// Completion, hover and definition, computed from a parsed tree.
/// </summary>
/// <remarks>
/// Everything here works from the syntax tree and the host's native surface, never from the
/// compiled output — because all three features are wanted precisely when the file does not
/// compile.
/// </remarks>
public sealed class LanguageFeatures
{
    private readonly StandardLibraryIndex _library;

    public LanguageFeatures(StandardLibraryIndex library) => _library = library;

    /// <summary>The host's native surface, shared with the features that need it directly.</summary>
    public StandardLibraryIndex Library => _library;

    /// <summary>Completion at an offset.</summary>
    public IReadOnlyList<CompletionEntry> Complete(
        SyntaxTree tree, int offset, StandardLibraryIndex? library = null)
    {
        // The index is per document, not per server: two projects open at once may expose
        // different native surfaces, and offering one project's engine functions inside the
        // other's file would be worse than offering none.
        library ??= _library;

        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);

        // After a dot, the only sensible answers are members. Offering keywords and locals
        // there is what makes a completion list feel like it is guessing.
        MemberAccessExpressionSyntax? access = SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(path);
        if (access is not null && offset >= access.DotToken.Span.End)
            return CompleteMembers(library);

        List<CompletionEntry> entries = [];

        foreach ((string word, string description) in FrogletKeywords.All)
            entries.Add(new CompletionEntry(word, CompletionEntryKind.Keyword, null, description));

        foreach (Declaration declaration in DeclarationIndex.InScopeAt(DeclarationIndex.Build(tree.Root), offset))
        {
            if (declaration.Name.Length == 0)
                continue;

            entries.Add(new CompletionEntry(
                declaration.Name, ToCompletionKind(declaration.Kind), declaration.Detail, null));
        }

        foreach (LibraryEntry entry in library.Globals)
        {
            entries.Add(new CompletionEntry(
                entry.Name, ToCompletionKind(entry.Kind), entry.Signature, entry.Summary));
        }

        foreach (LibraryEntry module in library.Modules)
            entries.Add(new CompletionEntry(module.Name, CompletionEntryKind.Module, null, null));

        return Deduplicate(entries);
    }

    /// <summary>Hover information at an offset, or <see langword="null"/>.</summary>
    public HoverInfo? Hover(SyntaxTree tree, int offset, StandardLibraryIndex? library = null)
    {
        library ??= _library;

        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return null;

        // A name declared in this file wins over a native one: shadowing is the user's
        // intent, and reporting the library entry would describe something they cannot reach.
        Declaration? declaration = DeclarationIndex
            .InScopeAt(DeclarationIndex.Build(tree.Root), offset)
            .FirstOrDefault(candidate => string.Equals(candidate.Name, identifier.Text, StringComparison.Ordinal));

        if (declaration is not null)
        {
            return new HoverInfo(
                $"{DescribeKind(declaration.Kind)} {declaration.Name}{declaration.Detail}",
                null,
                identifier.Span);
        }

        LibraryEntry? entry = library.FindGlobal(identifier.Text) ?? library.FindAnyMember(identifier.Text);
        if (entry is null)
            return null;

        string owner = entry.DeclaringTypeName is null ? entry.ModuleName : entry.DeclaringTypeName;
        return new HoverInfo($"{entry.Signature}", $"*{owner}*{FormatSummary(entry.Summary)}", identifier.Span);
    }

    /// <summary>The span where the name at an offset is declared, within this file.</summary>
    public TextSpan? Definition(SyntaxTree tree, int offset)
    {
        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return null;

        Declaration? declaration = DeclarationIndex
            .InScopeAt(DeclarationIndex.Build(tree.Root), offset)
            .FirstOrDefault(candidate => string.Equals(candidate.Name, identifier.Text, StringComparison.Ordinal));

        return declaration?.NameSpan;
    }

    /// <summary>The declarations of a document, as a tree.</summary>
    public IReadOnlyList<Declaration> Symbols(SyntaxTree tree) => DeclarationIndex.Build(tree.Root);

    private static IReadOnlyList<CompletionEntry> CompleteMembers(StandardLibraryIndex library)
    {
        // Without a type checker exposed for partial trees, the honest answer is every member
        // the host knows, deduplicated by name. It is broader than a typed list would be and
        // never wrong in the other direction — a member that exists is never withheld.
        List<CompletionEntry> entries = [];

        foreach ((string typeName, IReadOnlyList<LibraryEntry> members) in library.MembersByType)
        {
            foreach (LibraryEntry member in members)
            {
                entries.Add(new CompletionEntry(
                    member.Name,
                    ToCompletionKind(member.Kind),
                    member.Signature,
                    $"*{typeName}*{FormatSummary(member.Summary)}"));
            }
        }

        return Deduplicate(entries);
    }

    private static string FormatSummary(string? summary) =>
        string.IsNullOrWhiteSpace(summary) ? string.Empty : $"\n\n{summary}";

    private static IReadOnlyList<CompletionEntry> Deduplicate(IEnumerable<CompletionEntry> entries)
    {
        Dictionary<string, CompletionEntry> unique = new(StringComparer.Ordinal);

        foreach (CompletionEntry entry in entries)
            unique.TryAdd($"{entry.Kind}:{entry.Label}", entry);

        return unique.Values.OrderBy(entry => entry.Label, StringComparer.Ordinal).ToArray();
    }

    private static CompletionEntryKind ToCompletionKind(DeclarationKind kind) => kind switch
    {
        DeclarationKind.Constant => CompletionEntryKind.Constant,
        DeclarationKind.Function => CompletionEntryKind.Function,
        DeclarationKind.Method or DeclarationKind.Constructor => CompletionEntryKind.Method,
        DeclarationKind.Class or DeclarationKind.Struct => CompletionEntryKind.Class,
        DeclarationKind.Interface => CompletionEntryKind.Interface,
        DeclarationKind.Parameter => CompletionEntryKind.Parameter,
        DeclarationKind.Field => CompletionEntryKind.Field,
        DeclarationKind.Event => CompletionEntryKind.Event,
        DeclarationKind.Import => CompletionEntryKind.Module,
        _ => CompletionEntryKind.Variable,
    };

    private static CompletionEntryKind ToCompletionKind(LibraryEntryKind kind) => kind switch
    {
        LibraryEntryKind.Method => CompletionEntryKind.Method,
        LibraryEntryKind.Property => CompletionEntryKind.Property,
        LibraryEntryKind.Type => CompletionEntryKind.Class,
        LibraryEntryKind.Event => CompletionEntryKind.Event,
        LibraryEntryKind.Module => CompletionEntryKind.Module,
        _ => CompletionEntryKind.Function,
    };

    private static string DescribeKind(DeclarationKind kind) => kind switch
    {
        DeclarationKind.Constant => "const",
        DeclarationKind.Function or DeclarationKind.Method => "fun",
        DeclarationKind.Class => "class",
        DeclarationKind.Struct => "struct",
        DeclarationKind.Interface => "interface",
        DeclarationKind.Parameter => "paramètre",
        DeclarationKind.Field => "champ",
        DeclarationKind.Event => "on",
        _ => "var",
    };
}
