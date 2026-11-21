using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Froglet.LanguageServer.Handlers;

/// <summary>
/// Go-to-definition, go-to-type-definition and find-references, natives and packages included.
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
/// opens that type's declaration, find-references lists the declaration's uses in the workspace, and rename is
/// refused.
/// </para>
/// </remarks>
public sealed class NativeNavigator(
    RequestContext context, LanguageFeatures features, WorkspaceIndex workspace, NativeContractLocator contracts)
{
    /// <summary>Where the name at <paramref name="offset"/> of a Froglet document is declared.</summary>
    public IReadOnlyList<Location> Definition(TextDocumentState document, SyntaxTree tree, int offset)
    {
        StandardLibraryIndex library = context.LibraryFor(document);
        NativeResolution? native = NativeSymbolResolver.Resolve(tree, offset, library);
        bool exactMember = native is { IsExact: true } &&
            native.Targets.All(target => target.Kind == NativeTargetKind.Member);

        if (!exactMember && features.Definition(tree, offset) is { } local)
            return [new Location { Uri = DocumentUri.Parse(document.Uri), Range = RequestContext.ToRange(document, local) }];

        if (ModuleSourceLocator.Resolve(tree, document.FilePath, offset, context.ReadText) is { } imported)
            return [ToLocation(imported.FilePath, imported.Text, imported.Span)];

        if (native is { IsExact: true } && Contracts(document.FilePath, native.Targets) is { Count: > 0 } declared)
            return declared;

        if (SyntaxNavigator.IdentifierAt(tree.Root, offset) is { } identifier)
        {
            List<Location> elsewhere = workspace
                .FindDeclarations(document.FilePath, identifier.Text)
                .Select(hit => new Location { Uri = DocumentUri.Parse(hit.Uri), Range = RequestContext.ToRange(hit) })
                .ToList();

            if (elsewhere.Count > 0)
                return elsewhere;
        }

        return native is null ? [] : Contracts(document.FilePath, native.Targets);
    }

    /// <summary>Where the type of the name at <paramref name="offset"/> is declared.</summary>
    public IReadOnlyList<Location> TypeDefinition(TextDocumentState document, SyntaxTree tree, int offset)
    {
        StandardLibraryIndex library = context.LibraryFor(document);
        string? type = NativeSymbolResolver.TypeAt(tree, offset, library);
        if (type is null)
            return [];

        // A type the project declares outranks a native one of the same name, as everywhere else.
        Declaration? own = DeclarationIndex.Flatten(DeclarationIndex.Build(tree.Root))
            .FirstOrDefault(declaration => IsType(declaration.Kind) && string.Equals(declaration.Name, type, StringComparison.Ordinal));
        if (own is not null)
            return [new Location { Uri = DocumentUri.Parse(document.Uri), Range = RequestContext.ToRange(document, own.NameSpan) }];

        if (NativeType(library, type) is { } native)
            return Contracts(document.FilePath, [native]);

        return workspace
            .FindDeclarations(document.FilePath, type)
            .Select(hit => new Location { Uri = DocumentUri.Parse(hit.Uri), Range = RequestContext.ToRange(hit) })
            .ToList();
    }

    /// <summary>
    /// The native declaration the name at <paramref name="offset"/> denotes, when it denotes exactly one and
    /// the file does not declare that name itself; <see langword="null"/> otherwise.
    /// </summary>
    public NativeTarget? ExactNative(TextDocumentState document, SyntaxTree tree, int offset)
    {
        NativeResolution? native = NativeSymbolResolver.Resolve(tree, offset, context.LibraryFor(document));
        return native is { IsExact: true, Targets.Count: 1 } ? native.Targets[0] : null;
    }

    /// <summary>Every use of a native declaration in the workspace, plus its declaration when asked.</summary>
    public IReadOnlyList<Location> References(string fromFilePath, NativeTarget target, Location? declaration)
    {
        List<Location> locations = workspace
            .FindNativeReferences(fromFilePath, target, context.LibraryFor)
            .Select(hit => new Location { Uri = DocumentUri.Parse(hit.Uri), Range = RequestContext.ToRange(hit) })
            .ToList();

        if (declaration is not null)
            locations.Insert(0, declaration);

        return locations;
    }

    /// <summary>The contract location of each target, as protocol locations.</summary>
    public List<Location> Contracts(string sourceFilePath, IReadOnlyList<NativeTarget> targets)
    {
        List<Location> locations = [];

        foreach (NativeTarget target in targets)
        {
            ContractLocation? found = contracts.Locate(sourceFilePath, target, () => context.HostFor(sourceFilePath));
            if (found is not null)
                locations.Add(ToLocation(found.FilePath, found.Text, found.NameSpan));
        }

        return locations;
    }

    // ───────────────────────────── inside a .fleti contract ─────────────────────────────

    /// <summary>The declaration of the contract the offset is on.</summary>
    public static (InterfaceModule Module, InterfaceDeclaration Declaration)? ContractDeclarationAt(
        TextDocumentState contract, int offset)
    {
        InterfaceModule module = InterfaceFileReader.Parse(contract.Content, Path.GetFileNameWithoutExtension(contract.FilePath));
        return module.DeclarationAt(offset) is { } declaration ? (module, declaration) : null;
    }

    /// <summary>
    /// Definition inside a contract: a type named in a signature opens that type's declaration — in this
    /// contract when it declares the type, else in the contract of the module that does.
    /// </summary>
    public IReadOnlyList<Location> ContractDefinition(TextDocumentState contract, int offset)
    {
        string? word = WordAt(contract.Content, offset);
        if (word is null)
            return [];

        InterfaceModule module = InterfaceFileReader.Parse(contract.Content, Path.GetFileNameWithoutExtension(contract.FilePath));
        if (module.Declarations.TryGetValue(word, out InterfaceDeclaration? local) && local.Kind == NativeTargetKind.Type)
            return [new Location { Uri = DocumentUri.Parse(contract.Uri), Range = RequestContext.ToRange(contract, local.NameSpan) }];

        return NativeType(context.LibraryFor(contract.FilePath), word) is { } native
            ? Contracts(contract.FilePath, [native])
            : [];
    }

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

    private static string? WordAt(string text, int offset)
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

    private Location ToLocation(string filePath, SourceText text, TextSpan span) => new()
    {
        Uri = DocumentUri.FromFileSystemPath(filePath),
        Range = context.ToRange(text, span),
    };
}

/// <summary>Answers <c>textDocument/typeDefinition</c>.</summary>
public sealed class TypeDefinitionRequestHandler(RequestContext context, NativeNavigator navigator)
    : ITypeDefinitionHandler
{
    public TypeDefinitionRegistrationOptions GetRegistrationOptions(
        TypeDefinitionCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<LocationOrLocationLinks?> Handle(TypeDefinitionParams request, CancellationToken cancellationToken)
    {
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out TextDocumentState contract, out int at))
        {
            return Task.FromResult<LocationOrLocationLinks?>(Links(navigator.ContractDefinition(contract, at)));
        }

        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<LocationOrLocationLinks?>(Links(navigator.TypeDefinition(document, tree, offset)));
    }

    internal static LocationOrLocationLinks Links(IEnumerable<Location> locations) =>
        new(locations.Select(location => new LocationOrLocationLink(location)).ToList());
}

/// <summary>The outline of a <c>.fleti</c> contract, read by the contract reader rather than the Froglet parser.</summary>
internal static class ContractOutline
{
    public static IEnumerable<DocumentSymbol> Build(TextDocumentState contract)
    {
        InterfaceModule module = InterfaceFileReader.Parse(contract.Content, Path.GetFileNameWithoutExtension(contract.FilePath));
        List<InterfaceDeclaration> declarations = module.Declarations.Values.OrderBy(declaration => declaration.NameSpan.Start).ToList();

        List<DocumentSymbol> top = [];
        foreach (InterfaceDeclaration declaration in declarations.Where(declaration => declaration.TypeName is null))
        {
            List<DocumentSymbol> children = declarations
                .Where(member => declaration.Kind == NativeTargetKind.Type &&
                                 string.Equals(member.TypeName, declaration.Name, StringComparison.Ordinal))
                .Select(member => Symbol(contract, member, []))
                .ToList();
            top.Add(Symbol(contract, declaration, children));
        }

        if (module.ModuleDeclaration is not { } header)
            return top;

        return
        [
            new DocumentSymbol
            {
                Name = module.ModuleName,
                Detail = "native module",
                Kind = SymbolKind.Module,
                Range = RequestContext.ToRange(contract, TextSpan.FromBounds(0, contract.Content.Length)),
                SelectionRange = RequestContext.ToRange(contract, header.NameSpan),
                Children = new Container<DocumentSymbol>(top),
            },
        ];
    }

    private static DocumentSymbol Symbol(TextDocumentState contract, InterfaceDeclaration declaration, List<DocumentSymbol> children)
    {
        LspRange selection = RequestContext.ToRange(contract, declaration.NameSpan);
        return new DocumentSymbol
        {
            Name = declaration.Name,
            Kind = declaration.Kind switch
            {
                NativeTargetKind.Function => SymbolKind.Function,
                NativeTargetKind.Type => SymbolKind.Class,
                NativeTargetKind.Constructor => SymbolKind.Constructor,
                NativeTargetKind.Event => SymbolKind.Event,
                _ => declaration.IsProperty ? SymbolKind.Property : SymbolKind.Method,
            },
            Range = RequestContext.ToRange(contract, declaration.FullSpan),
            SelectionRange = selection,
            Children = new Container<DocumentSymbol>(children),
        };
    }
}
