using Froglet.Compilation.Semantics;
using Froglet.LanguageServer.Documents;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>One entry offered in a completion list, before it becomes protocol.</summary>
/// <param name="SortText">
/// The key an editor breaks ties on between equally good matches; <see langword="null"/> sorts by label.
/// </param>
public sealed record CompletionEntry(
    string Label,
    CompletionEntryKind Kind,
    string? Detail,
    string? Documentation,
    string? SortText = null);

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
    Struct,
    Enum,
    EnumMember,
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

        return CompletionContext.Classify(tree, offset) switch
        {
            CompletionPosition.Member => CompleteMembers(library),
            CompletionPosition.Type => CompleteTypes(tree, library),
            // `Float x = 1` begins with a type, so a statement's first word may be one.
            CompletionPosition.StatementStart => CompleteNames(tree, offset, library, includeBuiltInTypes: true),
            _ => CompleteNames(tree, offset, library, includeBuiltInTypes: false),
        };
    }

    private static IReadOnlyList<CompletionEntry> CompleteNames(
        SyntaxTree tree, int offset, StandardLibraryIndex library, bool includeBuiltInTypes)
    {
        List<CompletionEntry> entries = [];

        foreach ((string word, string description) in FrogletKeywords.All)
            entries.Add(new CompletionEntry(word, CompletionEntryKind.Keyword, null, description));

        if (includeBuiltInTypes)
            entries.AddRange(FrogletBuiltInTypes.Entries);

        List<Declaration> inScope = DeclarationIndex.InScopeAt(DeclarationIndex.Build(tree.Root), offset).ToList();
        foreach (Declaration declaration in inScope)
        {
            if (declaration.Name.Length == 0 || declaration.Kind == DeclarationKind.Constructor)
                continue;

            // One entry per name; an overloaded name says how many overloads it has.
            int overloads = inScope.Count(other => other.Name == declaration.Name && other.Kind == declaration.Kind);
            entries.Add(new CompletionEntry(
                declaration.Name, ToCompletionKind(declaration.Kind),
                overloads > 1 ? $"{declaration.Detail} (+{overloads - 1} overload{(overloads > 2 ? "s" : "")})"
                    : declaration.Detail,
                null));
        }

        foreach (LibraryEntry entry in library.Globals)
        {
            // At a statement start the built-in types are already offered, and a library global named like one —
            // a native type, or a conversion such as `Int`, `Float` or `String` — would only repeat the same word.
            if (includeBuiltInTypes && FrogletBuiltInTypes.IsBuiltInName(entry.Name))
                continue;

            entries.Add(new CompletionEntry(
                entry.Name, ToCompletionKind(entry.Kind), entry.Signature, entry.Summary));
        }

        foreach (LibraryEntry module in library.Modules)
            entries.Add(new CompletionEntry(module.Name, CompletionEntryKind.Module, null, null));

        return Deduplicate(entries);
    }

    /// <summary>
    /// Only types: the built-ins, the file's own classes, records, enums and interfaces, and the host's native
    /// types. Locals, functions and statements cannot be written where a type is expected.
    /// </summary>
    private static IReadOnlyList<CompletionEntry> CompleteTypes(SyntaxTree tree, StandardLibraryIndex library)
    {
        // Bare forms before nullable ones, and both before the `fun` of a function type: with `Fl` typed, `Float`
        // is the likelier answer than `Float?`, and editors break ties between equal matches on this key.
        List<CompletionEntry> entries = [];

        foreach (CompletionEntry type in FrogletBuiltInTypes.Entries)
            entries.Add(type with { SortText = $"0{type.Label}" });

        foreach (Declaration declaration in DeclarationIndex.Flatten(DeclarationIndex.Build(tree.Root)))
        {
            if (declaration.Name.Length == 0 || !IsTypeDeclaration(declaration.Kind))
                continue;

            entries.Add(new CompletionEntry(
                declaration.Name,
                ToCompletionKind(declaration.Kind),
                declaration.Detail is null
                    ? DescribeKind(declaration.Kind)
                    : $"{DescribeKind(declaration.Kind)} {declaration.Detail}",
                null,
                $"0{declaration.Name}"));
        }

        foreach (LibraryEntry entry in library.Globals)
        {
            if (entry.Kind != LibraryEntryKind.Type || FrogletBuiltInTypes.IsBuiltInName(entry.Name))
                continue;

            entries.Add(new CompletionEntry(
                entry.Name, CompletionEntryKind.Class, $"module {entry.ModuleName}", entry.Summary, $"0{entry.Name}"));
        }

        // Keyed on the bare name so the nullable forms keep the bare order: `?` sorts after digits, and
        // `Float?` would otherwise trail `Float32?` and `Float64?`.
        foreach (CompletionEntry nullable in FrogletBuiltInTypes.NullableEntries)
            entries.Add(nullable with { SortText = $"1{nullable.Label.TrimEnd('?')}" });

        entries.Add(new CompletionEntry(
            "fun", CompletionEntryKind.Keyword, "fun(T): R", "A function type, such as `fun(Int): Bool`.", "2fun"));

        return Deduplicate(entries);
    }

    private static bool IsTypeDeclaration(DeclarationKind kind) =>
        kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Interface or
            DeclarationKind.Record or DeclarationKind.Enum;

    /// <summary>Hover information at an offset, or <see langword="null"/>.</summary>
    public HoverInfo? Hover(SyntaxTree tree, int offset, StandardLibraryIndex? library = null)
    {
        library ??= _library;

        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return null;

        // The callee of a call to an overloaded name is the overload the call reaches.
        if (CalledOverload(tree, offset, identifier) is { } called)
            return new HoverInfo($"{DescribeKind(called.Kind)} {called.Label}", called.Documentation, identifier.Span);

        // A name declared in this file wins over a native one: shadowing is the user's
        // intent, and reporting the library entry would describe something they cannot reach.
        // A binding that only lives here (a match arm's, an `is` test's) wins over an outer name.
        List<Declaration> candidates = DeclarationIndex
            .InScopeAt(DeclarationIndex.Build(tree.Root), offset)
            .Where(candidate => string.Equals(candidate.Name, identifier.Text, StringComparison.Ordinal))
            .ToList();
        Declaration? declaration = candidates.LastOrDefault(candidate => candidate.VisibleWithin is not null) ??
            candidates.FirstOrDefault();

        if (declaration is not null)
        {
            // Inside an arm whose type pattern tests this very variable, the variable is that type.
            if (declaration.NameSpan != identifier.Span &&
                declaration.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter &&
                NarrowedTypeAt(tree.Root, offset, identifier.Text) is { } narrowed)
            {
                string declared = declaration.Detail is null ? "untyped" : $"`{declaration.Detail}`";
                return new HoverInfo(
                    $"{DescribeKind(declaration.Kind)} {declaration.Name}: {narrowed}",
                    $"Narrowed to `{narrowed}` in this match arm; declared {declared}.",
                    identifier.Span);
            }

            // A smart cast or a narrowing after an exit (FletNarrowingAnalysis, the compiler's own analysis).
            if (declaration.NameSpan != identifier.Span &&
                declaration.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter)
            {
                FletNarrowingAnalysis narrowing = FletNarrowingAnalysis.Analyze(tree);
                IReadOnlyList<FletNarrowingFact> facts = narrowing.FindFacts(identifier.Text, identifier.Span.Start);
                string declared = declaration.Detail is null ? "untyped" : $"`{declaration.Detail}`";
                if (facts.Count > 0)
                {
                    FletNarrowingFact innermost = facts[^1];
                    string narrowedType = facts.LastOrDefault(fact => fact.TypeName is not null)?.TypeName is { } tested
                        ? tested.TrimEnd('?')
                        : declaration.Detail?.TrimEnd('?') ?? "Any";
                    int line = tree.Text.GetPosition(innermost.Test.Start).Line;
                    return new HoverInfo(
                        $"{DescribeKind(declaration.Kind)} {declaration.Name}: {narrowedType}",
                        $"Narrowed to `{narrowedType}` by the test on line {line}; declared {declared}.",
                        identifier.Span);
                }
                if (narrowing.FindLost(identifier.Text, identifier.Span.Start) is { } lost)
                {
                    return new HoverInfo(
                        $"{DescribeKind(declaration.Kind)} {declaration.Name}{FormatDetail(declaration)}",
                        $"Not narrowed here by the test on line {tree.Text.GetPosition(lost.Test.Start).Line}: " +
                        $"{lost.Reason}.",
                        identifier.Span);
                }
            }

            return new HoverInfo(
                $"{DescribeKind(declaration.Kind)} {declaration.Name}{FormatDetail(declaration)}",
                null,
                identifier.Span);
        }

        LibraryEntry? entry = library.FindGlobal(identifier.Text) ?? library.FindAnyMember(identifier.Text);
        if (entry is null)
            return null;

        string owner = entry.DeclaringTypeName is null ? entry.ModuleName : entry.DeclaringTypeName;
        return new HoverInfo($"{entry.Signature}", $"*{owner}*{FormatSummary(entry.Summary)}", identifier.Span);
    }

    /// <summary>
    /// A declaration's detail as hover shows it: a signature follows the name directly, a type after a colon.
    /// </summary>
    private static string FormatDetail(Declaration declaration) =>
        declaration.Detail is null
            ? string.Empty
            : declaration.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter or
                DeclarationKind.Field
                ? $": {declaration.Detail}"
                : declaration.Detail.StartsWith('(') ? declaration.Detail : $" {declaration.Detail}";

    /// <summary>
    /// The type the innermost match arm around <paramref name="offset"/> narrows <paramref name="name"/> to, when
    /// that match tests the variable itself with a type pattern (<c>match (thing) { Enemy e =&gt; … }</c>).
    /// </summary>
    internal static string? NarrowedTypeAt(SyntaxNode root, int offset, string name)
    {
        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(root, offset);
        for (int index = path.Count - 1; index > 0; index--)
        {
            if (path[index] is not MatchArmSyntax { VariantPattern: TypePatternSyntax pattern } arm)
                continue;
            ExpressionSyntax? subject = path[index - 1] switch
            {
                MatchExpressionSyntax match => match.Subject,
                MatchStatementSyntax match => match.Subject,
                _ => null,
            };
            if (subject is NameExpressionSyntax subjectName &&
                string.Equals(subjectName.IdentifierToken.Text, name, StringComparison.Ordinal) &&
                !SyntaxNavigator.Contains(pattern.Span, offset) && SyntaxNavigator.Contains(arm.Span, offset))
            {
                return pattern.Type.Name;
            }
        }
        return null;
    }

    /// <summary>The span where the name at an offset is declared, within this file.</summary>
    public TextSpan? Definition(SyntaxTree tree, int offset)
    {
        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return null;

        if (CalledOverload(tree, offset, identifier) is { } called)
            return called.NameSpan;

        List<Declaration> candidates = DeclarationIndex
            .InScopeAt(DeclarationIndex.Build(tree.Root), offset)
            .Where(candidate => string.Equals(candidate.Name, identifier.Text, StringComparison.Ordinal))
            .ToList();
        Declaration? declaration = candidates.LastOrDefault(candidate => candidate.VisibleWithin is not null) ??
            candidates.FirstOrDefault();

        return declaration?.NameSpan;
    }

    private sealed record CalledCallable(string Label, DeclarationKind Kind, TextSpan NameSpan, string? Documentation);

    /// <summary>
    /// When <paramref name="identifier"/> names the callee of a call (<c>describe(...)</c>, <c>p.move(...)</c>,
    /// <c>Point.polar(...)</c>) and the file declares several overloads of it, the one the call reaches.
    /// </summary>
    private static CalledCallable? CalledOverload(SyntaxTree tree, int offset, SyntaxToken identifier)
    {
        CallExpressionSyntax? call = SyntaxNavigator.PathTo(tree.Root, offset)
            .OfType<CallExpressionSyntax>()
            .LastOrDefault(candidate => candidate.Target switch
            {
                NameExpressionSyntax name => name.IdentifierToken.Span == identifier.Span,
                MemberAccessExpressionSyntax member => member.NameToken.Span == identifier.Span,
                _ => false
            });
        if (call is null)
            return null;
        IReadOnlyList<OverloadPicker.Callable> callables = OverloadPicker.CandidatesFor(tree, call);
        if (callables.Count < 2)
            return null;
        OverloadPicker.Callable picked = callables[OverloadPicker.Pick(tree, call, callables)];
        return new CalledCallable(picked.Label, picked.Kind, picked.NameSpan,
            $"*{callables.Count} overloads*");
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
        DeclarationKind.Class => CompletionEntryKind.Class,
        DeclarationKind.Struct or DeclarationKind.Record => CompletionEntryKind.Struct,
        DeclarationKind.Enum => CompletionEntryKind.Enum,
        DeclarationKind.EnumMember => CompletionEntryKind.EnumMember,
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
        DeclarationKind.Record => "record",
        DeclarationKind.Enum => "enum",
        DeclarationKind.EnumMember => "variant",
        DeclarationKind.Parameter => "parameter",
        DeclarationKind.Field => "field",
        DeclarationKind.Event => "on",
        _ => "var",
    };
}
