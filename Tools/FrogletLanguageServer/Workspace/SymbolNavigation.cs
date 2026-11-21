using Froglet.Hosting;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Workspace;

/// <summary>Why a navigation answer points where it does.</summary>
public enum NavigationOrigin
{
    /// <summary>A declaration of the file asked about, in scope at the position.</summary>
    Local,

    /// <summary>The real source of the project module or installed package an import names.</summary>
    Import,

    /// <summary>A native's declaration in the <c>.fleti</c> contract that declares it.</summary>
    Contract,

    /// <summary>A declaration of that name in another file of the project.</summary>
    Project,
}

/// <summary>One answer of go-to-definition or go-to-type-definition: a span of a file, and why.</summary>
/// <param name="FilePath">The file the declaration is in.</param>
/// <param name="Text">
/// That file's text, as <paramref name="Span"/> was computed on; <see langword="null"/> for a
/// <see cref="NavigationOrigin.Project"/> answer, whose <paramref name="Hit"/> carries the index's coordinates.
/// </param>
/// <param name="Span">The declared name.</param>
/// <param name="Origin">Where the answer comes from.</param>
/// <param name="Hit">The project index's hit, for a <see cref="NavigationOrigin.Project"/> answer.</param>
/// <param name="Native">The native declared there, for a <see cref="NavigationOrigin.Contract"/> answer.</param>
/// <param name="IsRendered">
/// A contract no file declares, rendered from the host into a read-only cached copy
/// (<see cref="NativeContractLocator"/>).
/// </param>
/// <param name="IsCandidate">
/// One of the native types declaring a member of that name, listed because the syntax does not tell the
/// receiver's type.
/// </param>
public sealed record NavigationTarget(
    string FilePath,
    SourceText? Text,
    TextSpan Span,
    NavigationOrigin Origin,
    WorkspaceHit? Hit = null,
    NativeTarget? Native = null,
    bool IsRendered = false,
    bool IsCandidate = false);

/// <summary>
/// Go-to-definition, go-to-type-definition and find-references, natives and packages included, with no
/// protocol in sight: the language server turns the answers into LSP locations and the MCP server into the
/// positions an agent reads, so an editor's Ctrl/Cmd-click and an agent's <c>frog_definition</c> never disagree.
/// </summary>
/// <remarks>
/// <para>
/// <b>Definition, in order.</b> (1) A declaration of this file in scope — shadowing is the user's intent —
/// except for a member whose receiver is typed as a native type, which is that type's member whatever else the
/// file declares. (2) An imported name: the real source of the project module or installed package that
/// exports it. (3) A native function, type, member, constructor, event or module: its declaration in the
/// <c>.fleti</c> contract (<see cref="NativeContractLocator"/>). (4) A declaration of that name elsewhere in the
/// project. (5) A member whose receiver the syntax does not type: every native type declaring it, as a list.
/// </para>
/// <para>
/// <b>Contracts are read-only documents</b>, not Froglet source: inside a <c>.fleti</c> file a type name
/// opens that type's declaration, and find-references starts from the declaration under the position.
/// </para>
/// <para>
/// Lives beside <see cref="WorkspaceIndex"/>, which it needs, so the WASM playground — which compiles the
/// analysis folders but not the workspace — does not carry it.
/// </para>
/// </remarks>
/// <param name="libraryFor">The native surface a file is analysed with.</param>
/// <param name="hostFor">The host a file is analysed with — what a contract no file declares is rendered from.</param>
/// <param name="readText">A file's text, open or lent buffers first; <see langword="null"/> when it cannot be read.</param>
public sealed class SymbolNavigation(
    LanguageFeatures features,
    WorkspaceIndex workspace,
    NativeContractLocator contracts,
    Func<string, StandardLibraryIndex> libraryFor,
    Func<string, FletHost> hostFor,
    Func<string, string?> readText)
{
    /// <summary>Where the name at <paramref name="offset"/> of a Froglet file is declared.</summary>
    public IReadOnlyList<NavigationTarget> Definition(string filePath, SourceText text, SyntaxTree tree, int offset)
    {
        NativeResolution? native = NativeSymbolResolver.Resolve(tree, offset, libraryFor(filePath));
        bool exactMember = native is { IsExact: true } &&
            native.Targets.All(target => target.Kind == NativeTargetKind.Member);

        if (!exactMember && features.Definition(tree, offset) is { } local)
            return [new NavigationTarget(filePath, text, local, NavigationOrigin.Local)];

        if (ModuleSourceLocator.Resolve(tree, filePath, offset, readText) is { } imported)
            return [new NavigationTarget(imported.FilePath, imported.Text, imported.Span, NavigationOrigin.Import)];

        if (native is { IsExact: true } && Contracts(filePath, native.Targets) is { Count: > 0 } declared)
            return declared;

        if (SyntaxNavigator.IdentifierAt(tree.Root, offset) is { } identifier)
        {
            List<NavigationTarget> elsewhere = workspace
                .FindDeclarations(filePath, identifier.Text)
                .Select(Project)
                .ToList();

            if (elsewhere.Count > 0)
                return elsewhere;
        }

        return native is null ? [] : Contracts(filePath, native.Targets, candidates: !native.IsExact);
    }

    /// <summary>Where the type of the name at <paramref name="offset"/> is declared.</summary>
    public IReadOnlyList<NavigationTarget> TypeDefinition(string filePath, SourceText text, SyntaxTree tree, int offset)
    {
        StandardLibraryIndex library = libraryFor(filePath);
        string? type = NativeSymbolResolver.TypeAt(tree, offset, library);
        if (type is null)
            return [];

        // A type the project declares outranks a native one of the same name, as everywhere else.
        Declaration? own = DeclarationIndex.Flatten(DeclarationIndex.Build(tree.Root))
            .FirstOrDefault(declaration => IsType(declaration.Kind) && string.Equals(declaration.Name, type, StringComparison.Ordinal));
        if (own is not null)
            return [new NavigationTarget(filePath, text, own.NameSpan, NavigationOrigin.Local)];

        if (NativeType(library, type) is { } native)
            return Contracts(filePath, [native]);

        return workspace.FindDeclarations(filePath, type).Select(Project).ToList();
    }

    /// <summary>
    /// The native declaration the name at <paramref name="offset"/> denotes, when it denotes exactly one and
    /// the file does not declare that name itself; <see langword="null"/> otherwise.
    /// </summary>
    public NativeTarget? ExactNative(string filePath, SyntaxTree tree, int offset)
    {
        NativeResolution? native = NativeSymbolResolver.Resolve(tree, offset, libraryFor(filePath));
        return native is { IsExact: true, Targets.Count: 1 } ? native.Targets[0] : null;
    }

    /// <summary>
    /// Every use of a native declaration in the workspace, matched by what each name resolves to rather than by
    /// spelling: <c>xs.add</c> on a List is not a use of <c>Set.add</c>.
    /// </summary>
    public IReadOnlyList<WorkspaceHit> References(string fromFilePath, NativeTarget target) =>
        workspace.FindNativeReferences(fromFilePath, target, libraryFor);

    /// <summary>The contract declaration of each target that has one, for a file at <paramref name="sourceFilePath"/>.</summary>
    /// <param name="candidates">The targets are a member's candidates, not one exact declaration.</param>
    public List<NavigationTarget> Contracts(string sourceFilePath, IReadOnlyList<NativeTarget> targets, bool candidates = false)
    {
        List<NavigationTarget> found = [];

        foreach (NativeTarget target in targets)
        {
            ContractLocation? location = contracts.Locate(sourceFilePath, target, () => hostFor(sourceFilePath));
            if (location is not null)
            {
                found.Add(new NavigationTarget(
                    location.FilePath, location.Text, location.NameSpan, NavigationOrigin.Contract,
                    Native: target, IsRendered: location.IsRendered, IsCandidate: candidates));
            }
        }

        return found;
    }

    // ───────────────────────────── inside a .fleti contract ─────────────────────────────

    /// <summary>The declaration of the contract the offset is on, with the module that declares it.</summary>
    public static (InterfaceModule Module, InterfaceDeclaration Declaration)? ContractDeclarationAt(
        string contractPath, string contractText, int offset)
    {
        InterfaceModule module = InterfaceFileReader.Parse(contractText, Path.GetFileNameWithoutExtension(contractPath));
        return module.DeclarationAt(offset) is { } declaration ? (module, declaration) : null;
    }

    /// <summary>
    /// Definition inside a contract: a type named in a signature opens that type's declaration — in this
    /// contract when it declares the type, else in the contract of the module that does.
    /// </summary>
    public IReadOnlyList<NavigationTarget> ContractDefinition(string contractPath, SourceText contractText, int offset)
    {
        string content = contractText.ToString();
        string? word = WordAt(content, offset);
        if (word is null)
            return [];

        InterfaceModule module = InterfaceFileReader.Parse(content, Path.GetFileNameWithoutExtension(contractPath));
        if (module.Declarations.TryGetValue(word, out InterfaceDeclaration? local) && local.Kind == NativeTargetKind.Type)
        {
            return
            [
                new NavigationTarget(contractPath, contractText, local.NameSpan, NavigationOrigin.Contract,
                    Native: local.ToTarget(module.ModuleName)),
            ];
        }

        return NativeType(libraryFor(contractPath), word) is { } native
            ? Contracts(contractPath, [native])
            : [];
    }

    /// <summary>The word — letters, digits, underscores — at <paramref name="offset"/>, or <see langword="null"/>.</summary>
    public static string? WordAt(string text, int offset)
    {
        static bool IsWord(char character) => char.IsLetterOrDigit(character) || character == '_';

        int start = Math.Clamp(offset, 0, text.Length);
        int end = start;
        while (start > 0 && IsWord(text[start - 1]))
            start--;
        while (end < text.Length && IsWord(text[end]))
            end++;

        return end > start ? text[start..end] : null;
    }

    private static NavigationTarget Project(WorkspaceHit hit) =>
        new(hit.FilePath, null, hit.Span, NavigationOrigin.Project, Hit: hit);

    private static NativeTarget? NativeType(StandardLibraryIndex library, string name)
    {
        LibraryEntry? type = library.Globals.FirstOrDefault(entry =>
            entry.Kind == LibraryEntryKind.Type && string.Equals(entry.Name, name, StringComparison.Ordinal));
        if (type is not null)
            return new NativeTarget(type.ModuleName, NativeTargetKind.Type, type.Name);

        // A type known only through its members still has a module: the members'.
        return library.MembersByType.TryGetValue(name, out IReadOnlyList<LibraryEntry>? members) && members.Count > 0
            ? new NativeTarget(members[0].ModuleName, NativeTargetKind.Type, name)
            : null;
    }

    private static bool IsType(DeclarationKind kind) =>
        kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Interface or
            DeclarationKind.Record or DeclarationKind.Enum;
}
