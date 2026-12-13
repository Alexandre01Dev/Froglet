using Froglet.ProjectSystem;
using Froglet.Workbench;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>One normalized metadata record produced by an extension or annotation.</summary>
public sealed record FletExtensionMetadataRecord(
    string FeatureName,
    string Kind,
    string TargetName,
    IReadOnlyDictionary<string, string> Values,
    TextSpan Span);

/// <summary>
/// The pure lowering pass between the extension-aware syntax tree and standard semantic analysis.
/// Every <see cref="ExtensionDeclarationSyntax"/>, <see cref="ExtensionExpressionSyntax"/>, and
/// <see cref="AnnotationStatementSyntax"/> node is expanded into ordinary Froglet declarations,
/// normalized metadata, or diagnostics; none survives past this boundary. Lowering is
/// deterministic for the same source, manifests, and handlers, preserves the origin spans of
/// every fabricated node, and enforces expansion depth, context, and generated-name collision
/// rules. Its work is bounded: every node visited inside an expansion, every declaration produced
/// and every generated text spends the module's expansion budget
/// (<see cref="FletPackageLimits.ExpansionBudgetFor"/>), so a package whose lowering copies its
/// captures several times per level stops with FLET1746 instead of growing exponentially. The lowered tree flows through the ordinary semantic pipeline: a manifest cannot
/// produce an invalid program without receiving standard diagnostics.
/// </summary>
public sealed class FletExtensionLowerer
{
    private const int MaxExpansionDepth = FletPackageLimits.MaxExpansionDepth;

    private readonly SourceText _source;
    private readonly FletActiveSyntaxSet _activeSet;
    private readonly IReadOnlyDictionary<string, FletFeaturePermission> _grantedPermissions;
    private readonly IReadOnlyDictionary<string, IFletLoweringHandler> _handlers;
    private readonly DiagnosticBag _diagnostics;
    private readonly List<FletExtensionMetadataRecord> _metadata = [];
    private readonly HashSet<string> _declaredNames = new(StringComparer.Ordinal);
    private FletFreshNames? _fresh;
    private FletFreshNames Fresh => _fresh ??= new(_source);
    private bool _depthReported;
    // Whether the statements being lowered are in an async function: a froglet lowering may await there.
    private bool _inAsyncFunction;
    // The includes froglet lowerings answered, moved to module scope once each: a construct in a function body can
    // name its package's library.
    private readonly List<StatementSyntax> _hoisted = [];
    private readonly HashSet<string> _hoistedTexts = new(StringComparer.Ordinal);
    private readonly long _budget;
    private readonly FletFrogletLowering? _froglet;
    private long _spent;
    private bool _budgetReported;

    private FletExtensionLowerer(
        SourceText source,
        FletActiveSyntaxSet activeSet,
        IReadOnlyDictionary<string, FletFeaturePermission> grantedPermissions,
        IReadOnlyDictionary<string, IFletLoweringHandler> handlers,
        DiagnosticBag diagnostics,
        FletFrogletLowering? froglet)
    {
        _froglet = froglet;
        _source = source;
        _activeSet = activeSet;
        _grantedPermissions = grantedPermissions;
        _handlers = handlers;
        _diagnostics = diagnostics;
        _budget = FletPackageLimits.ExpansionBudgetFor(source.Length);
    }

    /// <summary>
    /// Spends <paramref name="units"/> of the expansion budget. Returns false, after reporting FLET1746 once, when the
    /// budget is gone.
    /// </summary>
    private bool Spend(long units, TextSpan span)
    {
        _spent += units;
        if (_spent <= _budget)
            return true;
        if (!_budgetReported)
        {
            _budgetReported = true;
            _diagnostics.Report(
                FletPackageCodes.ExpansionBudget,
                $"Extension lowering exceeded its expansion budget of {_budget} units for this module: an extension " +
                "copies what it captures too many times.",
                _source,
                span);
        }
        return false;
    }

    /// <summary>Reports FLET1746 for a generated name or string over its length limit.</summary>
    private void ReportGeneratedTooLong(ExtensionDeclarationSyntax node, string what, int limit)
    {
        _diagnostics.Report(
            FletPackageCodes.ExpansionBudget,
            $"The lowering of syntax '{node.Definition.Id}' from feature '{node.FeatureName}' generates {what} longer " +
            $"than {limit} characters.",
            _source,
            node.KeywordToken.Span);
    }

    public static SyntaxTree Lower(
        SyntaxTree tree,
        FletActiveSyntaxSet activeSet,
        IReadOnlyDictionary<string, FletFeaturePermission> grantedPermissions,
        IReadOnlyDictionary<string, IFletLoweringHandler> handlers,
        DiagnosticBag diagnostics,
        out IReadOnlyList<FletExtensionMetadataRecord> metadata,
        FletFrogletLowering? froglet = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        FletExtensionLowerer lowerer = new(tree.Text, activeSet, grantedPermissions, handlers, diagnostics, froglet);
        lowerer.CollectDeclaredNames(tree.Root.Statements);
        List<StatementSyntax> statements = lowerer.LowerStatements(
            tree.Root.Statements,
            FletSyntaxContexts.TopLevel,
            depth: 0);
        metadata = lowerer._metadata;
        statements.InsertRange(0, lowerer._hoisted);
        CompilationUnitSyntax root = new(statements, tree.Root.EndOfFileToken, tree.Root.StrictDirective);
        return SyntaxTree.FromLoweredRoot(tree.Text, root, tree.Diagnostics);
    }

    /// <summary>True when a tree still contains extension or annotation nodes anywhere.</summary>
    public static bool ContainsExtensionNodes(SyntaxTree tree) =>
        tree.Root.Statements.Any(ContainsExtensionNodes);

    private void CollectDeclaredNames(IReadOnlyList<StatementSyntax> statements)
    {
        foreach (StatementSyntax statement in statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export
                ? export.Declaration
                : statement;
            string? name = declaration switch
            {
                ClassDeclarationSyntax classDeclaration => classDeclaration.Identifier.Text,
                InterfaceDeclarationSyntax interfaceDeclaration => interfaceDeclaration.Identifier.Text,
                FunctionDeclarationSyntax function => function.Identifier.Text,
                VariableDeclarationSyntax variable => variable.Identifier.Text,
                _ => null
            };
            if (name is not null)
                _declaredNames.Add(name);
        }
    }

    private List<StatementSyntax> LowerStatements(
        IReadOnlyList<StatementSyntax> statements,
        FletSyntaxContexts context,
        int depth)
    {
        List<StatementSyntax> result = [];
        List<AnnotationStatementSyntax> pending = [];
        foreach (StatementSyntax statement in statements)
        {
            if (statement is AnnotationStatementSyntax annotation)
            {
                pending.Add(annotation);
                continue;
            }

            List<StatementSyntax> produced = LowerStatement(statement, context, depth);
            if (pending.Count > 0)
            {
                ApplyAnnotations(pending, produced);
                pending.Clear();
            }
            result.AddRange(produced);
        }

        foreach (AnnotationStatementSyntax orphan in pending)
        {
            if (IsBuiltInAnnotation(orphan.QualifiedName))
                continue;
            _diagnostics.Report(
                "FLET1713",
                $"Annotation '@{orphan.QualifiedName}' is not followed by a declaration it can target.",
                _source,
                orphan.Span);
        }
        return result;
    }

    private List<StatementSyntax> LowerStatement(StatementSyntax statement, FletSyntaxContexts context, int depth)
    {
        if (depth > MaxExpansionDepth)
        {
            if (!_depthReported)
            {
                _depthReported = true;
                _diagnostics.Report(
                    "FLET1711",
                    $"Extension lowering exceeded the maximum expansion depth of {MaxExpansionDepth}.",
                    _source,
                    statement.Span);
            }
            return [];
        }

        if (depth > 0 && !Spend(1, statement.Span))
            return [];

        return statement switch
        {
            ExtensionDeclarationSyntax extension => ExpandExtension(extension, context, depth),
            ExportDeclarationSyntax export => LowerExport(export, context, depth),
            _ => [RewriteStatement(statement, depth)]
        };
    }

    private List<StatementSyntax> LowerExport(ExportDeclarationSyntax export, FletSyntaxContexts context, int depth)
    {
        List<StatementSyntax> inner = LowerStatement(export.Declaration, context, depth);
        List<StatementSyntax> result = [];
        for (int index = 0; index < inner.Count; index++)
        {
            result.Add(index == 0
                ? new ExportDeclarationSyntax(export.ExportKeyword, inner[index])
                : inner[index]);
        }
        return result;
    }

    private List<StatementSyntax> ExpandExtension(
        ExtensionDeclarationSyntax node,
        FletSyntaxContexts context,
        int depth)
    {
        if ((node.Definition.Contexts & context) == 0)
        {
            _diagnostics.Report(
                "FLET1710",
                $"Syntax '{node.Definition.Id}' from feature '{node.FeatureName}' is not valid in this context.",
                _source,
                node.KeywordToken.Span);
            return [];
        }

        List<StatementSyntax> produced = [];
        foreach (FletDeclarationTemplate template in node.Definition.Lowering.Declarations)
        {
            if (template.Kind is "froglet" or "grammar")
            {
                if (Spend(1, node.KeywordToken.Span))
                    produced.AddRange(ExpandFroglet(node, template, context, depth));
                continue;
            }
            foreach (ExtensionDeclarationSyntax scope in Occurrences(node, template.ForEach))
            {
                if (!Spend(1, node.KeywordToken.Span))
                    return produced;
                List<StatementSyntax> after = [];
                StatementSyntax? declaration = ExpandDeclarationTemplate(template, scope, depth, after);
                if (declaration is not null)
                    produced.Add(declaration);
                if (after.Count > 0)
                {
                    if ((context & FletSyntaxContexts.TopLevel) == 0)
                    {
                        ReportInvalidTemplate(node, "a top-level declaration to initialize a static member with an expression");
                        continue;
                    }
                    produced.AddRange(after);
                }
            }
        }
        return produced;
    }

    /// <summary>
    /// A <c>froglet</c> lowering (FletFrogletLowering): the package's function reads the construct's text and answers
    /// Froglet, which is parsed here as any source is and lowered again: it may use the syntax the module has on, so
    /// that a construct nested in the text it copies is lowered too, within the expansion depth.
    /// </summary>
    private List<StatementSyntax> ExpandFroglet(
        ExtensionDeclarationSyntax node,
        FletDeclarationTemplate template,
        FletSyntaxContexts context,
        int depth)
    {
        if (template.Kind == "grammar")
            return ExpandGrammar(node, template, context, depth,
                $"The Froglet that syntax '{node.Definition.Id}' of feature '{node.FeatureName}' lowers to");
        IReadOnlyList<StatementSyntax>? statements = RunFroglet(node.Definition.Id, node.FeatureName,
            node.KeywordToken.Span, node.Span, template, _inAsyncFunction ? "async" : "sync");
        return statements is null ? [] : LowerStatements(statements, context, depth + 1);
    }

    /// <summary>
    /// A <c>froglet</c> lowering of an expression syntax: the Froglet it answers is one expression statement, whose
    /// expression replaces the construct.
    /// </summary>
    private ExpressionSyntax? ExpandFrogletExpression(
        ExtensionExpressionSyntax node,
        FletDeclarationTemplate template,
        int depth)
    {
        if (!Spend(1, node.KeywordToken.Span))
            return null;
        IReadOnlyList<StatementSyntax>? statements = RunFroglet(node.Definition.Id, node.FeatureName,
            node.KeywordToken.Span, node.Span, template, "expression");
        if (statements is null)
            return null;
        if (statements is not [ExpressionStatementSyntax { Expression: { } expression }])
        {
            _diagnostics.Report(
                FletPackageCodes.LoweringCodeFailed,
                $"Syntax '{node.Definition.Id}' of feature '{node.FeatureName}' is an expression: its Froglet " +
                "lowering must answer one expression.",
                _source,
                node.KeywordToken.Span);
            return null;
        }
        return RewriteExpression(expression, depth + 1);
    }

    /// <summary>
    /// Runs a <c>froglet</c> lowering (FletFrogletLowering) on the construct's text and parses the Froglet it answers
    /// as any source is, with the syntax the module has on: null once something was reported. Refused unless the
    /// project grants the feature <c>lowering-code</c>. <paramref name="where"/> tells a lowering function that takes
    /// a third parameter where the construct stands: "async" in a function that is async (declared so, or awaiting),
    /// "sync" elsewhere in statements, "expression" for an expression syntax.
    /// </summary>
    private IReadOnlyList<StatementSyntax>? RunFroglet(
        string syntaxId,
        string featureName,
        TextSpan keyword,
        TextSpan span,
        FletDeclarationTemplate template,
        string where)
    {
        string origin = $"The Froglet that syntax '{syntaxId}' of feature '{featureName}' lowers to";
        if (!_grantedPermissions.TryGetValue(featureName, out FletFeaturePermission granted) ||
            (granted & FletFeaturePermission.LoweringCode) == 0)
        {
            _diagnostics.Report(
                FletPackageCodes.LoweringCodeRefused,
                $"Syntax '{syntaxId}' of feature '{featureName}' is lowered by the package's own Froglet " +
                $"({FletFrogletLowering.HandlerId}), which runs only where the project allows it: write " +
                $"'features {{ {featureName} = [lowering-code] }}' in its manifest, or generate the code instead.",
                _source,
                keyword);
            return null;
        }
        if (_froglet is null)
        {
            _diagnostics.Report(
                FletPackageCodes.LoweringCodeRefused,
                $"Syntax '{syntaxId}' of feature '{featureName}' is lowered by the package's own Froglet " +
                $"({FletFrogletLowering.HandlerId}), which this host does not run.",
                _source,
                keyword);
            return null;
        }

        string text = _source.GetText(span);
        FletFrogletLoweringResult result = _froglet.Run(
            featureName,
            template.Module!,
            template.Function!,
            text,
            Path.GetFileName(_source.FilePath),
            where);
        if (result.Error is not null)
        {
            _diagnostics.Report(
                FletPackageCodes.LoweringCodeFailed,
                $"Syntax '{syntaxId}' of feature '{featureName}' could not be lowered: {result.Error}.",
                _source,
                keyword);
            return null;
        }

        // Lines that start with '!' are the function's own diagnostics: "!line:column: message", in the construct.
        string output = result.Output!;
        if (output.StartsWith('!'))
        {
            SourceText construct = SourceText.From(text, _source.FilePath);
            foreach (string line in output.Split('\n'))
            {
                if (!line.StartsWith('!'))
                    continue;
                ReportFromLowering(featureName, keyword, span.Start, construct, line[1..]);
            }
            return null;
        }

        return ParseExpansion(output, span, origin, null);
    }

    private List<StatementSyntax> ExpandGrammar(ExtensionDeclarationSyntax node, FletDeclarationTemplate template,
        FletSyntaxContexts context, int depth, string origin)
    {
        TextSpan span = node.Span;
        try
        {
            if (_froglet is null || template.Module is null)
                throw new IOException("No package grammar resolver.");
            LanguageDeclaration grammar = _froglet.Grammar(node.FeatureName, template.Module);
            if (!grammar.Embedded)
                throw new IOException("Declare forms = embedded to use this grammar inline.");
            if (template.PassthroughCapture is { } key)
            {
                if (node.FindCapture(key) is not { Value: string, Span: var body } || body.Length < 2)
                    throw new IOException($"Expected a tokens capture '{key}'.");
                span = TextSpan.FromBounds(body.Start + 1, body.End - 1);
            }
            LoweredDocument result = WorkbenchEngine.Lower(grammar,
                SourceText.From(_source.GetText(span), _source.FilePath), Fresh);
            foreach (WorkbenchDiagnostic error in result.Diagnostics)
                _diagnostics.Report(error.Code, error.Message, _source,
                    new TextSpan(span.Start + error.Span.Start, error.Span.Length));
            if (!result.IsClean || !Spend(1 + result.Froglet!.Length / 64, span))
                return [];
            var statements = ParseExpansion(result.Froglet, span, origin, result.Map);
            return statements is null ? [] : LowerStatements(statements, context, depth + 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FgramException or ArgumentException)
        {
            _diagnostics.Report(WorkbenchCodes.Declaration, $"{origin}: {ex.Message}", _source, node.KeywordToken.Span);
            return [];
        }
    }

    private IReadOnlyList<StatementSyntax>? ParseExpansion(string output, TextSpan span, string origin, FletSourceMap? map)
    {
        IReadOnlyList<StatementSyntax>? statements = Froglet.Parsing.Parser.ParseAnchored(
            _source,
            output,
            span.Start,
            _diagnostics,
            origin, map is null ? Fresh : null, _activeSet, span.Length, map);
        if (statements is null)
            return null;
        List<StatementSyntax> kept = new(statements.Count);
        foreach (StatementSyntax statement in statements)
        {
            if (statement is IncludeDeclarationSyntax include)
            {
                if (_hoistedTexts.Add(string.Join(".", include.PathSegments.Select(segment => segment.Text)) + " as " +
                                       include.Alias?.Text + " " + include.PathLiteral?.Text))
                    _hoisted.Add(include);
                continue;
            }
            kept.Add(statement);
        }
        return kept;
    }

    private void ReportFromLowering(string featureName, TextSpan keyword, int start, SourceText construct, string line)
    {
        // "line:column: message", both counted from 1 in the construct's text; anything else points at its keyword.
        TextSpan span = keyword;
        string message = line.Trim();
        string[] parts = line.Split(':', 3);
        if (parts.Length == 3 &&
            int.TryParse(parts[0], out int lineNumber) && int.TryParse(parts[1], out int column) &&
            lineNumber >= 1 && lineNumber <= construct.LineCount && column >= 1)
        {
            int offset = Math.Min(construct.GetLineStart(lineNumber - 1) + column - 1, construct.Length);
            span = new TextSpan(Math.Min(start + offset, Math.Max(0, _source.Length - 1)), 1);
            message = parts[2].Trim();
        }
        _diagnostics.Report(
            FletPackageCodes.LoweringCodeReported,
            $"{message} (feature '{featureName}')",
            _source,
            span);
    }

    /// <summary>
    /// The node itself when <paramref name="forEach"/> is null; otherwise one view of it per occurrence of that capture
    /// (a repeated pattern element captures once per match), in which the occurrence comes first, so that
    /// <see cref="ExtensionDeclarationSyntax.FindCapture"/> and template placeholders see it. None when it never matched.
    /// </summary>
    private static IEnumerable<ExtensionDeclarationSyntax> Occurrences(ExtensionDeclarationSyntax node, string? forEach)
    {
        if (forEach is null)
        {
            yield return node;
            yield break;
        }
        for (int index = 0; index < node.Captures.Count; index++)
        {
            FletSyntaxCapture current = node.Captures[index];
            if (!string.Equals(current.Name, forEach, StringComparison.Ordinal))
                continue;
            List<FletSyntaxCapture> ordered = [current];
            for (int other = 0; other < node.Captures.Count; other++)
            {
                if (other != index)
                    ordered.Add(node.Captures[other]);
            }
            yield return new ExtensionDeclarationSyntax(node.Definition, node.FeatureName, node.KeywordToken, ordered, node.Span);
        }
    }

    private StatementSyntax? ExpandDeclarationTemplate(
        FletDeclarationTemplate template,
        ExtensionDeclarationSyntax node,
        int depth,
        List<StatementSyntax> after)
    {
        FletSyntaxFactory factory = new(node.Span.Start);
        switch (template.Kind)
        {
            case "class" or "struct":
                return ExpandTypeTemplate(template, node, factory, depth, after);
            case "enum":
                return ExpandEnumTemplate(template, node, factory);
            case "global":
            {
                SyntaxToken? name = ResolveNameToken(template.Name, node, factory);
                if (name is null)
                    return ReportInvalidTemplate(node, "a name");
                TypeReferenceSyntax? type = ResolveType(template.Type, node, factory);
                if (type is null)
                    return ReportInvalidTemplate(node, "a type");
                ExpressionSyntax? initializer = template.Value is { } value
                    ? BuildExpression(value, node, new FletSyntaxFactory(node.Span.End), depth)
                    : ResolveOptionalExpression(template.Initializer, node, depth);
                if (template.Value is not null && initializer is null)
                    return null;
                RecordMetadata(template.Metadata, node, name.Text);
                return new VariableDeclarationSyntax(
                    keyword: null,
                    name,
                    colonToken: null,
                    type,
                    initializer is null ? null : factory.Token(SyntaxKind.EqualsToken, "="),
                    initializer);
            }
            case "function":
            {
                SyntaxToken? name = ResolveNameToken(template.Name, node, factory);
                if (name is null)
                    return ReportInvalidTemplate(node, "a name");
                IReadOnlyList<ParameterSyntax> parameters =
                    template.Parameters?.Capture is { } parameterCapture &&
                    node.FindCapture(parameterCapture)?.Value is IReadOnlyList<ParameterSyntax> captured
                        ? captured
                        : [];
                BlockStatementSyntax body =
                    template.Body?.Capture is { } bodyCapture &&
                    node.FindCapture(bodyCapture)?.Value is BlockStatementSyntax capturedBody
                        ? (BlockStatementSyntax)RewriteStatement(capturedBody, depth + 1)
                        : factory.Block();
                RecordMetadata(template.Metadata, node, name.Text);
                return new FunctionDeclarationSyntax(
                    overrideKeyword: null,
                    abstractKeyword: null,
                    staticKeyword: null,
                    factory.Keyword(SyntaxKind.FunKeyword, "fun"),
                    name,
                    factory.Token(SyntaxKind.OpenParenthesisToken, "("),
                    parameters,
                    factory.Token(SyntaxKind.CloseParenthesisToken, ")"),
                    returnTypeColonToken: null,
                    returnType: null,
                    body);
            }
            case "expressionStatement":
            {
                if (template.Expression is null)
                    return ReportInvalidTemplate(node, "an expression");
                // Fabricated tokens anchor at the construct's end so spans built from a mix of
                // captured (earlier) and fabricated nodes stay ordered.
                FletSyntaxFactory expressionFactory = new(node.Span.End);
                ExpressionSyntax? expression = BuildExpression(
                    template.Expression,
                    node,
                    expressionFactory,
                    depth);
                if (expression is null)
                    return null;
                RecordMetadata(template.Metadata, node, node.Definition.Id);
                return new ExpressionStatementSyntax(expression);
            }
            case "passthrough":
            {
                if (template.PassthroughCapture is null ||
                    node.FindCapture(template.PassthroughCapture)?.Value is not StatementSyntax passed)
                {
                    return ReportInvalidTemplate(node, "a passthrough capture");
                }
                StatementSyntax lowered = RewriteStatement(passed, depth + 1);
                string targetName = lowered switch
                {
                    VariableDeclarationSyntax variable => variable.Identifier.Text,
                    FunctionDeclarationSyntax function => function.Identifier.Text,
                    _ => node.Definition.Id
                };
                RecordMetadata(template.Metadata, node, targetName);
                return lowered;
            }
            default:
                return ReportInvalidTemplate(node, $"a supported declaration kind (found '{template.Kind}')");
        }
    }

    /// <summary>An <c>enum</c> with one variant per occurrence of the <c>cases</c> capture (each an identifier).</summary>
    private StatementSyntax? ExpandEnumTemplate(
        FletDeclarationTemplate template,
        ExtensionDeclarationSyntax node,
        FletSyntaxFactory factory)
    {
        SyntaxToken? name = ResolveNameToken(template.Name, node, factory);
        if (name is null)
            return ReportInvalidTemplate(node, "an enum name");
        if (template.Cases?.Capture is not { } casesCapture)
            return ReportInvalidTemplate(node, "'cases' naming the capture of the enum's variants");
        List<EnumVariantSyntax> variants = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletSyntaxCapture capture in node.Captures)
        {
            if (!string.Equals(capture.Name, casesCapture, StringComparison.Ordinal))
                continue;
            if (capture.Value is not SyntaxToken variant)
                return ReportInvalidTemplate(node, $"identifiers in the capture '{casesCapture}'");
            if (!seen.Add(variant.Text))
            {
                _diagnostics.Report(
                    "FLET1716",
                    $"The enum '{name.Text}' generated by '{node.Definition.Id}' has the variant '{variant.Text}' twice.",
                    _source,
                    variant.Span);
                continue;
            }
            if (!Spend(1, variant.Span))
                break;
            variants.Add(new EnumVariantSyntax(variant, [], variant.Span));
        }
        if (variants.Count == 0)
            return ReportInvalidTemplate(node, $"at least one variant in the capture '{casesCapture}'");
        RecordMetadata(template.Metadata, node, name.Text);
        return new EnumDeclarationSyntax(
            factory.Keyword(SyntaxKind.EnumKeyword, "enum"),
            name,
            factory.Token(SyntaxKind.OpenBraceToken, "{"),
            variants,
            factory.Token(SyntaxKind.CloseBraceToken, "}"));
    }

    private StatementSyntax? ExpandTypeTemplate(
        FletDeclarationTemplate template,
        ExtensionDeclarationSyntax node,
        FletSyntaxFactory factory,
        int depth,
        List<StatementSyntax> after)
    {
        SyntaxToken? name = ResolveNameToken(template.Name, node, factory);
        if (name is null)
            return ReportInvalidTemplate(node, "a type name");

        List<StatementSyntax> members;
        SyntaxToken openBrace;
        SyntaxToken closeBrace;
        if (template.Body?.Capture is { } bodyCapture &&
            node.FindCapture(bodyCapture)?.Value is ExtensionClassBodyCapture body)
        {
            members = LowerStatements(body.Members, FletSyntaxContexts.ClassBody, depth + 1);
            openBrace = body.OpenBraceToken;
            closeBrace = body.CloseBraceToken;
        }
        else
        {
            members = [];
            openBrace = factory.Token(SyntaxKind.OpenBraceToken, "{");
            closeBrace = factory.Token(SyntaxKind.CloseBraceToken, "}");
        }

        foreach (FletFieldTemplate field in template.Fields ?? [])
        foreach (ExtensionDeclarationSyntax scope in Occurrences(node, field.ForEach))
        {
            SyntaxToken? fieldName = ResolveNameToken(field.Name, scope, factory);
            string? fieldType = ResolveText(field.Type, scope);
            if (fieldName is null || fieldType is null)
            {
                ReportInvalidTemplate(node, "a field type and name");
                continue;
            }
            bool nullable = fieldType.EndsWith('?');
            ExpressionSyntax? defaultValue = field.Default is null
                ? null
                : BuildExpression(field.Default, scope, factory, depth);
            if (field.IsStatic && defaultValue is not null and not LiteralExpressionSyntax)
            {
                // A class field's default is a literal (FLET1405); a static one that is computed is declared bare and
                // assigned when the module starts, after the type: `Type.field = value;`.
                // Same origin as the value, so the assignment's span stays ordered.
                after.Add(factory.Statement(factory.AssignMember(factory.Name(name.Text), fieldName.Text, defaultValue)));
                // Until then it holds a literal of its type where the type has no default of its own (a String).
                defaultValue = nullable ? null : fieldType switch
                {
                    "String" => factory.StringLiteral(string.Empty),
                    "Int" or "Int64" or "Int32" or "Int16" or "Int8" or "UInt64" or "UInt32" or "UInt16" or "UInt8" =>
                        factory.IntLiteral(0),
                    _ => null
                };
            }
            members.Add(new VariableDeclarationSyntax(
                keyword: null,
                fieldName,
                colonToken: null,
                factory.Type(nullable ? fieldType[..^1] : fieldType, nullable),
                defaultValue is null ? null : factory.Token(SyntaxKind.EqualsToken, "="),
                defaultValue,
                privateKeyword: field.IsPrivate ? factory.Keyword(SyntaxKind.PrivateKeyword, "private") : null,
                staticKeyword: field.IsStatic ? factory.Keyword(SyntaxKind.StaticKeyword, "static") : null));
        }

        foreach (FletHandlerReference reference in template.Handlers ?? [])
        {
            IReadOnlyList<StatementSyntax>? generated = InvokeHandler(
                reference,
                node.FeatureName,
                name.Text,
                node,
                members,
                new Dictionary<string, object?>(StringComparer.Ordinal),
                node.KeywordToken.Span);
            if (generated is not null)
                members.AddRange(generated);
        }

        SyntaxToken? colonToken = null;
        List<TypeReferenceSyntax> interfaces = [];
        List<SyntaxToken> interfaceCommas = [];
        foreach (string interfaceName in template.Interfaces ?? [])
        {
            colonToken ??= factory.Token(SyntaxKind.ColonToken, ":");
            if (interfaces.Count > 0)
                interfaceCommas.Add(factory.Token(SyntaxKind.CommaToken, ","));
            interfaces.Add(factory.Type(interfaceName));
        }

        RecordMetadata(template.Metadata, node, name.Text);
        return new ClassDeclarationSyntax(
            abstractKeyword: null,
            template.Kind == "struct"
                ? factory.Keyword(SyntaxKind.StructKeyword, "struct")
                : factory.Keyword(SyntaxKind.ClassKeyword, "class"),
            name,
            extendsKeyword: null,
            baseType: null,
            colonToken,
            interfaces,
            interfaceCommas,
            openBrace,
            members,
            closeBrace);
    }

    /// <summary>The annotations the compiler itself understands, which no extension package declares.</summary>
    private static bool IsBuiltInAnnotation(string name) => name is "allow" or "symbol" or "platform" or "compute";

    private void ApplyAnnotations(
        IReadOnlyList<AnnotationStatementSyntax> annotations,
        List<StatementSyntax> produced)
    {
        int targetIndex = produced.FindIndex(candidate =>
            (candidate is ExportDeclarationSyntax export ? export.Declaration : candidate)
                is ClassDeclarationSyntax or VariableDeclarationSyntax or FunctionDeclarationSyntax);
        HashSet<string> applied = new(StringComparer.Ordinal);
        foreach (AnnotationStatementSyntax annotation in annotations)
        {
            // @allow is a built-in diagnostic directive, not a feature annotation. It is parsed
            // and validated by FletAllowAnnotationProcessor and removed at this lowering boundary.
            // @symbol names the C symbol of an export; only frog build --lib reads it (FletCLibraryExports).
            // @compute marks a function the web build also compiles to WebAssembly (Froglet.Js/Web/Wasm, compute.md).
            if (IsBuiltInAnnotation(annotation.QualifiedName))
                continue;

            if (targetIndex < 0)
            {
                _diagnostics.Report(
                    "FLET1713",
                    $"Annotation '@{annotation.QualifiedName}' is not followed by a declaration it can target.",
                    _source,
                    annotation.Span);
                continue;
            }
            ApplyAnnotation(annotation, produced, targetIndex, applied);
        }
    }

    private void ApplyAnnotation(
        AnnotationStatementSyntax annotation,
        List<StatementSyntax> produced,
        int targetIndex,
        HashSet<string> applied)
    {
        if (!_activeSet.TryGetAnnotation(annotation.QualifiedName, out FletActiveAnnotation? active))
        {
            _diagnostics.Report(
                "FLET1712",
                $"Annotation '@{annotation.QualifiedName}' is not declared by any active feature manifest; " +
                "check the spelling and the corresponding 'use' activation.",
                _source,
                annotation.Span);
            return;
        }

        bool isExported = produced[targetIndex] is ExportDeclarationSyntax;
        StatementSyntax target = produced[targetIndex] is ExportDeclarationSyntax export
            ? export.Declaration
            : produced[targetIndex];
        FletAnnotationTargets targetKind = target switch
        {
            ClassDeclarationSyntax { IsStruct: true } => FletAnnotationTargets.Struct,
            ClassDeclarationSyntax => FletAnnotationTargets.Class,
            VariableDeclarationSyntax => FletAnnotationTargets.Global,
            FunctionDeclarationSyntax => FletAnnotationTargets.Function,
            _ => FletAnnotationTargets.None
        };
        if ((active!.Definition.Targets & targetKind) == 0)
        {
            _diagnostics.Report(
                "FLET1713",
                $"Annotation '@{annotation.QualifiedName}' cannot target this declaration kind.",
                _source,
                annotation.Span);
            return;
        }
        if (!active.Definition.Repeatable && !applied.Add(annotation.QualifiedName))
        {
            _diagnostics.Report(
                "FLET1714",
                $"Annotation '@{annotation.QualifiedName}' is not repeatable on one declaration.",
                _source,
                annotation.Span);
            return;
        }

        Dictionary<string, object?> arguments = ValidateAnnotationArguments(annotation, active.Definition);
        string targetName = target switch
        {
            ClassDeclarationSyntax classDeclaration => classDeclaration.Identifier.Text,
            VariableDeclarationSyntax variable => variable.Identifier.Text,
            FunctionDeclarationSyntax function => function.Identifier.Text,
            _ => annotation.QualifiedName
        };

        if (active.Definition.Metadata is not null)
        {
            SortedDictionary<string, string> values = new(StringComparer.Ordinal);
            foreach ((string key, string value) in active.Definition.Metadata)
                values[key] = value;
            foreach ((string key, object? value) in arguments)
                values[$"argument.{key}"] = value?.ToString() ?? "null";
            _metadata.Add(new FletExtensionMetadataRecord(
                active.FeatureName,
                active.Definition.Metadata.TryGetValue("kind", out string? kind) ? kind : "annotation",
                targetName,
                values,
                annotation.Span));
        }

        if (active.Definition.Handler is { } reference)
        {
            if (target is FunctionDeclarationSyntax function &&
                _handlers.TryGetValue(reference.Id, out IFletLoweringHandler? candidate) &&
                candidate is IFletFunctionLoweringHandler)
            {
                FunctionDeclarationSyntax? rewrittenFunction =
                    InvokeFunctionHandler(reference, active.FeatureName, function, arguments, annotation.Span);
                if (rewrittenFunction is not null)
                {
                    produced[targetIndex] = isExported
                        ? new ExportDeclarationSyntax(
                            ((ExportDeclarationSyntax)produced[targetIndex]).ExportKeyword,
                            rewrittenFunction)
                        : rewrittenFunction;
                }
                return;
            }
            if (target is not ClassDeclarationSyntax targetClass)
            {
                _diagnostics.Report(
                    "FLET1713",
                    $"Annotation '@{annotation.QualifiedName}' requires a class or struct target for its handler.",
                    _source,
                    annotation.Span);
                return;
            }
            IReadOnlyList<StatementSyntax>? generated = InvokeHandler(
                reference,
                active.FeatureName,
                targetClass.Identifier.Text,
                extensionNode: null,
                targetClass.Members,
                arguments,
                annotation.Span);
            if (generated is { Count: > 0 })
            {
                ClassDeclarationSyntax rewritten = new(
                    targetClass.AbstractKeyword,
                    targetClass.ClassKeyword,
                    targetClass.Identifier,
                    targetClass.ExtendsKeyword,
                    targetClass.BaseType,
                    targetClass.InterfaceColonToken,
                    targetClass.InterfaceTypes,
                    targetClass.InterfaceCommaTokens,
                    targetClass.OpenBraceToken,
                    [.. targetClass.Members, .. generated],
                    targetClass.CloseBraceToken);
                produced[targetIndex] = isExported
                    ? new ExportDeclarationSyntax(
                        ((ExportDeclarationSyntax)produced[targetIndex]).ExportKeyword,
                        rewritten)
                    : rewritten;
            }
        }
    }

    private Dictionary<string, object?> ValidateAnnotationArguments(
        AnnotationStatementSyntax annotation,
        FletAnnotationExtension definition)
    {
        Dictionary<string, object?> values = new(StringComparer.Ordinal);
        foreach (AnnotationArgumentSyntax argument in annotation.Arguments)
        {
            FletAnnotationParameter? parameter = definition.Parameters
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, argument.NameToken.Text, StringComparison.Ordinal));
            if (parameter is null)
            {
                _diagnostics.Report(
                    "FLET1714",
                    $"Annotation '@{definition.Name}' has no parameter '{argument.NameToken.Text}'.",
                    _source,
                    argument.Span);
                continue;
            }
            if (values.ContainsKey(parameter.Name))
            {
                _diagnostics.Report(
                    "FLET1714",
                    $"Annotation argument '{parameter.Name}' is supplied more than once.",
                    _source,
                    argument.Span);
                continue;
            }
            if (argument.Value is not LiteralExpressionSyntax literal ||
                !IsArgumentTypeCompatible(parameter.TypeName, literal.Value))
            {
                _diagnostics.Report(
                    "FLET1714",
                    $"Annotation argument '{parameter.Name}' must be a literal of type {parameter.TypeName}.",
                    _source,
                    argument.Value.Span);
                continue;
            }
            values[parameter.Name] = literal.Value;
        }

        foreach (FletAnnotationParameter parameter in definition.Parameters)
        {
            if (values.ContainsKey(parameter.Name))
                continue;
            if (parameter.Required)
            {
                _diagnostics.Report(
                    "FLET1714",
                    $"Annotation '@{definition.Name}' requires the argument '{parameter.Name}'.",
                    _source,
                    annotation.Span);
                continue;
            }
            values[parameter.Name] = parameter.DefaultValue;
        }
        return values;
    }

    private static bool IsArgumentTypeCompatible(string typeName, object? value) => typeName switch
    {
        "String" => value is string,
        "Int" => value is long,
        "Float" => value is double or long,
        "Bool" => value is bool,
        _ => false
    };

    private FunctionDeclarationSyntax? InvokeFunctionHandler(
        FletHandlerReference reference,
        string featureName,
        FunctionDeclarationSyntax function,
        IReadOnlyDictionary<string, object?> annotationArguments,
        TextSpan originSpan)
    {
        if (!TryResolveHandler(reference, featureName, originSpan, out IFletLoweringHandler? resolved) ||
            resolved is not IFletFunctionLoweringHandler handler)
            return null;
        if (function.Body is null)
        {
            _diagnostics.Report(
                "FLET1713",
                $"Lowering handler '{reference.Id}' needs a function with a body.",
                _source,
                originSpan);
            return null;
        }

        FletFunctionLoweringContext context = new(
            featureName,
            function,
            _source.GetText(function.Span),
            originSpan,
            annotationArguments,
            new FletSyntaxFactory(originSpan.Start),
            (code, message, span) => _diagnostics.Report(code, message, _source, span));
        BlockStatementSyntax? body = handler.RewriteFunction(context);
        if (body is null || !Spend(body.Statements.Count, originSpan))
            return null;
        return new FunctionDeclarationSyntax(
            function.OverrideKeyword,
            function.AbstractKeyword,
            function.StaticKeyword,
            function.FunKeyword,
            function.Identifier,
            function.OpenParenthesisToken,
            function.Parameters,
            function.CloseParenthesisToken,
            function.ReturnTypeColonToken,
            function.ReturnType,
            body,
            function.ExternKeyword,
            function.ExternLibrary,
            function.ExternAsKeyword,
            function.ExternSymbol,
            function.TypeParameters,
            function.AsyncKeyword,
            function.ExternFreeKeyword,
            function.ExternFreeSymbol);
    }

    private IReadOnlyList<StatementSyntax>? InvokeHandler(
        FletHandlerReference reference,
        string featureName,
        string targetName,
        ExtensionDeclarationSyntax? extensionNode,
        IReadOnlyList<StatementSyntax> existingMembers,
        IReadOnlyDictionary<string, object?> annotationArguments,
        TextSpan originSpan)
    {
        if (!TryResolveHandler(reference, featureName, originSpan, out IFletLoweringHandler? handler))
            return null;

        FletLoweringHandlerContext context = new(
            featureName,
            targetName,
            originSpan,
            extensionNode?.Captures ?? [],
            existingMembers,
            annotationArguments,
            new FletSyntaxFactory(originSpan.Start),
            (code, message) => _diagnostics.Report(code, message, _source, originSpan));
        IReadOnlyList<StatementSyntax> members = handler!.GenerateMembers(context);
        return Spend(members.Count, originSpan) ? members : [];
    }

    private bool TryResolveHandler(
        FletHandlerReference reference,
        string featureName,
        TextSpan originSpan,
        out IFletLoweringHandler? handler)
    {
        if (!_handlers.TryGetValue(reference.Id, out handler))
        {
            _diagnostics.Report(
                "FLET1715",
                $"Feature '{featureName}' references the lowering handler '{reference.Id}', which is not " +
                "registered by any installed plugin.",
                _source,
                originSpan);
            return false;
        }
        if (handler.Version.Major != reference.Version.Major || handler.Version < reference.Version)
        {
            _diagnostics.Report(
                "FLET1715",
                $"Lowering handler '{reference.Id}' version {handler.Version} is not compatible with the " +
                $"requested version {reference.Version}.",
                _source,
                originSpan);
            return false;
        }
        FletFeaturePermission granted = _grantedPermissions.TryGetValue(
            featureName,
            out FletFeaturePermission permissions)
            ? permissions
            : FletFeaturePermission.None;
        if (!granted.HasFlag(handler.RequiredPermission))
        {
            _diagnostics.Report(
                "FLET1715",
                $"Lowering handler '{reference.Id}' requires the " +
                $"'{FletFeaturePermissionFacts.Format(handler.RequiredPermission)}' permission, which " +
                $"'{FletProjectManifest.DefaultFileName}' does not grant to feature '{featureName}'.",
                _source,
                originSpan);
            return false;
        }
        return true;
    }

    private SyntaxToken? ResolveNameToken(
        FletTemplateValue? value,
        ExtensionDeclarationSyntax node,
        FletSyntaxFactory factory)
    {
        if (value?.Capture is { } capture)
            return node.FindCapture(capture)?.Value as SyntaxToken;
        if (value?.Template is { } template)
        {
            string? resolved = InterpolateTemplate(template, node);
            if (resolved is null || resolved.Length > FletPackageLimits.MaxGeneratedNameLength)
            {
                ReportGeneratedTooLong(node, "a name", FletPackageLimits.MaxGeneratedNameLength);
                return null;
            }
            if (template.StartsWith("__local_", StringComparison.Ordinal))
                resolved = Fresh.Template(node, resolved);
            if (!_declaredNames.Add(resolved))
            {
                _diagnostics.Report(
                    "FLET1716",
                    $"Generated declaration name '{resolved}' collides with an existing declaration.",
                    _source,
                    node.KeywordToken.Span);
                return null;
            }
            return factory.Identifier(resolved);
        }
        return null;
    }

    private TypeReferenceSyntax? ResolveType(
        FletTemplateValue? value,
        ExtensionDeclarationSyntax node,
        FletSyntaxFactory factory)
    {
        if (value?.Capture is { } capture)
            return node.FindCapture(capture)?.Value as TypeReferenceSyntax;
        if (value?.Template is { } template)
        {
            string? resolved = InterpolateTemplate(template, node);
            if (resolved is null || resolved.Length > FletPackageLimits.MaxGeneratedNameLength)
            {
                ReportGeneratedTooLong(node, "a type", FletPackageLimits.MaxGeneratedNameLength);
                return null;
            }
            bool nullable = resolved.EndsWith('?');
            return factory.Type(nullable ? resolved[..^1] : resolved, nullable);
        }
        return null;
    }

    private string? ResolveText(FletTemplateValue? value, ExtensionDeclarationSyntax node)
    {
        if (value?.Capture is { } capture)
        {
            return node.FindCapture(capture)?.Value switch
            {
                SyntaxToken token => token.Text,
                TypeReferenceSyntax type => type.Name,
                string text => text,
                _ => null
            };
        }
        if (value?.Template is not { } template)
            return null;
        string? generated = InterpolateTemplate(template, node);
        if (generated is not null && generated.Length <= FletPackageLimits.MaxGeneratedNameLength)
            return generated;
        ReportGeneratedTooLong(node, "a type", FletPackageLimits.MaxGeneratedNameLength);
        return null;
    }

    private ExpressionSyntax? ResolveOptionalExpression(
        FletTemplateValue? value,
        ExtensionDeclarationSyntax node,
        int depth)
    {
        if (value?.Capture is not { } capture)
            return null;
        if (node.FindCapture(capture)?.Value is ExpressionSyntax expression)
            return RewriteExpression(expression, depth + 1);
        return null;
    }

    /// <summary>
    /// Substitutes <c>{feature}</c>, <c>{syntax}</c> and each <c>{capture}</c> in <paramref name="template"/>. The result
    /// is null when it would be longer than <see cref="FletPackageLimits.MaxGeneratedStringLength"/>: a template of
    /// many placeholders over a long capture is never built, and the caller reports it (FLET1746).
    /// </summary>
    private string? InterpolateTemplate(string template, ExtensionDeclarationSyntax node)
    {
        string result = template
            .Replace("{feature}", node.FeatureName.Replace('.', '_'), StringComparison.Ordinal)
            .Replace("{syntax}", node.Definition.Id, StringComparison.Ordinal);
        foreach (FletSyntaxCapture capture in node.Captures)
        {
            string placeholder = "{" + capture.Name + "}";
            if (!result.Contains(placeholder, StringComparison.Ordinal))
                continue;
            string text = capture.Value switch
            {
                SyntaxToken token => token.Text,
                TypeReferenceSyntax type => type.BaseName,
                string value => value,
                _ => string.Empty
            };
            int occurrences = (result.Length - result.Replace(placeholder, string.Empty, StringComparison.Ordinal).Length) /
                placeholder.Length;
            long grown = result.Length + (long)occurrences * (text.Length - placeholder.Length);
            if (grown > FletPackageLimits.MaxGeneratedStringLength)
                return null;
            result = result.Replace(placeholder, text, StringComparison.Ordinal);
        }
        Spend(1 + result.Length / 64, node.KeywordToken.Span);
        return result;
    }

    private ExpressionSyntax? BuildExpression(
        FletExpressionTemplate template,
        ExtensionDeclarationSyntax node,
        FletSyntaxFactory factory,
        int depth)
    {
        if (!Spend(1, node.KeywordToken.Span))
            return null;
        switch (template.Kind)
        {
            case "capture":
                if (node.FindCapture(template.Capture!)?.Value is ExpressionSyntax captured)
                    return RewriteExpression(captured, depth + 1);
                ReportInvalidTemplate(node, $"an expression capture '{template.Capture}'");
                return null;
            case "intLiteral":
                return factory.IntLiteral(template.IntegerValue);
            case "name":
                return factory.Name(Fresh.Template(node, template.Name!));
            case "stringTemplate":
            {
                string? text = InterpolateTemplate(template.StringTemplate!, node);
                if (text is null)
                {
                    ReportGeneratedTooLong(node, "a string", FletPackageLimits.MaxGeneratedStringLength);
                    return null;
                }
                return factory.StringLiteral(text);
            }
            case "call":
            {
                List<ExpressionSyntax> arguments = [];
                foreach (FletExpressionTemplate argument in template.Arguments ?? [])
                {
                    ExpressionSyntax? built = BuildExpression(argument, node, factory, depth);
                    if (built is null)
                        return null;
                    arguments.Add(built);
                }
                return factory.Call(factory.Name(Fresh.Template(node, template.Name!)), arguments.ToArray());
            }
            case "binary":
            {
                ExpressionSyntax? left = BuildExpression(template.Left!, node, factory, depth);
                ExpressionSyntax? right = BuildExpression(template.Right!, node, factory, depth);
                if (left is null || right is null)
                    return null;
                SyntaxKind? operatorKind = template.Operator switch
                {
                    "+" => SyntaxKind.PlusToken,
                    "-" => SyntaxKind.MinusToken,
                    "*" => SyntaxKind.StarToken,
                    "/" => SyntaxKind.SlashToken,
                    "%" => SyntaxKind.PercentToken,
                    "==" => SyntaxKind.EqualsEqualsToken,
                    "!=" => SyntaxKind.BangEqualsToken,
                    "&&" => SyntaxKind.AmpersandAmpersandToken,
                    "||" => SyntaxKind.PipePipeToken,
                    "??" => SyntaxKind.QuestionQuestionToken,
                    _ => null
                };
                if (operatorKind is null)
                {
                    ReportInvalidTemplate(node, $"a supported binary operator (found '{template.Operator}')");
                    return null;
                }
                return factory.Binary(left, operatorKind.Value, right);
            }
            default:
                ReportInvalidTemplate(node, $"a supported expression template (found '{template.Kind}')");
                return null;
        }
    }

    private StatementSyntax? ReportInvalidTemplate(ExtensionDeclarationSyntax node, string expected)
    {
        _diagnostics.Report(
            "FLET1708",
            $"The lowering of syntax '{node.Definition.Id}' from feature '{node.FeatureName}' is invalid: " +
            $"it requires {expected}.",
            _source,
            node.KeywordToken.Span);
        return null;
    }

    /// <summary>A function's body, lowered knowing whether the function is async.</summary>
    private BlockStatementSyntax RewriteBody(BlockStatementSyntax body, bool isAsync, int depth)
    {
        bool outer = _inAsyncFunction;
        _inAsyncFunction = isAsync;
        try
        {
            return (BlockStatementSyntax)RewriteStatement(body, depth);
        }
        finally
        {
            _inAsyncFunction = outer;
        }
    }

    private StatementSyntax RewriteStatement(StatementSyntax statement, int depth)
    {
        switch (statement)
        {
            case BlockStatementSyntax block:
            {
                List<StatementSyntax> statements = LowerStatements(
                    block.Statements,
                    FletSyntaxContexts.Block,
                    depth);
                return statements.SequenceEqual(block.Statements)
                    ? block
                    : new BlockStatementSyntax(block.OpenBraceToken, statements, block.CloseBraceToken);
            }
            case ClassDeclarationSyntax classDeclaration:
            {
                List<StatementSyntax> members = LowerStatements(
                    classDeclaration.Members,
                    FletSyntaxContexts.ClassBody,
                    depth);
                return members.SequenceEqual(classDeclaration.Members)
                    ? classDeclaration
                    : new ClassDeclarationSyntax(
                        classDeclaration.AbstractKeyword,
                        classDeclaration.ClassKeyword,
                        classDeclaration.Identifier,
                        classDeclaration.ExtendsKeyword,
                        classDeclaration.BaseType,
                        classDeclaration.InterfaceColonToken,
                        classDeclaration.InterfaceTypes,
                        classDeclaration.InterfaceCommaTokens,
                        classDeclaration.OpenBraceToken,
                        members,
                        classDeclaration.CloseBraceToken);
            }
            case FunctionDeclarationSyntax function when function.Body is not null:
            {
                BlockStatementSyntax body = RewriteBody(function.Body,
                    Froglet.Compilation.AsyncLowerer.IsAsyncBody(function.AsyncKeyword is not null, function.Body), depth);
                return ReferenceEquals(body, function.Body)
                    ? function
                    : new FunctionDeclarationSyntax(
                        function.OverrideKeyword,
                        function.AbstractKeyword,
                        function.StaticKeyword,
                        function.FunKeyword,
                        function.Identifier,
                        function.OpenParenthesisToken,
                        function.Parameters,
                        function.CloseParenthesisToken,
                        function.ReturnTypeColonToken,
                        function.ReturnType,
                        body,
                        function.ExternKeyword,
                        function.ExternLibrary,
                        function.ExternAsKeyword,
                        function.ExternSymbol,
                        function.TypeParameters,
                        function.AsyncKeyword,
                        function.ExternFreeKeyword,
                        function.ExternFreeSymbol);
            }
            case ConstructorDeclarationSyntax constructor:
            {
                BlockStatementSyntax body = RewriteBody(constructor.Body, isAsync: false, depth);
                return ReferenceEquals(body, constructor.Body)
                    ? constructor
                    : new ConstructorDeclarationSyntax(
                        constructor.InitKeyword,
                        constructor.OpenParenthesisToken,
                        constructor.Parameters,
                        constructor.CloseParenthesisToken,
                        body,
                        constructor.NameToken);
            }
            case EventDeclarationSyntax eventDeclaration:
            {
                BlockStatementSyntax body = RewriteBody(eventDeclaration.Body,
                    eventDeclaration.AsyncKeyword is not null, depth);
                return ReferenceEquals(body, eventDeclaration.Body)
                    ? eventDeclaration
                    : new EventDeclarationSyntax(
                        eventDeclaration.OnKeyword,
                        eventDeclaration.PathSegments,
                        eventDeclaration.Parameters,
                        body,
                        eventDeclaration.AsyncKeyword);
            }
            case VariableDeclarationSyntax variable when variable.Initializer is not null:
            {
                ExpressionSyntax initializer = RewriteExpression(variable.Initializer, depth);
                return ReferenceEquals(initializer, variable.Initializer)
                    ? variable
                    : new VariableDeclarationSyntax(
                        variable.Keyword,
                        variable.Identifier,
                        variable.ColonToken,
                        variable.Type,
                        variable.EqualsToken,
                        initializer,
                        variable.RefKeyword,
                        variable.PrivateKeyword,
                        variable.ReadonlyKeyword,
                        variable.StaticKeyword);
            }
            case IfStatementSyntax ifStatement:
            {
                ExpressionSyntax condition = RewriteExpression(ifStatement.Condition, depth);
                BlockStatementSyntax then = (BlockStatementSyntax)RewriteStatement(ifStatement.ThenStatement, depth);
                StatementSyntax? elseStatement = ifStatement.ElseStatement is null
                    ? null
                    : RewriteStatement(ifStatement.ElseStatement, depth);
                bool unchanged = ReferenceEquals(condition, ifStatement.Condition) &&
                    ReferenceEquals(then, ifStatement.ThenStatement) &&
                    ReferenceEquals(elseStatement, ifStatement.ElseStatement);
                return unchanged
                    ? ifStatement
                    : new IfStatementSyntax(ifStatement.IfKeyword, condition, then,
                        ifStatement.ElseKeyword, elseStatement);
            }
            case WhileStatementSyntax whileStatement:
            {
                ExpressionSyntax condition = RewriteExpression(whileStatement.Condition, depth);
                BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(whileStatement.Body, depth);
                return ReferenceEquals(condition, whileStatement.Condition) &&
                    ReferenceEquals(body, whileStatement.Body)
                        ? whileStatement
                        : new WhileStatementSyntax(whileStatement.WhileKeyword, condition, body);
            }
            case ForStatementSyntax forStatement:
            {
                ExpressionSyntax collection = RewriteExpression(forStatement.Collection, depth);
                BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(forStatement.Body, depth);
                return ReferenceEquals(collection, forStatement.Collection) &&
                    ReferenceEquals(body, forStatement.Body)
                        ? forStatement
                        : new ForStatementSyntax(
                            forStatement.ForKeyword,
                            forStatement.OpenParenthesisToken,
                            forStatement.Identifier,
                            forStatement.InKeyword,
                            collection,
                            forStatement.CloseParenthesisToken,
                            body,
                            forStatement.AwaitKeyword,
                            forStatement.CommaTokens,
                            forStatement.AdditionalIdentifiers);
            }
            case UsingStatementSyntax usingStatement:
            {
                VariableDeclarationSyntax declaration =
                    (VariableDeclarationSyntax)RewriteStatement(usingStatement.Declaration, depth);
                BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(usingStatement.Body, depth);
                return ReferenceEquals(declaration, usingStatement.Declaration) &&
                    ReferenceEquals(body, usingStatement.Body)
                        ? usingStatement
                        : new UsingStatementSyntax(usingStatement.UsingKeyword, declaration, body);
            }
            case TryStatementSyntax tryStatement:
            {
                BlockStatementSyntax tryBody = (BlockStatementSyntax)RewriteStatement(tryStatement.TryBody, depth);
                List<CatchClauseSyntax> catches = tryStatement.CatchClauses
                    .Select(clause =>
                    {
                        BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(clause.Body, depth);
                        return ReferenceEquals(body, clause.Body)
                            ? clause
                            : new CatchClauseSyntax(
                                clause.CatchKeyword,
                                clause.OpenParenthesisToken,
                                clause.ErrorParameter,
                                clause.CloseParenthesisToken,
                                body);
                    })
                    .ToList();
                FinallyClauseSyntax? finallyClause = tryStatement.FinallyClause;
                if (finallyClause is not null)
                {
                    BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(finallyClause.Body, depth);
                    if (!ReferenceEquals(body, finallyClause.Body))
                        finallyClause = new FinallyClauseSyntax(finallyClause.FinallyKeyword, body);
                }
                bool unchanged = ReferenceEquals(tryBody, tryStatement.TryBody) &&
                    catches.SequenceEqual(tryStatement.CatchClauses) &&
                    ReferenceEquals(finallyClause, tryStatement.FinallyClause);
                return unchanged
                    ? tryStatement
                    : new TryStatementSyntax(tryStatement.TryKeyword, tryBody, catches, finallyClause);
            }
            case DeferStatementSyntax deferStatement:
            {
                ExpressionSyntax expression = RewriteExpression(deferStatement.Expression, depth);
                return ReferenceEquals(expression, deferStatement.Expression)
                    ? deferStatement
                    : new DeferStatementSyntax(deferStatement.DeferKeyword, expression);
            }
            case ThrowStatementSyntax throwStatement when throwStatement.Expression is not null:
            {
                ExpressionSyntax expression = RewriteExpression(throwStatement.Expression, depth);
                return ReferenceEquals(expression, throwStatement.Expression)
                    ? throwStatement
                    : new ThrowStatementSyntax(throwStatement.ThrowKeyword, expression);
            }
            case ReturnStatementSyntax returnStatement when returnStatement.Expression is not null:
            {
                ExpressionSyntax expression = RewriteExpression(returnStatement.Expression, depth);
                return ReferenceEquals(expression, returnStatement.Expression)
                    ? returnStatement
                    : new ReturnStatementSyntax(returnStatement.ReturnKeyword, expression);
            }
            case EmitStatementSyntax emitStatement:
            {
                List<ExpressionSyntax> arguments = emitStatement.Arguments
                    .Select(argument => RewriteExpression(argument, depth))
                    .ToList();
                return arguments.SequenceEqual(emitStatement.Arguments)
                    ? emitStatement
                    : new EmitStatementSyntax(
                        emitStatement.EmitKeyword,
                        emitStatement.PathSegments,
                        emitStatement.OpenParenthesisToken,
                        arguments,
                        emitStatement.CloseParenthesisToken);
            }
            case MatchStatementSyntax match:
                return new MatchStatementSyntax(match.Keyword, match.OpenParenthesis,
                    RewriteExpression(match.Subject, depth), match.CloseParenthesis, match.OpenBrace,
                    RewriteMatchArms(match.Arms, depth), match.CloseBrace);
            case ExpressionStatementSyntax expressionStatement:
            {
                ExpressionSyntax expression = RewriteExpression(expressionStatement.Expression, depth);
                return ReferenceEquals(expression, expressionStatement.Expression)
                    ? expressionStatement
                    : new ExpressionStatementSyntax(expression);
            }
            default:
                return statement;
        }
    }

    private MatchArmSyntax[] RewriteMatchArms(IReadOnlyList<MatchArmSyntax> arms, int depth) =>
        arms.Select(arm => new MatchArmSyntax(arm.Pattern, arm.Wildcard, arm.Arrow,
            arm.Value is null ? null : RewriteExpression(arm.Value, depth),
            arm.Body is null ? null : (BlockStatementSyntax)RewriteStatement(arm.Body, depth),
            arm.VariantPattern)).ToArray();

    private ExpressionSyntax RewriteExpression(ExpressionSyntax expression, int depth)
    {
        if (depth > 0)
        {
            // Inside an expansion: each visit is paid for, and expression extensions nest no deeper than statements.
            if (depth > MaxExpansionDepth && !_depthReported)
            {
                _depthReported = true;
                _diagnostics.Report(
                    "FLET1711",
                    $"Extension lowering exceeded the maximum expansion depth of {MaxExpansionDepth}.",
                    _source,
                    expression.Span);
            }
            if (depth > MaxExpansionDepth || !Spend(1, expression.Span))
                return new LiteralExpressionSyntax(new SyntaxToken(SyntaxKind.NullKeyword, expression.Span.Start, "null"));
        }
        switch (expression)
        {
            case AnonymousFunctionExpressionSyntax anonymous:
            {
                bool outer = _inAsyncFunction;
                _inAsyncFunction = anonymous.AsyncKeyword is not null ||
                    Froglet.Compilation.AsyncLowerer.ContainsAwait((SyntaxNode?)anonymous.Body ?? anonymous.ExpressionBody!);
                BlockStatementSyntax? body;
                ExpressionSyntax? value;
                try
                {
                    body = anonymous.Body is null
                        ? null : (BlockStatementSyntax)RewriteStatement(anonymous.Body, depth);
                    value = anonymous.ExpressionBody is null
                        ? null : RewriteExpression(anonymous.ExpressionBody, depth);
                }
                finally
                {
                    _inAsyncFunction = outer;
                }
                return ReferenceEquals(body, anonymous.Body) && ReferenceEquals(value, anonymous.ExpressionBody)
                    ? anonymous
                    : new AnonymousFunctionExpressionSyntax(anonymous.FunKeyword, anonymous.OpenParenthesisToken,
                        anonymous.Parameters, anonymous.CloseParenthesisToken, anonymous.ReturnTypeColonToken,
                        anonymous.ReturnType, body, anonymous.ArrowToken, value, anonymous.AsyncKeyword);
            }
            case ExtensionExpressionSyntax extension when extension.Definition.Lowering.Declarations
                .FirstOrDefault(candidate => candidate.Kind == "froglet") is { } froglet:
                return ExpandFrogletExpression(extension, froglet, depth) ?? new LiteralExpressionSyntax(
                    new SyntaxToken(SyntaxKind.NullKeyword, extension.Span.Start, "null"));
            case ExtensionExpressionSyntax extension:
            {
                FletDeclarationTemplate? template = extension.Definition.Lowering.Declarations
                    .FirstOrDefault(candidate => candidate.Kind == "expressionStatement");
                if (template?.Expression is null)
                {
                    _diagnostics.Report(
                        "FLET1708",
                        $"The lowering of expression syntax '{extension.Definition.Id}' from feature " +
                        $"'{extension.FeatureName}' must declare one 'expressionStatement' expression.",
                        _source,
                        extension.KeywordToken.Span);
                    return new LiteralExpressionSyntax(new SyntaxToken(
                        SyntaxKind.NullKeyword,
                        extension.Span.Start,
                        "null"));
                }
                FletSyntaxFactory factory = new(extension.Span.End);
                ExpressionSyntax? built = BuildExpressionForExpressionNode(template.Expression, extension,
                    factory, depth);
                return built ?? new LiteralExpressionSyntax(new SyntaxToken(
                    SyntaxKind.NullKeyword,
                    extension.Span.Start,
                    "null"));
            }
            case AssignmentExpressionSyntax assignment:
            {
                ExpressionSyntax value = RewriteExpression(assignment.Expression, depth);
                return ReferenceEquals(value, assignment.Expression)
                    ? assignment
                    : new AssignmentExpressionSyntax(assignment.IdentifierToken, assignment.OperatorToken, value);
            }
            case MemberAssignmentExpressionSyntax memberAssignment:
            {
                ExpressionSyntax value = RewriteExpression(memberAssignment.Expression, depth);
                return ReferenceEquals(value, memberAssignment.Expression)
                    ? memberAssignment
                    : new MemberAssignmentExpressionSyntax(
                        memberAssignment.Target,
                        memberAssignment.OperatorToken,
                        value);
            }
            case IndexAssignmentExpressionSyntax indexAssignment:
            {
                ExpressionSyntax value = RewriteExpression(indexAssignment.Expression, depth);
                return ReferenceEquals(value, indexAssignment.Expression)
                    ? indexAssignment
                    : new IndexAssignmentExpressionSyntax(
                        indexAssignment.Target,
                        indexAssignment.OperatorToken,
                        value);
            }
            case ResultPropagationExpressionSyntax propagation:
            {
                ExpressionSyntax operand = RewriteExpression(propagation.Expression, depth);
                return ReferenceEquals(operand, propagation.Expression)
                    ? propagation
                    : new ResultPropagationExpressionSyntax(operand, propagation.QuestionToken);
            }
            case AwaitExpressionSyntax awaitExpression:
            {
                ExpressionSyntax operand = RewriteExpression(awaitExpression.Operand, depth);
                return ReferenceEquals(operand, awaitExpression.Operand)
                    ? awaitExpression
                    : new AwaitExpressionSyntax(awaitExpression.AwaitKeyword, operand);
            }
            case UnaryExpressionSyntax unary:
            {
                ExpressionSyntax operand = RewriteExpression(unary.Operand, depth);
                return ReferenceEquals(operand, unary.Operand)
                    ? unary
                    : new UnaryExpressionSyntax(unary.OperatorToken, operand);
            }
            case BinaryExpressionSyntax binary:
            {
                ExpressionSyntax left = RewriteExpression(binary.Left, depth);
                ExpressionSyntax right = RewriteExpression(binary.Right, depth);
                return ReferenceEquals(left, binary.Left) && ReferenceEquals(right, binary.Right)
                    ? binary
                    : new BinaryExpressionSyntax(left, binary.OperatorToken, right);
            }
            case MatchExpressionSyntax match:
                return new MatchExpressionSyntax(match.Keyword, match.OpenParenthesis,
                    RewriteExpression(match.Subject, depth), match.CloseParenthesis, match.OpenBrace,
                    RewriteMatchArms(match.Arms, depth), match.CloseBrace);
            case IfExpressionSyntax conditional:
            {
                ExpressionSyntax condition = RewriteExpression(conditional.Condition, depth);
                ExpressionSyntax thenValue = RewriteExpression(conditional.ThenExpression, depth);
                ExpressionSyntax elseValue = RewriteExpression(conditional.ElseExpression, depth);
                return ReferenceEquals(condition, conditional.Condition) &&
                    ReferenceEquals(thenValue, conditional.ThenExpression) &&
                    ReferenceEquals(elseValue, conditional.ElseExpression)
                    ? conditional
                    : new IfExpressionSyntax(conditional.IfKeyword, conditional.OpenParenthesisToken, condition,
                        conditional.CloseParenthesisToken, thenValue, conditional.ElseKeyword, elseValue);
            }
            case ParenthesizedExpressionSyntax parenthesized:
            {
                ExpressionSyntax inner = RewriteExpression(parenthesized.Expression, depth);
                return ReferenceEquals(inner, parenthesized.Expression)
                    ? parenthesized
                    : new ParenthesizedExpressionSyntax(
                        parenthesized.OpenParenthesisToken,
                        inner,
                        parenthesized.CloseParenthesisToken);
            }
            case RecordWithExpressionSyntax withExpression:
            {
                ExpressionSyntax receiver = RewriteExpression(withExpression.Receiver, depth);
                NamedArgumentSyntax[] updates = withExpression.Updates.Select(update =>
                {
                    ExpressionSyntax value = RewriteExpression(update.Expression, depth);
                    return ReferenceEquals(value, update.Expression)
                        ? update
                        : new NamedArgumentSyntax(update.NameToken, update.ColonToken, value);
                }).ToArray();
                return ReferenceEquals(receiver, withExpression.Receiver) &&
                    updates.SequenceEqual(withExpression.Updates)
                    ? withExpression
                    : new RecordWithExpressionSyntax(receiver, withExpression.WithKeyword, withExpression.OpenBrace,
                        updates, withExpression.CloseBrace);
            }
            case MemberAccessExpressionSyntax memberAccess:
            {
                ExpressionSyntax receiver = RewriteExpression(memberAccess.Receiver, depth);
                return ReferenceEquals(receiver, memberAccess.Receiver)
                    ? memberAccess
                    : new MemberAccessExpressionSyntax(receiver, memberAccess.DotToken, memberAccess.NameToken);
            }
            case IndexExpressionSyntax index:
            {
                ExpressionSyntax receiver = RewriteExpression(index.Receiver, depth);
                ExpressionSyntax indexValue = RewriteExpression(index.Index, depth);
                return ReferenceEquals(receiver, index.Receiver) && ReferenceEquals(indexValue, index.Index)
                    ? index
                    : new IndexExpressionSyntax(
                        receiver,
                        index.OpenBracketToken,
                        indexValue,
                        index.CloseBracketToken);
            }
            case ChildBlockSyntax childBlock:
            {
                BlockStatementSyntax body = (BlockStatementSyntax)RewriteStatement(childBlock.Body, depth);
                return ReferenceEquals(body, childBlock.Body) ? childBlock : new ChildBlockSyntax(body);
            }
            case NamedArgumentSyntax named:
            {
                ExpressionSyntax value = RewriteExpression(named.Expression, depth);
                return ReferenceEquals(value, named.Expression)
                    ? named
                    : new NamedArgumentSyntax(named.NameToken, named.ColonToken, value);
            }
            case CallExpressionSyntax call:
            {
                ExpressionSyntax target = RewriteExpression(call.Target, depth);
                List<ExpressionSyntax> arguments = call.Arguments
                    .Select(argument => RewriteExpression(argument, depth))
                    .ToList();
                return ReferenceEquals(target, call.Target) && arguments.SequenceEqual(call.Arguments)
                    ? call
                    : new CallExpressionSyntax(
                        target,
                        call.OpenParenthesisToken,
                        arguments,
                        call.CloseParenthesisToken);
            }
            case GenericConstructionExpressionSyntax construction:
            {
                List<ExpressionSyntax> arguments = construction.Arguments
                    .Select(argument => RewriteExpression(argument, depth))
                    .ToList();
                return arguments.SequenceEqual(construction.Arguments)
                    ? construction
                    : new GenericConstructionExpressionSyntax(
                        construction.Type,
                        construction.OpenParenthesisToken,
                        arguments,
                        construction.CloseParenthesisToken);
            }
            case ListExpressionSyntax list:
            {
                List<ExpressionSyntax> elements = list.Elements
                    .Select(element => RewriteExpression(element, depth))
                    .ToList();
                return elements.SequenceEqual(list.Elements)
                    ? list
                    : new ListExpressionSyntax(list.OpenBracketToken, elements, list.CloseBracketToken);
            }
            case MapExpressionSyntax map:
            {
                List<MapEntrySyntax> entries = map.Entries
                    .Select(entry =>
                    {
                        ExpressionSyntax key = RewriteExpression(entry.Key, depth);
                        ExpressionSyntax value = RewriteExpression(entry.Value, depth);
                        return ReferenceEquals(key, entry.Key) && ReferenceEquals(value, entry.Value)
                            ? entry
                            : new MapEntrySyntax(key, entry.ColonToken, value);
                    })
                    .ToList();
                return entries.SequenceEqual(map.Entries)
                    ? map
                    : new MapExpressionSyntax(map.OpenBraceToken, entries, map.CloseBraceToken);
            }
            case ThrowExpressionSyntax throwExpression:
            {
                ExpressionSyntax inner = RewriteExpression(throwExpression.Expression, depth);
                return ReferenceEquals(inner, throwExpression.Expression)
                    ? throwExpression
                    : new ThrowExpressionSyntax(throwExpression.ThrowKeyword, inner);
            }
            case CastExpressionSyntax cast:
            {
                ExpressionSyntax inner = RewriteExpression(cast.Expression, depth);
                return ReferenceEquals(inner, cast.Expression)
                    ? cast
                    : new CastExpressionSyntax(inner, cast.AsKeyword, cast.QuestionToken, cast.Type);
            }
            default:
                return expression;
        }
    }

    private ExpressionSyntax? BuildExpressionForExpressionNode(
        FletExpressionTemplate template,
        ExtensionExpressionSyntax node,
        FletSyntaxFactory factory,
        int depth)
    {
        // Reuses the declaration-template expression builder through a lightweight adapter node.
        ExtensionDeclarationSyntax adapter = new(
            node.Definition,
            node.FeatureName,
            node.KeywordToken,
            node.Captures,
            node.Span);
        return BuildExpression(template, adapter, factory, depth);
    }

    private void RecordMetadata(
        IReadOnlyDictionary<string, string>? metadata,
        ExtensionDeclarationSyntax node,
        string targetName)
    {
        if (metadata is null)
            return;
        _metadata.Add(new FletExtensionMetadataRecord(
            node.FeatureName,
            metadata.TryGetValue("kind", out string? kind) ? kind : node.Definition.Id,
            targetName,
            metadata,
            node.Span));
    }

    private static bool ContainsExtensionNodes(StatementSyntax statement) => statement switch
    {
        ExtensionDeclarationSyntax or AnnotationStatementSyntax => true,
        ExportDeclarationSyntax export => ContainsExtensionNodes(export.Declaration),
        BlockStatementSyntax block => block.Statements.Any(ContainsExtensionNodes),
        ClassDeclarationSyntax classDeclaration => classDeclaration.Members.Any(ContainsExtensionNodes),
        FunctionDeclarationSyntax { Body: { } body } => ContainsExtensionNodes(body),
        ConstructorDeclarationSyntax constructor => ContainsExtensionNodes(constructor.Body),
        EventDeclarationSyntax eventDeclaration => ContainsExtensionNodes(eventDeclaration.Body),
        IfStatementSyntax ifStatement => ContainsExtensionNodes(ifStatement.ThenStatement) ||
            (ifStatement.ElseStatement is not null && ContainsExtensionNodes(ifStatement.ElseStatement)),
        WhileStatementSyntax whileStatement => ContainsExtensionNodes(whileStatement.Body),
        ForStatementSyntax forStatement => ContainsExtensionNodes(forStatement.Body),
        UsingStatementSyntax usingStatement => ContainsExtensionNodes(usingStatement.Body),
        TryStatementSyntax tryStatement => ContainsExtensionNodes(tryStatement.TryBody) ||
            tryStatement.CatchClauses.Any(clause => ContainsExtensionNodes(clause.Body)) ||
            (tryStatement.FinallyClause is not null && ContainsExtensionNodes(tryStatement.FinallyClause.Body)),
        _ => false
    };
}

