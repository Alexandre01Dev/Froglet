using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class SourceModuleGraphBuilder
{
    // Read signatures without adding the unselected implementation (and its initializers) to the program.
    private readonly Dictionary<string, Dictionary<string, HashSet<string>>> _surfaces = new(StringComparer.Ordinal);

    private bool CheckSubstitution(SourceModule caller, IReadOnlyList<SyntaxToken> path, string provider,
        TextSpan span, IEnumerable<string>? requested)
    {
        if (path.Count == 0 || _extensions?.Modules.Contract(caller.SyntaxTree.Text, path[0].Position) is not { } role)
            return true;
        if (_sourceRoot is null || !TryLocateModule(caller, role.Split('.'), span, out string contractPath, out _) ||
            !TryLocateModule(caller, provider.Split('.'), span, out string actualPath, out _))
            return Refuse("both sides must resolve to source modules");
        try
        {
            var required = Surface(contractPath);
            var actual = Surface(actualPath);
            foreach (string name in requested ?? required.Keys)
            {
                if (!required.TryGetValue(name, out var signatures))
                    return Refuse($"'{role}' declares no public '{name}'");
                if (!actual.TryGetValue(name, out var supplied) || !signatures.SetEquals(supplied))
                    return Refuse($"'{name}' must have the signature {string.Join(" or ", signatures)}");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Refuse(ex.Message);
        }

        bool Refuse(string message)
        {
            Report("FLET1764", $"'{provider}' cannot replace '{role}': {message}.", caller, span);
            return false;
        }
    }

    private Dictionary<string, HashSet<string>> Surface(string path)
    {
        if (_surfaces.TryGetValue(path, out var cached))
            return cached;
        SourceText source = SourceText.From(File.ReadAllText(path), path);
        if (_extensions is not null)
        {
            int before = _diagnostics.Count;
            // Use an isolated pass. A signature check must not install a provider's imports or source map.
            var policy = new Extensions.FletModulePolicy(_projectSettings.Manifest);
            source = policy.Prepare(source, _diagnostics);
            if (_diagnostics.Count != before)
                throw new InvalidDataException($"invalid language module '{path}'");
        }
        SyntaxTree tree = ParseForPlatforms(source);
        if (tree.Diagnostics.Count > 0)
            throw new InvalidDataException($"cannot read the public contract of '{path}'");
        Dictionary<string, HashSet<string>> result = new(StringComparer.Ordinal);
        foreach (var export in tree.Root.Statements.OfType<ExportDeclarationSyntax>().Where(e => !e.IsInternal))
        {
            var declaration = export.Declaration;
            string name = declaration switch
            {
                FunctionDeclarationSyntax f => f.Identifier.Text,
                ClassDeclarationSyntax c => c.Identifier.Text,
                InterfaceDeclarationSyntax i => i.Identifier.Text,
                EnumDeclarationSyntax e => e.Identifier.Text,
                RecordDeclarationSyntax r => r.Identifier.Text,
                NewtypeDeclarationSyntax n => n.Identifier.Text,
                VariableDeclarationSyntax v => v.Identifier.Text,
                _ => throw new InvalidDataException($"unsupported contract declaration '{declaration.Kind}'")
            };
            if (!result.TryGetValue(name, out var signatures))
                result.Add(name, signatures = new(StringComparer.Ordinal));
            signatures.Add(Signature(declaration));
        }
        return _surfaces[path] = result;

        string Signature(StatementSyntax declaration)
        {
            // Compare tokens, including parameter names, defaults, generic bounds and modifiers.
            // Ignore method bodies, declaration order, private fields and initializer values.
            int end = declaration switch
            {
                FunctionDeclarationSyntax f => (f.ReturnType?.Span ?? f.CloseParenthesisToken.Span).End,
                ConstructorDeclarationSyntax c => c.CloseParenthesisToken.Span.End,
                ClassDeclarationSyntax c => c.OpenBraceToken.Position,
                InterfaceDeclarationSyntax i => i.OpenBraceToken.Position,
                VariableDeclarationSyntax { Type: not null } v => Math.Max(v.Type.Span.End, v.Identifier.Span.End),
                _ => declaration.Span.End
            };
            var lexer = new Lexer(source, declaration.Span.Start, end);
            string header = string.Join(" ", lexer.LexAll().Where(t => t.Kind is not
                (SyntaxKind.NewLineToken or SyntaxKind.EndOfFileToken)).Select(t => t.Text));
            IReadOnlyList<StatementSyntax>? members = declaration switch
            {
                ClassDeclarationSyntax c => c.Members,
                InterfaceDeclarationSyntax i => i.Members,
                _ => null
            };
            return members is null ? header : header + " { " +
                string.Join("; ", members.Where(m => m is not VariableDeclarationSyntax { IsPrivate: true })
                    .Select(Signature).Order(StringComparer.Ordinal)) + " }";
        }
    }
}
