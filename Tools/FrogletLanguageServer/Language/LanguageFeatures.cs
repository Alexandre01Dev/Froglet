using Froglet.Compilation;
using Froglet.Compilation.Semantics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Workspace;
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
        SyntaxTree tree,
        int offset,
        StandardLibraryIndex? library = null,
        WorkspaceIndex? workspace = null,
        string? filePath = null,
        FletParseResult? parse = null)
    {
        // The index is per document, not per server: two projects open at once may expose
        // different native surfaces, and offering one project's engine functions inside the
        // other's file would be worse than offering none.
        library ??= _library;

        var position = CompletionContext.Classify(tree, offset);
        var grouped = tree.Root.Statements.OfType<ImportDeclarationSyntax>().FirstOrDefault(i =>
            i.OpenBraceToken is { } open && open.Span.End <= offset && offset <= (i.CloseBraceToken?.Span.Start ?? i.Span.End));
        if (grouped is not null && workspace is not null && filePath is not null &&
            ImportedModule(grouped, workspace, filePath) is { } module)
        {
            var used = grouped.ImportedNames.Where(n => offset < n.Span.Start || offset > n.Span.End)
                .Select(n => n.Text).ToHashSet(StringComparer.Ordinal);
            return Deduplicate(module.Declarations.Where(d => d.IsExported && !used.Contains(d.Name)).Select(FromImport));
        }

        var entries = position switch
        {
            CompletionPosition.Member => CompleteMembers(tree, offset, library, workspace, filePath, parse),
            CompletionPosition.Type => CompleteTypes(tree, library, parse),
            // `Float x = 1` begins with a type, so a statement's first word may be one.
            CompletionPosition.StatementStart => CompleteNames(tree, offset, library, includeBuiltInTypes: true, parse),
            _ => CompleteNames(tree, offset, library, includeBuiltInTypes: false, parse),
        };
        if (workspace is null || filePath is null || position == CompletionPosition.Member)
            return entries;

        // A provider can implement this interface in a different language. Only the contract is visible here.
        var names = entries.Select(e => e.Label).ToHashSet(StringComparer.Ordinal);
        List<CompletionEntry> imports = [];
        foreach (var import in tree.Root.Statements.OfType<ImportDeclarationSyntax>())
        {
            if (ImportedModule(import, workspace, filePath) is not { } target)
                continue;
            foreach (var d in target.Declarations)
            {
                if (d.IsExported && (import.IsWildcard || import.ImportedName == d.Name || import.ImportedNames.Any(n => n.Text == d.Name))
                    && (position != CompletionPosition.Type || AutoImportHelper.IsTypeDeclaration(d.Kind)) && names.Add(d.Name))
                    imports.Add(FromImport(d));
            }
        }
        return imports.Count == 0 ? entries : Deduplicate(entries.Concat(imports));
    }

    private static CompletionEntry FromImport(Declaration d) => new(d.Name, ToCompletionKind(d.Kind), d.Detail, null);

    private static IndexedFile? ImportedModule(ImportDeclarationSyntax import, WorkspaceIndex workspace, string filePath)
    {
        var segments = import.ModuleQualifiedName.Split('.');
        return ModuleSourceLocator.LocateModule(filePath, segments) is { } path ? workspace.Index(path) : null;
    }

    internal static HashSet<string> ActiveModules(SyntaxTree tree, StandardLibraryIndex library, FletParseResult? parse = null)
    {
        HashSet<string> active = new(library.GlobalModules, StringComparer.Ordinal);
        foreach (string module in parse?.Manifest?.AutoIncludes ?? [])
            active.Add(CanonicalModuleName(module, library));
        foreach (ExcludeDeclarationSyntax exclude in tree.Root.DescendantsAndSelf().OfType<ExcludeDeclarationSyntax>())
            active.Remove(CanonicalModuleName(exclude.ModuleQualifiedName, library));

        foreach (IncludeDeclarationSyntax include in tree.Root.DescendantsAndSelf().OfType<IncludeDeclarationSyntax>())
            if (!include.IsPathInclude)
                active.Add(CanonicalModuleName(include.ModuleQualifiedName, library));

        foreach (ImportDeclarationSyntax import in tree.Root.DescendantsAndSelf().OfType<ImportDeclarationSyntax>())
        {
            if (import.ModuleQualifiedName.Length > 0)
                active.Add(CanonicalModuleName(import.ModuleQualifiedName, library));
            if (import.QualifiedName.Length > 0)
                active.Add(CanonicalModuleName(import.QualifiedName, library));
        }

        return active;
    }

    private static string CanonicalModuleName(string name, StandardLibraryIndex library) =>
        library.ModuleAliases.TryGetValue(name, out string? canonical) ? canonical : name;

    private static IReadOnlyList<CompletionEntry> CompleteNames(
        SyntaxTree tree, int offset, StandardLibraryIndex library, bool includeBuiltInTypes, FletParseResult? parse)
    {
        List<CompletionEntry> entries = [];

        var denied = parse?.DisabledAt(offset).ToHashSet(StringComparer.Ordinal) ?? [];
        foreach ((string word, string description) in FrogletKeywords.All)
            if (!denied.Contains(word))
                entries.Add(new CompletionEntry(word, CompletionEntryKind.Keyword, null, description));
        if (parse is not null)
        {
            foreach (var (alias, keyword) in parse.Manifest?.Modularity.KeywordAliases ?? [])
                if (!denied.Contains(keyword) && !denied.Contains(alias))
                    entries.Add(new(alias, CompletionEntryKind.Keyword, keyword, $"Project spelling of `{keyword}`."));
            foreach (var syntax in parse.ActiveSyntax.Syntaxes)
                if (!denied.Contains(syntax.FeatureName) && !denied.Contains(syntax.Definition.Pattern[0].Text!))
                    entries.Add(new(syntax.Definition.Pattern[0].Text!, CompletionEntryKind.Keyword, syntax.FeatureName, null));
        }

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

        HashSet<string> activeModules = ActiveModules(tree, library, parse);
        foreach (LibraryEntry entry in library.Globals)
        {
            if (!activeModules.Contains(entry.ModuleName))
                continue;

            // At a statement start the built-in types are already offered, and a library global named like one —
            // a native type, or a conversion such as `Int`, `Float` or `String` — would only repeat the same word.
            if (includeBuiltInTypes && FrogletBuiltInTypes.IsBuiltInName(entry.Name))
                continue;

            entries.Add(new CompletionEntry(
                entry.Name, ToCompletionKind(entry.Kind), entry.Signature, entry.Summary));
        }

        foreach (LibraryEntry module in library.Modules)
        {
            if (activeModules.Contains(module.Name))
                entries.Add(new CompletionEntry(module.Name, CompletionEntryKind.Module, null, null));
        }

        entries.AddRange(InteropEntries(tree, offset));
        return Deduplicate(entries);
    }

    /// <summary>
    /// Python (Docs/froglet/python.md, "Python from Froglet") only where the compiler allows it: `interop python` is
    /// offered before a file's first statement, and `import python` and the bridge only in a file it heads.
    /// </summary>
    private static IEnumerable<CompletionEntry> InteropEntries(SyntaxTree tree, int offset)
    {
        IReadOnlyList<StatementSyntax> statements = tree.Root.Statements;
        bool headed = statements.OfType<InteropDirectiveSyntax>().Any(directive => directive.Language.Text == "python");
        if (!headed && statements.All(statement => statement.Span.End >= offset))
        {
            yield return new CompletionEntry("interop python", CompletionEntryKind.Keyword, "interop python",
                "This file uses Python: `import python \"m\"` and `include froglet.python` (project.pad needs `interop python` too).");
            yield break;
        }
        if (!headed)
            yield break;
        yield return new CompletionEntry("import python", CompletionEntryKind.Keyword, "import python \"module\" as name",
            "A Python module, typed by python/<module>.fleti (`frog python stubs <module>` writes it).");
        yield return new CompletionEntry("froglet.python", CompletionEntryKind.Module, "include froglet.python",
            "Python values in Froglet: PyObject, pyInt, pyList, pyEval, pyImport.");
    }

    /// <summary>
    /// Only types: the built-ins, the file's own classes, records, enums and interfaces, and the host's native
    /// types. Locals, functions and statements cannot be written where a type is expected.
    /// </summary>
    private static IReadOnlyList<CompletionEntry> CompleteTypes(SyntaxTree tree, StandardLibraryIndex library, FletParseResult? parse)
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

        HashSet<string> activeModules = ActiveModules(tree, library, parse);
        foreach (LibraryEntry entry in library.Globals)
        {
            if (!activeModules.Contains(entry.ModuleName))
                continue;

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
        IReadOnlyList<Declaration> allDeclarations = DeclarationIndex.Build(tree.Root);
        List<Declaration> candidates = DeclarationIndex
            .InScopeAt(allDeclarations, offset)
            .Where(candidate => string.Equals(candidate.Name, identifier.Text, StringComparison.Ordinal))
            .ToList();
        Declaration? declaration = candidates.LastOrDefault(candidate => candidate.VisibleWithin is not null) ??
            candidates.FirstOrDefault();

        if (declaration is not null)
        {
            string? effectiveDetail = declaration.Detail ?? InferDeclarationDetail(tree, declaration, library, allDeclarations);
            Declaration effectiveDeclaration = effectiveDetail == declaration.Detail
                ? declaration
                : declaration with { Detail = effectiveDetail };

            // Inside an arm whose type pattern tests this very variable, the variable is that type.
            if (effectiveDeclaration.NameSpan != identifier.Span &&
                effectiveDeclaration.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter &&
                NarrowedTypeAt(tree.Root, offset, identifier.Text) is { } narrowed)
            {
                string declared = effectiveDeclaration.Detail is null ? "untyped" : $"`{effectiveDeclaration.Detail}`";
                return new HoverInfo(
                    $"{DescribeKind(effectiveDeclaration.Kind)} {effectiveDeclaration.Name}: {narrowed}",
                    $"Narrowed to `{narrowed}` in this match arm; declared {declared}.",
                    identifier.Span);
            }

            // A smart cast or a narrowing after an exit (FletNarrowingAnalysis, the compiler's own analysis).
            if (effectiveDeclaration.NameSpan != identifier.Span &&
                effectiveDeclaration.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter)
            {
                FletNarrowingAnalysis narrowing = FletNarrowingAnalysis.Analyze(tree);
                IReadOnlyList<FletNarrowingFact> facts = narrowing.FindFacts(identifier.Text, identifier.Span.Start);
                string declared = effectiveDeclaration.Detail is null ? "untyped" : $"`{effectiveDeclaration.Detail}`";
                if (facts.Count > 0)
                {
                    FletNarrowingFact innermost = facts[^1];
                    string narrowedType = facts.LastOrDefault(fact => fact.TypeName is not null)?.TypeName is { } tested
                        ? tested.TrimEnd('?')
                        : effectiveDeclaration.Detail?.TrimEnd('?') ?? "Any";
                    int line = tree.Text.GetPosition(innermost.Test.Start).Line;
                    return new HoverInfo(
                        $"{DescribeKind(effectiveDeclaration.Kind)} {effectiveDeclaration.Name}: {narrowedType}",
                        $"Narrowed to `{narrowedType}` by the test on line {line}; declared {declared}.",
                        identifier.Span);
                }
                if (narrowing.FindLost(identifier.Text, identifier.Span.Start) is { } lost)
                {
                    return new HoverInfo(
                        $"{DescribeKind(effectiveDeclaration.Kind)} {effectiveDeclaration.Name}{FormatDetail(effectiveDeclaration)}",
                        $"Not narrowed here by the test on line {tree.Text.GetPosition(lost.Test.Start).Line}: " +
                        $"{lost.Reason}.",
                        identifier.Span);
                }
            }

            return new HoverInfo(
                $"{DescribeKind(effectiveDeclaration.Kind)} {effectiveDeclaration.Name}{FormatDetail(effectiveDeclaration)}",
                null,
                identifier.Span);
        }

        IReadOnlyList<SyntaxNode> hoverPath = SyntaxNavigator.PathTo(tree.Root, offset);
        if (SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(hoverPath) is { } memberAccess &&
            memberAccess.NameToken.Span == identifier.Span)
        {
            string? receiverType = NativeSymbolResolver.InferFullType(tree, memberAccess.Receiver, library, allDeclarations);
            string baseType = receiverType is null ? string.Empty : ExtractBaseTypeName(receiverType);
            if (baseType.Length > 0)
            {
                Declaration? ownerDecl = allDeclarations.FirstOrDefault(candidate =>
                    IsTypeDeclaration(candidate.Kind) && string.Equals(candidate.Name, baseType, StringComparison.Ordinal));
                Declaration? memberDecl = ownerDecl?.Children.FirstOrDefault(child =>
                    string.Equals(child.Name, identifier.Text, StringComparison.Ordinal));
                if (memberDecl is not null)
                {
                    return new HoverInfo(
                        $"{DescribeKind(memberDecl.Kind)} {memberDecl.Name}{FormatDetail(memberDecl)}",
                        null,
                        identifier.Span);
                }
                if (library.MembersByType.TryGetValue(baseType, out IReadOnlyList<LibraryEntry>? members))
                {
                    LibraryEntry? typedMember = members.FirstOrDefault(entry =>
                        string.Equals(entry.Name, identifier.Text, StringComparison.Ordinal));
                    if (typedMember is not null)
                    {
                        return new HoverInfo(
                            $"{typedMember.Signature}",
                            $"*{baseType}*{FormatSummary(typedMember.Summary)}",
                            identifier.Span);
                    }
                }
            }
        }

        LibraryEntry? entry = library.FindGlobal(identifier.Text) ?? library.FindAnyMember(identifier.Text);
        if (entry is null)
            return null;

        string owner = entry.DeclaringTypeName is null ? entry.ModuleName : entry.DeclaringTypeName;
        return new HoverInfo($"{entry.Signature}", $"*{owner}*{FormatSummary(entry.Summary)}", identifier.Span);
    }

    private static string? InferDeclarationDetail(
        SyntaxTree tree,
        Declaration declaration,
        StandardLibraryIndex library,
        IReadOnlyList<Declaration> allDeclarations)
    {
        if (declaration.Kind is not (DeclarationKind.Variable or DeclarationKind.Constant))
            return null;

        VariableDeclarationSyntax? variable = tree.Root.DescendantsAndSelf()
            .OfType<VariableDeclarationSyntax>()
            .FirstOrDefault(candidate => candidate.Identifier.Span == declaration.NameSpan);
        return variable?.Initializer is null
            ? null
            : NativeSymbolResolver.InferFullType(tree, variable.Initializer, library, allDeclarations);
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

    private static readonly IReadOnlyList<Declaration> ReflectionMembers =
        DeclarationIndex.Build(SyntaxTree.Parse(Froglet.Compilation.FletReflectionSynthesis.Schema +
            "\nfun typeByName(fullName: String): TypeInfo? { return null; }").Root);

    private static IReadOnlyList<CompletionEntry> CompleteMembers(
        SyntaxTree tree,
        int offset,
        StandardLibraryIndex library,
        WorkspaceIndex? workspace,
        string? filePath,
        FletParseResult? parse)
    {
        HashSet<string> activeModules = ActiveModules(tree, library, parse);
        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);
        MemberAccessExpressionSyntax? access = SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(path);

        IReadOnlyList<Declaration> fileDeclarations = DeclarationIndex.Build(tree.Root);
        if (tree.Text.ToString().Contains("typeOf", StringComparison.Ordinal) &&
            !fileDeclarations.Any(d => d.Kind == DeclarationKind.Function && d.Name == "typeOf") &&
            tree.Root.DescendantsAndSelf().OfType<GenericConstructionExpressionSyntax>().Any(c => c.Type.BaseName == "typeOf"))
            fileDeclarations = [.. fileDeclarations, .. ReflectionMembers];

        if (access?.Receiver is NameExpressionSyntax receiverName)
        {
            string receiver = receiverName.IdentifierToken.Text;
            var included = tree.Root.Statements.OfType<IncludeDeclarationSyntax>()
                .FirstOrDefault(include => !include.IsPathInclude && include.Alias?.Text == receiver);
            string canonicalModule = CanonicalModuleName(included?.ModuleQualifiedName ?? receiver, library);
            if (activeModules.Contains(canonicalModule) &&
                library.Modules.Any(module => string.Equals(module.Name, canonicalModule, StringComparison.Ordinal)))
            {
                List<CompletionEntry> moduleEntries = [];
                foreach (LibraryEntry entry in library.Globals)
                {
                    if (string.Equals(entry.ModuleName, canonicalModule, StringComparison.Ordinal))
                    {
                        moduleEntries.Add(new CompletionEntry(
                            entry.Name, ToCompletionKind(entry.Kind), entry.Signature, entry.Summary));
                    }
                }
                if (moduleEntries.Count > 0)
                    return Deduplicate(moduleEntries);
            }

            List<Declaration> inScope = DeclarationIndex.InScopeAt(fileDeclarations, offset)
                .Where(candidate => string.Equals(candidate.Name, receiver, StringComparison.Ordinal))
                .ToList();
            Declaration? decl = inScope.LastOrDefault(candidate => candidate.VisibleWithin is not null)
                ?? inScope.FirstOrDefault()
                ?? FindImportedDeclaration(tree, receiver, workspace, filePath);

            if (decl is not null)
            {
                if (decl.Kind == DeclarationKind.Enum)
                    return EntriesForDeclarationChildren(decl);

                if (decl.Kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record or DeclarationKind.Interface)
                    return EntriesForDeclarationChildren(decl);
            }
        }

        if (access?.Receiver is not null)
        {
            string? receiverType = NativeSymbolResolver.InferFullType(tree, access.Receiver, library, fileDeclarations);
            if (receiverType is null && access.Receiver is NameExpressionSyntax importedReceiver)
            {
                receiverType = FindImportedDeclaration(tree, importedReceiver.IdentifierToken.Text, workspace, filePath)?.Detail;
            }
            if (receiverType is { Length: > 0 })
            {
                string baseType = ExtractBaseTypeName(receiverType);
                if (baseType.Length > 0)
                {
                    if (library.MembersByType.TryGetValue(baseType, out IReadOnlyList<LibraryEntry>? typedMembers))
                    {
                        return Deduplicate(typedMembers
                            .Where(member => activeModules.Contains(member.ModuleName))
                            .Select(member => new CompletionEntry(
                                member.Name,
                                ToCompletionKind(member.Kind),
                                member.Signature,
                                $"*{baseType}*{FormatSummary(member.Summary)}")));
                    }

                    Declaration? typeDecl = fileDeclarations
                        .FirstOrDefault(candidate => candidate.Kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Interface or DeclarationKind.Record or DeclarationKind.Enum &&
                                                     string.Equals(candidate.Name, baseType, StringComparison.Ordinal))
                        ?? FindImportedDeclaration(tree, baseType, workspace, filePath);
                    if (typeDecl is not null)
                        return EntriesForDeclarationChildren(typeDecl);
                }
            }
        }

        List<CompletionEntry> entries = [];
        foreach ((string typeName, IReadOnlyList<LibraryEntry> members) in library.MembersByType)
        {
            foreach (LibraryEntry member in members)
            {
                if (!activeModules.Contains(member.ModuleName))
                    continue;

                entries.Add(new CompletionEntry(
                    member.Name,
                    ToCompletionKind(member.Kind),
                    member.Signature,
                    $"*{typeName}*{FormatSummary(member.Summary)}"));
            }
        }

        return Deduplicate(entries);
    }

    private static IReadOnlyList<CompletionEntry> EntriesForDeclarationChildren(Declaration owner)
    {
        List<CompletionEntry> entries = [];
        foreach (Declaration child in owner.Children)
        {
            if (child.Name.Length == 0 || child.Kind == DeclarationKind.Constructor)
                continue;

            entries.Add(new CompletionEntry(
                child.Name,
                ToCompletionKind(child.Kind),
                child.Detail ?? owner.Name,
                null));
        }

        return Deduplicate(entries);
    }

    private static string ExtractBaseTypeName(string typeText)
    {
        string trimmed = typeText.Trim().TrimEnd('?').Trim();
        int lt = trimmed.IndexOf('<');
        if (lt > 0)
            trimmed = trimmed[..lt].Trim();
        int dot = trimmed.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < trimmed.Length)
            trimmed = trimmed[(dot + 1)..];
        return trimmed;
    }

    private static Declaration? FindImportedDeclaration(
        SyntaxTree tree,
        string name,
        WorkspaceIndex? workspace,
        string? filePath)
    {
        if (workspace is null || filePath is null)
            return null;

        List<ImportDeclarationSyntax> imports = tree.Root.DescendantsAndSelf()
            .OfType<ImportDeclarationSyntax>()
            .ToList();
        if (imports.Count == 0)
            return null;

        IReadOnlyList<IndexedFile> projectFiles = workspace.FilesFor(filePath);
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach (ImportDeclarationSyntax import in imports)
        {
            bool namesSymbol = import.IsGrouped
                ? import.ImportedNames.Any(imported => string.Equals(imported.Text, name, StringComparison.Ordinal))
                : import.IsWildcard || string.Equals(import.ImportedName, name, StringComparison.Ordinal);
            if (!namesSymbol)
                continue;

            string[] moduleSegments = import.IsGrouped || import.IsWildcard
                ? import.PathSegments.Select(segment => segment.Text).ToArray()
                : import.PathSegments.Take(Math.Max(0, import.PathSegments.Count - 1)).Select(segment => segment.Text).ToArray();
            string? targetPath = ModuleSourceLocator.LocateModule(filePath, moduleSegments);
            if (targetPath is null)
                continue;

            IndexedFile? indexed = projectFiles.FirstOrDefault(file =>
                string.Equals(Path.GetFullPath(file.FilePath), Path.GetFullPath(targetPath), pathComparison));
            if (indexed is null)
                continue;

            Declaration? found = indexed.Declarations.FirstOrDefault(declaration =>
                declaration.IsExported && string.Equals(declaration.Name, name, StringComparison.Ordinal));
            if (found is not null)
                return found;
        }

        return null;
    }

    private static string FormatSummary(string? summary) =>
        string.IsNullOrWhiteSpace(summary) ? string.Empty : $"\n\n{summary}";

    private static CompletionEntry[] Deduplicate(IEnumerable<CompletionEntry> entries)
    {
        Dictionary<string, CompletionEntry> unique = new(StringComparer.Ordinal);

        foreach (CompletionEntry entry in entries)
            unique.TryAdd($"{entry.Kind}:{entry.Label}", entry);

        return unique.Values.OrderBy(entry => entry.Label, StringComparer.Ordinal).ToArray();
    }

    internal static CompletionEntryKind ToCompletionKind(DeclarationKind kind) => kind switch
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
        DeclarationKind.Import => "module",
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
