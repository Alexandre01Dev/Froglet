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
/// Go-to-definition, go-to-type-definition and find-references, natives and packages included, as protocol
/// locations.
/// </summary>
/// <remarks>
/// The answers — and the order they are looked for in — are <see cref="SymbolNavigation"/>'s, which the MCP
/// server's <c>frog_definition</c> and <c>frog_references</c> ask too; this class only turns them into LSP
/// locations. A place in the document asked about keeps that document's URI and coordinates, a project hit the
/// index's, and any other file — a contract, an imported module — is addressed by its path.
/// </remarks>
public sealed class NativeNavigator
{
    private readonly RequestContext _context;
    private readonly SymbolNavigation _navigation;

    public NativeNavigator(
        RequestContext context, LanguageFeatures features, WorkspaceIndex workspace, NativeContractLocator contracts)
    {
        _context = context;
        _navigation = new SymbolNavigation(
            features, workspace, contracts, context.LibraryFor, context.HostFor, context.ReadText);
    }

    /// <summary>Where the name at <paramref name="offset"/> of a Froglet document is declared.</summary>
    public IReadOnlyList<Location> Definition(TextDocumentState document, SyntaxTree tree, int offset) =>
        Locations(document, _navigation.Definition(document.FilePath, document.Text, tree, offset));

    /// <summary>Where the type of the name at <paramref name="offset"/> is declared.</summary>
    public IReadOnlyList<Location> TypeDefinition(TextDocumentState document, SyntaxTree tree, int offset) =>
        Locations(document, _navigation.TypeDefinition(document.FilePath, document.Text, tree, offset));

    /// <summary>
    /// The native declaration the name at <paramref name="offset"/> denotes, when it denotes exactly one and
    /// the file does not declare that name itself; <see langword="null"/> otherwise.
    /// </summary>
    public NativeTarget? ExactNative(TextDocumentState document, SyntaxTree tree, int offset) =>
        _navigation.ExactNative(document.FilePath, tree, offset);

    /// <summary>Every use of a native declaration in the workspace, plus its declaration when asked.</summary>
    public IReadOnlyList<Location> References(string fromFilePath, NativeTarget target, Location? declaration)
    {
        List<Location> locations = _navigation
            .References(fromFilePath, target)
            .Select(hit => new Location { Uri = DocumentUri.Parse(hit.Uri), Range = RequestContext.ToRange(hit) })
            .ToList();

        if (declaration is not null)
            locations.Insert(0, declaration);

        return locations;
    }

    /// <summary>The contract location of each target, as protocol locations.</summary>
    public List<Location> Contracts(string sourceFilePath, IReadOnlyList<NativeTarget> targets) =>
        Locations(document: null, _navigation.Contracts(sourceFilePath, targets));

    // ───────────────────────────── inside a .fleti contract ─────────────────────────────

    /// <summary>The declaration of the contract the offset is on.</summary>
    public static (InterfaceModule Module, InterfaceDeclaration Declaration)? ContractDeclarationAt(
        TextDocumentState contract, int offset) =>
        SymbolNavigation.ContractDeclarationAt(contract.FilePath, contract.Content, offset);

    /// <summary>
    /// Definition inside a contract: a type named in a signature opens that type's declaration — in this
    /// contract when it declares the type, else in the contract of the module that does.
    /// </summary>
    public IReadOnlyList<Location> ContractDefinition(TextDocumentState contract, int offset) =>
        Locations(contract, _navigation.ContractDefinition(contract.FilePath, contract.Text, offset));

    private List<Location> Locations(TextDocumentState? document, IEnumerable<NavigationTarget> targets) =>
        targets.Select(target => ToLocation(document, target)).ToList();

    private Location ToLocation(TextDocumentState? document, NavigationTarget target)
    {
        if (target.Hit is { } hit)
            return new Location { Uri = DocumentUri.Parse(hit.Uri), Range = RequestContext.ToRange(hit) };

        if (document is not null && string.Equals(target.FilePath, document.FilePath, StringComparison.Ordinal))
            return new Location { Uri = DocumentUri.Parse(document.Uri), Range = RequestContext.ToRange(document, target.Span) };

        SourceText text = target.Text ?? SourceText.From(_context.ReadText(target.FilePath) ?? string.Empty, target.FilePath);
        return new Location { Uri = DocumentUri.FromFileSystemPath(target.FilePath), Range = _context.ToRange(text, target.Span) };
    }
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
