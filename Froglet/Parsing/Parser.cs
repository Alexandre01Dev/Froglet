using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Lexing;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    private readonly SourceText _source;
    private readonly SyntaxToken[] _tokens;
    private readonly FletActiveSyntaxSet _extensions;
    private int _position;

    public Parser(SourceText source, FletActiveSyntaxSet? extensions = null)
    {
        _source = source;
        _extensions = extensions ?? FletActiveSyntaxSet.Empty;
        Lexer lexer = new(source);
        _tokens = lexer.LexAll()
            .Where(token => token.Kind != SyntaxKind.BadToken)
            .ToArray();
        Diagnostics.AddRange(lexer.Diagnostics);
        InitializeStates();
    }

    private Parser(SourceText source, IReadOnlyList<SyntaxToken> tokens, FletActiveSyntaxSet extensions)
    {
        _source = source;
        _extensions = extensions;
        _tokens = tokens
            .Where(token => token.Kind != SyntaxKind.BadToken)
            .ToArray();
    }

    public DiagnosticBag Diagnostics { get; } = new();

    private SyntaxToken Current => Peek(0);

    private SyntaxToken Peek(int offset)
    {
        int index = _position + offset;
        return index >= _tokens.Length ? _tokens[^1] : _tokens[index];
    }

    public CompilationUnitSyntax ParseCompilationUnit()
    {
        List<StatementSyntax> statements = [];
        SkipSeparators();
        SyntaxToken? strictDirective = TryParseStrictHeader();
        List<FileSelectionHeader> selectionHeaders = ParseSelectionHeaders();

        while (Current.Kind != SyntaxKind.EndOfFileToken)
        {
            int start = Current.Position;
            _computeModifierAt = start;
            StatementSyntax statement = IsInteropDirectiveStart() ? ParseInteropDirective() : ParseStatement();
            if (_pendingComputeAnnotation is { } compute)
            {
                // compute fun f(...): the annotation @compute, placed before the function it marks.
                statements.Add(compute);
                _pendingComputeAnnotation = null;
            }
            RefuseAnnotatedExternBlock(statements, statement);
            AddModuleStatement(statements, statement);
            if (_pendingStoreMarker is { } storeMarker)
            {
                // store var x: T = v: the marker __store__x = "T" after it, which reload reads (Docs/froglet/store.md).
                statements.Add(storeMarker);
                _pendingStoreMarker = null;
            }

            if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            {
                SkipSeparators();
            }
            else if (statement is AnnotationStatementSyntax { QualifiedName: "platform" or "target" } &&
                     Current.Kind == SyntaxKind.AtToken)
            {
                // @target(native) @platform(android): both selection annotations on one line (FROGLET_SPEC.md §15.4.16).
            }
            else if (Current.Kind != SyntaxKind.EndOfFileToken)
            {
                Diagnostics.Report("FLET1101", "Expected ';' or a line break between statements.",
                    _source, Current.Span);

                if (Current.Position == start)
                    NextToken();
            }
        }

        ReportUnwrappedStateAssignments();
        return new CompilationUnitSyntax(statements, MatchToken(SyntaxKind.EndOfFileToken), strictDirective, selectionHeaders);
    }

    private StatementSyntax ParseStatement()
    {
        if (Current.Kind == SyntaxKind.ImportKeyword && Peek(1).Kind == SyntaxKind.IdentifierToken &&
            Peek(2).Kind == SyntaxKind.StringToken)
            return ParseForeignImport();

        if (Current.Kind == SyntaxKind.ImportKeyword)
            return ParseImportDeclaration();

        if (Current.Kind == SyntaxKind.IncludeKeyword)
            return ParseIncludeDeclaration();

        if (Current.Kind == SyntaxKind.UseKeyword)
            return ParseUseDeclaration();

        if (Current.Kind == SyntaxKind.ExcludeKeyword)
            return ParseExcludeDeclaration();

        if (Current.Kind == SyntaxKind.ExportKeyword || IsInternalDeclarationStart())
            return ParseExportDeclaration();

        if (IsExternBlockStart())
            return ParseExternBlock();

        if (IsExternDeclarationStart())
            return ParseExternFunctionDeclaration();

        if (Current.Kind == SyntaxKind.AbstractKeyword &&
            Peek(1).Kind is SyntaxKind.ClassKeyword or SyntaxKind.StructKeyword)
            return ParseClassDeclaration();

        if (Current.Kind == SyntaxKind.ClassKeyword)
            return ParseClassDeclaration();

        if (Current.Kind == SyntaxKind.StructKeyword)
            return ParseClassDeclaration();

        if (Current.Kind == SyntaxKind.InterfaceKeyword)
            return ParseInterfaceDeclaration();

        if (Current.Kind == SyntaxKind.EnumKeyword)
            return ParseEnumDeclaration();

        if (IsRecordDeclarationStart())
            return ParseRecordDeclaration();

        if (IsNewtypeDeclarationStart())
            return ParseNewtypeDeclaration();

        if (Current.Kind == SyntaxKind.InitKeyword)
        {
            return ParseConstructorDeclaration();
        }

        if (Current.Kind is SyntaxKind.VarKeyword or SyntaxKind.ConstKeyword or SyntaxKind.RefKeyword)
            return ParseVariableDeclaration();

        if (Current.Kind == SyntaxKind.AtToken)
            return ParseAnnotationStatement();

        if (IsStoreVariableStart())
            return ParseStoreVariable();

        if (IsComputeFunctionStart())
        {
            SyntaxToken compute = NextToken();
            _pendingComputeAnnotation = new AnnotationStatementSyntax(
                new SyntaxToken(SyntaxKind.AtToken, compute.Position, string.Empty), [compute], null, [], null);
            return ParseStatement();
        }

        if (TryParseExtensionStatement(memberContext: false, out StatementSyntax? extensionStatement))
            return extensionStatement!;

        if (IsTypeFirstVariableDeclarationStart())
            return ParseVariableDeclaration();

        if (Current.Kind == SyntaxKind.OpenBraceToken)
            return ParseBlockStatement();

        if (IsWhenPlatformStart())
            return ParseWhenPlatformStatement();

        if (IsMatchStart())
            return ParseMatchStatement();

        if (Current.Kind == SyntaxKind.IfKeyword && IsIfStatementStart())
            return ParseIfStatement();

        if (Current.Kind == SyntaxKind.WhileKeyword)
            return ParseWhileStatement();

        if (Current.Kind == SyntaxKind.ForKeyword)
            return ParseForStatement();

        if (Current.Kind == SyntaxKind.BreakKeyword)
            return ParseBreakStatement();

        if (Current.Kind == SyntaxKind.ContinueKeyword)
            return ParseContinueStatement();

        if (Current.Kind == SyntaxKind.DeferKeyword)
            return ParseDeferStatement();

        if (Current.Kind == SyntaxKind.UsingKeyword)
            return ParseUsingStatement();

        if (Current.Kind == SyntaxKind.TryKeyword)
            return ParseTryStatement();

        if (Current.Kind == SyntaxKind.ThrowKeyword)
            return ParseThrowStatement();

        if (IsFunctionDeclarationStart())
            return ParseFunctionDeclaration();

        if (Current.Kind == SyntaxKind.ReturnKeyword)
            return ParseReturnStatement();

        if (Current.Kind == SyntaxKind.OnKeyword)
            return ParseEventDeclaration();

        if (Current.Kind == SyntaxKind.EventKeyword)
            return ParseEventContractDeclaration();

        if (Current.Kind == SyntaxKind.EmitKeyword)
            return ParseEmitStatement();

        return WrapStateAssignment(new ExpressionStatementSyntax(ParseExpression()));
    }

    private ImportDeclarationSyntax ParseImportDeclaration()
    {
        ImportDeclarationSyntax import = ParseImportPath();
        if (TryParseWithSyntax(out SyntaxToken? withKeyword, out SyntaxToken? syntaxKeyword))
        {
            import.WithKeyword = withKeyword;
            import.SyntaxKeyword = syntaxKeyword;
        }
        return import;
    }

    /// <summary>
    /// A trailing <c>with syntax</c> on an import or an include, on the same line: <c>with</c> and <c>syntax</c> stay
    /// ordinary names everywhere else.
    /// </summary>
    private bool TryParseWithSyntax(out SyntaxToken? withKeyword, out SyntaxToken? syntaxKeyword)
    {
        withKeyword = syntaxKeyword = null;
        if (Current.Kind != SyntaxKind.IdentifierToken || Current.Text != "with" ||
            Peek(1).Kind != SyntaxKind.IdentifierToken || Peek(1).Text != "syntax")
            return false;
        withKeyword = NextToken();
        syntaxKeyword = NextToken();
        return true;
    }

    private ImportDeclarationSyntax ParseImportPath()
    {
        SyntaxToken importKeyword = MatchToken(SyntaxKind.ImportKeyword);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            dotTokens.Add(NextToken());
            if (Current.Kind == SyntaxKind.StarToken)
            {
                SyntaxToken starToken = NextToken();
                return new ImportDeclarationSyntax(
                    importKeyword,
                    pathSegments,
                    dotTokens,
                    starToken: starToken);
            }
            if (Current.Kind == SyntaxKind.OpenBraceToken)
                return ParseGroupedImport(importKeyword, pathSegments, dotTokens);

            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        return new ImportDeclarationSyntax(importKeyword, pathSegments, dotTokens);
    }

    private IncludeDeclarationSyntax ParseIncludeDeclaration()
    {
        SyntaxToken includeKeyword = MatchToken(SyntaxKind.IncludeKeyword);
        if (Current.Kind == SyntaxKind.StringToken)
            return ParsePathIncludeDeclaration(includeKeyword);

        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            dotTokens.Add(NextToken());
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        SyntaxToken? asKeyword = null;
        SyntaxToken? alias = null;
        if (Current.Kind == SyntaxKind.AsKeyword)
        {
            asKeyword = NextToken();
            alias = MatchToken(SyntaxKind.IdentifierToken);
        }

        IncludeDeclarationSyntax include = new(includeKeyword, pathSegments, dotTokens, asKeyword, alias);
        if (TryParseWithSyntax(out SyntaxToken? withKeyword, out SyntaxToken? syntaxKeyword))
        {
            include.WithKeyword = withKeyword;
            include.SyntaxKeyword = syntaxKeyword;
        }
        return include;
    }

    private UseDeclarationSyntax ParseUseDeclaration()
    {
        SyntaxToken useKeyword = MatchToken(SyntaxKind.UseKeyword);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            dotTokens.Add(NextToken());
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        return new UseDeclarationSyntax(useKeyword, pathSegments, dotTokens);
    }

    private ExcludeDeclarationSyntax ParseExcludeDeclaration()
    {
        SyntaxToken excludeKeyword = MatchToken(SyntaxKind.ExcludeKeyword);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            dotTokens.Add(NextToken());
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        return new ExcludeDeclarationSyntax(excludeKeyword, pathSegments, dotTokens);
    }

    private ImportDeclarationSyntax ParseGroupedImport(
        SyntaxToken importKeyword,
        IReadOnlyList<SyntaxToken> pathSegments,
        IReadOnlyList<SyntaxToken> dotTokens)
    {
        SyntaxToken openBraceToken = MatchToken(SyntaxKind.OpenBraceToken);
        List<SyntaxToken> importedNames = [];
        List<SyntaxToken> commaTokens = [];
        // Like a list literal: a line break may follow '{', each name and each ',', so a long list takes one name per line.
        SkipLineBreaks();
        if (Current.Kind == SyntaxKind.CloseBraceToken)
        {
            Diagnostics.Report(
                "FLET1105",
                "A grouped import must contain at least one symbol.",
                _source,
                Current.Span);
        }
        else
        {
            while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
            {
                importedNames.Add(MatchToken(SyntaxKind.IdentifierToken));
                SkipLineBreaks();
                if (Current.Kind != SyntaxKind.CommaToken)
                    break;
                commaTokens.Add(NextToken());
                SkipLineBreaks();
            }
        }

        SyntaxToken closeBraceToken = MatchToken(SyntaxKind.CloseBraceToken);
        return new ImportDeclarationSyntax(
            importKeyword,
            pathSegments,
            dotTokens,
            openBraceToken,
            importedNames,
            commaTokens,
            closeBraceToken);
    }

    /// <summary>
    /// <c>compute</c> is a contextual word, as <c>async</c> is: before <c>fun</c> at the top of a module
    /// (<c>compute fun f</c>, <c>export compute fun f</c>) it marks the function as <c>@compute</c> does
    /// (Docs/froglet/compute.md); anywhere else it is an ordinary name. The parser turns it into that annotation,
    /// so nothing after it (the bytecode included) sees a difference between the two spellings.
    /// </summary>
    private bool IsComputeFunctionStart() =>
        Current.Position == _computeModifierAt && Current.Kind == SyntaxKind.IdentifierToken &&
        Current.Text == ComputeWord && Peek(1).Kind == SyntaxKind.FunKeyword;

    private const string ComputeWord = "compute";

    /// <summary>
    /// <c>store</c> is contextual too: before <c>var</c> at the top of a module (<c>store var score: Int = 0</c>,
    /// <c>export store var …</c>) it makes the variable a store field, the state a reload carries over
    /// (Docs/froglet/store.md); anywhere else it is an ordinary name.
    /// </summary>
    private bool IsStoreVariableStart() =>
        Current.Position == _computeModifierAt && Current.Kind == SyntaxKind.IdentifierToken &&
        Current.Text == StoreWord && Peek(1).Kind == SyntaxKind.VarKeyword;

    private const string StoreWord = "store";

    /// <summary>The name of the variable that marks the global <paramref name="field"/> as a store field.</summary>
    public const string StoreMarkerPrefix = "__store__";

    /// <summary>
    /// <c>store var name: Type = value</c>: the variable as written, and the marker <c>var __store__name = "Type"</c>
    /// the module's statement loop adds after it. The marker is an ordinary global, so every backend keeps it and a
    /// reload finds each field's name and declared type in the bytecode, stripped of its debug section or not.
    /// </summary>
    private StatementSyntax ParseStoreVariable()
    {
        SyntaxToken store = NextToken();
        VariableDeclarationSyntax declaration = ParseVariableDeclaration();
        if (declaration.Type is null || declaration.Initializer is null)
        {
            Diagnostics.Report("FLET1945",
                $"A store field is written with its type and its first value: store var {declaration.Identifier.Text}: Type = value.",
                _source, TextSpan.FromBounds(store.Position, declaration.Identifier.Span.End));
            return declaration;
        }
        string typeText = _source.GetText(declaration.Type.Span).Replace(" ", "").Replace("\t", "");
        int at = declaration.Identifier.Position;
        _pendingStoreMarker = new VariableDeclarationSyntax(
            new SyntaxToken(SyntaxKind.VarKeyword, at, string.Empty),
            new SyntaxToken(SyntaxKind.IdentifierToken, at, StoreMarkerPrefix + declaration.Identifier.Text),
            null,
            null,
            new SyntaxToken(SyntaxKind.EqualsToken, at, string.Empty),
            new LiteralExpressionSyntax(new SyntaxToken(SyntaxKind.StringToken, at, string.Empty, typeText)));
        return declaration;
    }

    /// <summary>The marker of the <c>store var</c> just read, which the module's statement loop adds after it.</summary>
    private VariableDeclarationSyntax? _pendingStoreMarker;

    /// <summary>Where a module-level statement (or the declaration after its <c>export</c>) starts: the one place <c>compute</c> is a modifier.</summary>
    private int _computeModifierAt = -1;

    /// <summary>The <c>@compute</c> a <c>compute fun</c> stands for, which the module's statement loop adds before the function.</summary>
    private AnnotationStatementSyntax? _pendingComputeAnnotation;

    /// <summary>
    /// <c>internal</c> where a module-level statement starts, before a declaration: a contextual word, so a variable
    /// named <c>internal</c> keeps working everywhere else.
    /// </summary>
    private bool IsInternalDeclarationStart() =>
        Current.Position == _computeModifierAt && Current.Kind == SyntaxKind.IdentifierToken &&
        Current.Text == ExportDeclarationSyntax.InternalWord &&
        (Peek(1).Kind is SyntaxKind.FunKeyword or SyntaxKind.ClassKeyword or SyntaxKind.StructKeyword or
             SyntaxKind.AbstractKeyword or SyntaxKind.InterfaceKeyword or SyntaxKind.EnumKeyword or SyntaxKind.ConstKeyword ||
         Peek(1).Kind == SyntaxKind.IdentifierToken && Peek(1).Text is "record" or "type" or "async" or ComputeWord);

    private ExportDeclarationSyntax ParseExportDeclaration()
    {
        SyntaxToken exportKeyword = Current.Kind == SyntaxKind.ExportKeyword
            ? MatchToken(SyntaxKind.ExportKeyword)
            : NextToken();
        if (exportKeyword.Position == _computeModifierAt)
            _computeModifierAt = Current.Position;
        StatementSyntax declaration = ParseStatement();
        return new ExportDeclarationSyntax(exportKeyword, declaration);
    }

    private ClassDeclarationSyntax ParseClassDeclaration()
    {
        SyntaxToken? abstractKeyword = Current.Kind == SyntaxKind.AbstractKeyword ? NextToken() : null;
        SyntaxToken classKeyword = Current.Kind is SyntaxKind.ClassKeyword or SyntaxKind.StructKeyword
            ? NextToken()
            : MatchToken(SyntaxKind.ClassKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken? extendsKeyword = null;
        TypeReferenceSyntax? baseType = null;
        SyntaxToken? interfaceColonToken = null;
        List<TypeReferenceSyntax> interfaceTypes = [];
        List<SyntaxToken> interfaceCommaTokens = [];
        if (Current.Kind == SyntaxKind.ExtendsKeyword)
        {
            extendsKeyword = NextToken();
            baseType = ParseTypeReference();
        }
        if (Current.Kind == SyntaxKind.ColonToken)
        {
            interfaceColonToken = NextToken();
            while (Current.Kind is not SyntaxKind.OpenBraceToken and not SyntaxKind.EndOfFileToken)
            {
                interfaceTypes.Add(ParseTypeReference());
                if (Current.Kind != SyntaxKind.CommaToken)
                    break;
                interfaceCommaTokens.Add(NextToken());
            }
        }
        SyntaxToken openBraceToken = MatchToken(SyntaxKind.OpenBraceToken);
        List<StatementSyntax> members = ParseClassBodyMembers();
        SyntaxToken closeBraceToken = MatchToken(SyntaxKind.CloseBraceToken);
        return new ClassDeclarationSyntax(
            abstractKeyword,
            classKeyword,
            identifier,
            extendsKeyword,
            baseType,
            interfaceColonToken,
            interfaceTypes,
            interfaceCommaTokens,
            openBraceToken,
            members,
            closeBraceToken);
    }

    private List<StatementSyntax> ParseClassBodyMembers()
    {
        List<StatementSyntax> members = [];
        SkipSeparators();

        while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
        {
            members.Add(ParseClassMember());

            if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
                SkipSeparators();
            else if (Current.Kind != SyntaxKind.CloseBraceToken)
                Diagnostics.Report("FLET1101", "Expected ';' or a line break between class members.",
                    _source, Current.Span);
        }

        return members;
    }

    private StatementSyntax ParseClassMember()
    {
        if (IsFunctionDeclarationStart())
            return ParseFunctionDeclaration();

        if (Current.Kind == SyntaxKind.AtToken)
            return ParseAnnotationStatement();

        if (TryParseExtensionStatement(memberContext: true, out StatementSyntax? extensionMember))
            return extensionMember!;

        if (Current.Kind is SyntaxKind.VarKeyword or SyntaxKind.ConstKeyword or
            SyntaxKind.PrivateKeyword or SyntaxKind.ReadonlyKeyword or SyntaxKind.StaticKeyword ||
            IsTypeFirstVariableDeclarationStart())
        {
            return ParseClassFieldDeclaration();
        }

        if (Current.Kind == SyntaxKind.InitKeyword)
            return ParseConstructorDeclaration();

        Diagnostics.Report(
            "FLET1106",
            "A class body can contain only fields, a constructor, and methods.",
            _source,
            Current.Span);
        return ParseStatement();
    }

    private bool IsRecordDeclarationStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "record" &&
        Peek(1).Kind == SyntaxKind.IdentifierToken &&
        Peek(2 + GetTypeParameterListTokenLength(2)).Kind == SyntaxKind.OpenBraceToken;

    private RecordDeclarationSyntax ParseRecordDeclaration()
    {
        SyntaxToken sourceKeyword = NextToken();
        SyntaxToken keyword = new(
            SyntaxKind.RecordKeyword, sourceKeyword.Position, sourceKeyword.Text, sourceKeyword.Value);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        TypeParameterListSyntax? typeParameters = ParseOptionalTypeParameterList();
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<RecordFieldSyntax> fields = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            // A keyword cannot name a field. Saying so and stepping over it keeps the loop moving: matching an
            // identifier, a colon and a type all failed without consuming anything, so `record R { on: Int }`
            // used to spin forever on the same token.
            if (Current.Kind != SyntaxKind.IdentifierToken &&
                Current.Kind.ToString().EndsWith("Keyword", StringComparison.Ordinal))
            {
                Diagnostics.Report("FLET1101", $"'{Current.Text}' is a keyword and cannot name a record field.",
                    _source, Current.Span);
                NextToken();
                SkipToRecordFieldEnd();
                continue;
            }

            int start = _position;
            SyntaxToken name = MatchToken(SyntaxKind.IdentifierToken);
            SyntaxToken colon = MatchToken(SyntaxKind.ColonToken);
            TypeReferenceSyntax type = ParseTypeReference();
            if (_position == start)
            {
                // Nothing here could start a field: report it once and skip it, rather than loop.
                Diagnostics.Report("FLET1101", $"Expected a record field, found {Current.Kind}.", _source, Current.Span);
                NextToken();
                SkipToRecordFieldEnd();
                continue;
            }
            fields.Add(new RecordFieldSyntax(name, colon, type));
            if (Current.Kind == SyntaxKind.CommaToken)
                NextToken();
            else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                         SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                Diagnostics.Report("FLET1101", "Expected a comma or line break between record fields.",
                    _source, Current.Span);
            SkipSeparators();
        }
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new RecordDeclarationSyntax(keyword, identifier, openBrace, fields, closeBrace, typeParameters);
    }

    /// <summary>Skips what is left of a malformed record field, up to the next separator or the closing brace.</summary>
    private void SkipToRecordFieldEnd()
    {
        while (Current.Kind is not (SyntaxKind.CommaToken or SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
               SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
            NextToken();
        if (Current.Kind == SyntaxKind.CommaToken)
            NextToken();
    }

    private EnumDeclarationSyntax ParseEnumDeclaration()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.EnumKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        TypeParameterListSyntax? typeParameters = ParseOptionalTypeParameterList();
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<EnumVariantSyntax> variants = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            int start = _position;
            SyntaxToken name = MatchNameToken();
            List<TypeReferenceSyntax> payload = [];
            if (Current.Kind == SyntaxKind.OpenParenthesisToken)
            {
                NextToken();
                SkipLineBreaks();
                while (Current.Kind is not (SyntaxKind.CloseParenthesisToken or SyntaxKind.EndOfFileToken))
                {
                    payload.Add(ParseTypeReference());
                    SkipLineBreaks();
                    if (Current.Kind != SyntaxKind.CommaToken)
                        break;
                    NextToken();
                    SkipLineBreaks();
                }
                MatchToken(SyntaxKind.CloseParenthesisToken);
            }
            int end = payload.Count == 0 ? name.Span.End : Current.Span.Start;
            variants.Add(new EnumVariantSyntax(name, payload, TextSpan.FromBounds(name.Span.Start, end)));
            if (Current.Kind == SyntaxKind.CommaToken)
                NextToken();
            else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                         SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                Diagnostics.Report("FLET1101", "Expected a comma, ';', or a line break between enum variants.",
                    _source, Current.Span);
            SkipSeparators();

            // A token that can start nothing here — a keyword where a variant's name belongs — is stepped
            // over once it has been reported, so the loop always moves: it used to spin on it forever.
            if (_position == start)
            {
                Diagnostics.Report("FLET1101", $"Expected an enum variant, found '{Current.Text}'.", _source, Current.Span);
                NextToken();
            }
        }
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new EnumDeclarationSyntax(keyword, identifier, openBrace, variants, closeBrace, typeParameters);
    }

    private InterfaceDeclarationSyntax ParseInterfaceDeclaration()
    {
        SyntaxToken interfaceKeyword = MatchToken(SyntaxKind.InterfaceKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken? interfaceColonToken = null;
        List<TypeReferenceSyntax> baseInterfaces = [];
        List<SyntaxToken> interfaceCommaTokens = [];
        if (Current.Kind == SyntaxKind.ColonToken)
        {
            interfaceColonToken = NextToken();
            while (Current.Kind is not SyntaxKind.OpenBraceToken and not SyntaxKind.EndOfFileToken)
            {
                baseInterfaces.Add(ParseTypeReference());
                if (Current.Kind != SyntaxKind.CommaToken)
                    break;
                interfaceCommaTokens.Add(NextToken());
            }
        }

        SyntaxToken openBraceToken = MatchToken(SyntaxKind.OpenBraceToken);
        List<StatementSyntax> members = [];
        SkipSeparators();

        while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
        {
            if (IsFunctionDeclarationStart())
            {
                members.Add(ParseFunctionDeclaration());
            }
            else
            {
                Diagnostics.Report(
                    "FLET1106",
                    "An interface body can contain only methods.",
                    _source,
                    Current.Span);
                members.Add(ParseStatement());
            }

            if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
                SkipSeparators();
            else if (Current.Kind != SyntaxKind.CloseBraceToken)
                Diagnostics.Report("FLET1101", "Expected ';' or a line break between interface members.",
                    _source, Current.Span);
        }

        SyntaxToken closeBraceToken = MatchToken(SyntaxKind.CloseBraceToken);
        return new InterfaceDeclarationSyntax(
            interfaceKeyword,
            identifier,
            interfaceColonToken,
            baseInterfaces,
            interfaceCommaTokens,
            openBraceToken,
            members,
            closeBraceToken);
    }

    private BlockStatementSyntax ParseBlockStatement()
    {
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<StatementSyntax> statements = [];
        SkipSeparators();
        EnterStateScope();

        while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
        {
            int start = Current.Position;
            statements.Add(ParseStatement());

            if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            {
                SkipSeparators();
            }
            else if (Current.Kind != SyntaxKind.CloseBraceToken)
            {
                Diagnostics.Report("FLET1101", "Expected ';' or a line break between statements.",
                    _source, Current.Span);

                if (Current.Position == start)
                    NextToken();
            }
        }

        LeaveStateScope();
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new BlockStatementSyntax(openBrace, statements, closeBrace);
    }

    private IfStatementSyntax ParseIfStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.IfKeyword);
        MatchToken(SyntaxKind.OpenParenthesisToken);
        ExpressionSyntax condition = ParseHeaderExpression();
        MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipSeparators();
        BlockStatementSyntax thenStatement = ParseRequiredBlock("if");

        SyntaxToken? elseKeyword = null;
        StatementSyntax? elseStatement = null;
        if (IsElseAfterSeparators())
        {
            SkipSeparators();
            elseKeyword = MatchToken(SyntaxKind.ElseKeyword);
            SkipSeparators();
            elseStatement = Current.Kind == SyntaxKind.IfKeyword
                ? ParseIfStatement()
                : ParseRequiredBlock("else");
        }

        return new IfStatementSyntax(keyword, condition, thenStatement, elseKeyword, elseStatement);
    }

    private WhileStatementSyntax ParseWhileStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.WhileKeyword);
        MatchToken(SyntaxKind.OpenParenthesisToken);
        ExpressionSyntax condition = ParseHeaderExpression();
        MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipSeparators();
        BlockStatementSyntax body = ParseRequiredBlock("while");
        return new WhileStatementSyntax(keyword, condition, body);
    }

    private ForStatementSyntax ParseForStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.ForKeyword);
        SyntaxToken? awaitKeyword = IsForAwaitStart() ? NextToken() : null;
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        // for (a, b, … in source): any count of names is parsed; which counts a source accepts is checked below and
        // by the compiler (two over a map: its key and its value).
        List<SyntaxToken> commaTokens = [];
        List<SyntaxToken> additionalIdentifiers = [];
        while (Current.Kind == SyntaxKind.CommaToken)
        {
            commaTokens.Add(NextToken());
            additionalIdentifiers.Add(MatchToken(SyntaxKind.IdentifierToken));
        }
        SyntaxToken inKeyword = MatchToken(SyntaxKind.InKeyword);
        ExpressionSyntax collection = ParseHeaderExpression();
        if (Current.Kind == SyntaxKind.DotDotToken)
        {
            SyntaxToken dotDotToken = NextToken();
            ExpressionSyntax end = ParseHeaderExpression();
            SyntaxToken? stepToken = null;
            ExpressionSyntax? step = null;
            if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "step")
            {
                stepToken = NextToken();
                step = ParseHeaderExpression();
            }
            collection = new RangeExpressionSyntax(collection, dotDotToken, end, stepToken, step);
        }
        if (additionalIdentifiers.Count > 0)
            ValidateSeveralNames(awaitKeyword, identifier, additionalIdentifiers, collection);
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipSeparators();
        BlockStatementSyntax body = ParseRequiredBlock("for");
        return new ForStatementSyntax(
            keyword,
            openParenthesis,
            identifier,
            inKeyword,
            collection,
            closeParenthesis,
            body,
            awaitKeyword,
            commaTokens,
            additionalIdentifiers);
    }

    // FLET1473, where the tree alone shows it: several names over a range or a `for await` source, which yield one
    // item per step; more than two names, which no source supports yet; the same name for the key and the value.
    // Two names over a List or a Set are the compiler's.
    private void ValidateSeveralNames(
        SyntaxToken? awaitKeyword,
        SyntaxToken identifier,
        List<SyntaxToken> additionalIdentifiers,
        ExpressionSyntax collection)
    {
        SyntaxToken valueIdentifier = additionalIdentifiers[0];
        if (awaitKeyword is not null)
        {
            Diagnostics.Report("FLET1473",
                "'for await' yields one item per step, so it names one variable: for await (item in source).",
                _source, awaitKeyword.Span);
        }
        else if (collection is RangeExpressionSyntax)
        {
            Diagnostics.Report("FLET1473",
                "A range yields one Int per step, so its for-in names one variable: for (i in start..end).",
                _source, collection.Span);
        }
        else if (additionalIdentifiers.Count > 1)
        {
            Diagnostics.Report("FLET1473",
                $"This for-in names {additionalIdentifiers.Count + 1} variables. A for-in names one variable, or two " +
                "over a Map, SortedMap or PersistentMap: for (key, value in map).",
                _source, TextSpan.FromBounds(identifier.Span.Start, additionalIdentifiers[^1].Span.End));
        }
        else if (valueIdentifier.Text.Length > 0 && valueIdentifier.Text == identifier.Text)
        {
            Diagnostics.Report("FLET1473",
                $"The key and the value of a for-in need two names; '{identifier.Text}' names both.",
                _source, valueIdentifier.Span);
        }
    }

    private BreakStatementSyntax ParseBreakStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.BreakKeyword);
        return new BreakStatementSyntax(keyword);
    }

    private ContinueStatementSyntax ParseContinueStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.ContinueKeyword);
        return new ContinueStatementSyntax(keyword);
    }

    private DeferStatementSyntax ParseDeferStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.DeferKeyword);
        if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
            SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken)
        {
            Diagnostics.Report("FLET1106", "Expected a cleanup expression after 'defer'.", _source, keyword.Span);
            SyntaxToken nullToken = new(SyntaxKind.NullKeyword, keyword.Span.End, "null");
            return new DeferStatementSyntax(keyword, new LiteralExpressionSyntax(nullToken));
        }

        return new DeferStatementSyntax(keyword, ParseExpression());
    }

    private UsingStatementSyntax ParseUsingStatement()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.UsingKeyword);
        if (Current.Kind != SyntaxKind.OpenParenthesisToken)
        {
            VariableDeclarationSyntax single = ParseResource();
            SkipSeparators();
            return new UsingStatementSyntax(keyword, single, ParseRequiredBlock("using"));
        }

        NextToken();
        SkipLineBreaks();
        List<VariableDeclarationSyntax> resources = [ParseResource()];
        SkipLineBreaks();
        while (Current.Kind == SyntaxKind.SemicolonToken)
        {
            NextToken();
            SkipLineBreaks();
            if (Current.Kind == SyntaxKind.CloseParenthesisToken)
                break;
            resources.Add(ParseResource());
            SkipLineBreaks();
        }
        MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipSeparators();
        BlockStatementSyntax body = ParseRequiredBlock("using");
        // Each acquisition is inside the preceding resource's cleanup scope.
        for (int i = resources.Count - 1; i > 0; i--)
        {
            int start = resources[i].Span.Start;
            SyntaxToken inner = new(SyntaxKind.UsingKeyword, start, string.Empty);
            SyntaxToken open = new(SyntaxKind.OpenBraceToken, start, string.Empty);
            SyntaxToken close = new(SyntaxKind.CloseBraceToken, body.Span.End, string.Empty);
            body = new BlockStatementSyntax(open, [new UsingStatementSyntax(inner, resources[i], body)], close);
        }
        return new UsingStatementSyntax(keyword, resources[0], body);
    }

    private VariableDeclarationSyntax ParseResource()
    {
        VariableDeclarationSyntax declaration = ParseHeaderVariableDeclaration();
        if (!declaration.HasInitializer)
        {
            Diagnostics.Report(
                "FLET1107",
                "A using declaration requires an initialized resource.",
                _source,
                declaration.Span);
        }

        return declaration;
    }

    private TryStatementSyntax ParseTryStatement()
    {
        SyntaxToken tryKeyword = MatchToken(SyntaxKind.TryKeyword);
        SkipSeparators();
        BlockStatementSyntax tryBody = ParseRequiredBlock("try");
        List<CatchClauseSyntax> catchClauses = [];
        FinallyClauseSyntax? finallyClause = null;

        if (IsAfterSeparators(SyntaxKind.CatchKeyword, SyntaxKind.FinallyKeyword))
            SkipSeparators();
        while (Current.Kind == SyntaxKind.CatchKeyword)
        {
            SyntaxToken catchKeyword = NextToken();
            SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
            ParameterSyntax errorParameter = ParseParameter();
            SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
            SkipSeparators();
            BlockStatementSyntax catchBody = ParseRequiredBlock("catch");
            catchClauses.Add(new CatchClauseSyntax(
                catchKeyword,
                openParenthesis,
                errorParameter,
                closeParenthesis,
                catchBody));
            if (IsAfterSeparators(SyntaxKind.CatchKeyword, SyntaxKind.FinallyKeyword))
                SkipSeparators();
        }

        if (Current.Kind == SyntaxKind.FinallyKeyword)
        {
            SyntaxToken finallyKeyword = NextToken();
            SkipSeparators();
            finallyClause = new FinallyClauseSyntax(finallyKeyword, ParseRequiredBlock("finally"));
        }

        if (catchClauses.Count == 0 && finallyClause is null)
        {
            Diagnostics.Report(
                "FLET1108",
                "A try statement requires at least one catch or a finally block.",
                _source,
                tryBody.CloseBraceToken.Span);
            SyntaxToken catchKeyword = new(SyntaxKind.CatchKeyword, tryBody.Span.End, string.Empty);
            SyntaxToken openParenthesis = new(SyntaxKind.OpenParenthesisToken, tryBody.Span.End, string.Empty);
            SyntaxToken identifier = new(SyntaxKind.IdentifierToken, tryBody.Span.End, "error");
            SyntaxToken closeParenthesis = new(SyntaxKind.CloseParenthesisToken, tryBody.Span.End, string.Empty);
            SyntaxToken openBrace = new(SyntaxKind.OpenBraceToken, tryBody.Span.End, string.Empty);
            SyntaxToken closeBrace = new(SyntaxKind.CloseBraceToken, tryBody.Span.End, string.Empty);
            catchClauses.Add(new CatchClauseSyntax(
                catchKeyword,
                openParenthesis,
                new ParameterSyntax(identifier),
                closeParenthesis,
                new BlockStatementSyntax(openBrace, [], closeBrace)));
        }

        return new TryStatementSyntax(tryKeyword, tryBody, catchClauses, finallyClause);
    }

    private ThrowStatementSyntax ParseThrowStatement()
    {
        SyntaxToken throwKeyword = MatchToken(SyntaxKind.ThrowKeyword);
        if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
            SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken)
        {
            return new ThrowStatementSyntax(throwKeyword, null);
        }

        return new ThrowStatementSyntax(throwKeyword, ParseExpression());
    }

    private FunctionDeclarationSyntax ParseFunctionDeclaration()
    {
        SyntaxToken? overrideKeyword = null;
        SyntaxToken? abstractKeyword = null;
        SyntaxToken? staticKeyword = null;
        SyntaxToken? asyncKeyword = null;
        while (Current.Kind is SyntaxKind.OverrideKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.StaticKeyword ||
               IsAsyncModifier(0))
        {
            if (IsAsyncModifier(0))
                asyncKeyword = NextToken();
            else if (Current.Kind == SyntaxKind.OverrideKeyword)
                overrideKeyword = NextToken();
            else if (Current.Kind == SyntaxKind.AbstractKeyword)
                abstractKeyword = NextToken();
            else
                staticKeyword = NextToken();
        }
        SyntaxToken funKeyword = MatchToken(SyntaxKind.FunKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        TypeParameterListSyntax? typeParameters = ParseOptionalTypeParameterList();
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = ParseParameterList();
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        TypeReferenceSyntax? returnType = ParseOptionalReturnType(out SyntaxToken? returnTypeColon);
        BlockStatementSyntax? body;
        if (Current.Kind == SyntaxKind.OpenBraceToken)
        {
            body = ParseBlockStatement();
        }
        else if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
        {
            int offset = 0;
            while (Peek(offset).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
                offset++;
            if (Peek(offset).Kind == SyntaxKind.OpenBraceToken)
            {
                SkipSeparators();
                body = ParseBlockStatement();
            }
            else
            {
                body = null;
            }
        }
        else
        {
            body = null;
        }
        return new FunctionDeclarationSyntax(
            overrideKeyword,
            abstractKeyword,
            staticKeyword,
            funKeyword,
            identifier,
            openParenthesis,
            parameters,
            closeParenthesis,
            returnTypeColon,
            returnType,
            body,
            typeParameters: typeParameters,
            asyncKeyword: asyncKeyword);
    }

    /// <summary>
    /// <c>extern</c> is contextual: it starts a declaration only when a library string follows, so a program
    /// that already uses <c>extern</c> as a name keeps compiling.
    /// </summary>
    private bool IsExternDeclarationStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "extern" &&
        Peek(1).Kind == SyntaxKind.StringToken;

    /// <summary><c>extern "library" {</c>: a block of the library's declarations.</summary>
    private bool IsExternBlockStart() =>
        IsExternDeclarationStart() && Peek(2).Kind == SyntaxKind.OpenBraceToken;

    /// <summary>
    /// An annotation before an extern block would reach only its first member once the block is replaced by its
    /// members (<see cref="AddModuleStatement"/>): <c>@platform</c> would remove that member alone and leave the rest
    /// of the block as broken text. A block takes no annotation; each function written <c>extern "library" fun</c>
    /// takes its own.
    /// </summary>
    private void RefuseAnnotatedExternBlock(List<StatementSyntax> statements, StatementSyntax statement)
    {
        if (statement is not ExternBlockSyntax and not ExportDeclarationSyntax { Declaration: ExternBlockSyntax })
            return;
        for (int index = statements.Count - 1; index >= 0 && statements[index] is AnnotationStatementSyntax; index--)
        {
            AnnotationStatementSyntax annotation = (AnnotationStatementSyntax)statements[index];
            Diagnostics.Report("FLET1114",
                $"An extern block takes no annotation: '@{string.Join(".", annotation.PathSegments.Select(segment => segment.Text))}' " +
                "would apply to its first member only. Write the declarations it is for as 'extern \"library\" fun ...', " +
                "each with its own annotation, or move them to a file of the platform.",
                _source, annotation.Span);
        }
    }

    /// <summary>
    /// A module-scope statement, with an extern block replaced by its members (an exported block exports each of
    /// them), so that everything which reads a module's declarations sees the block's functions as the extern
    /// functions they are.
    /// </summary>
    private static void AddModuleStatement(List<StatementSyntax> statements, StatementSyntax statement)
    {
        switch (statement)
        {
            case ExternBlockSyntax block:
                statements.AddRange(block.Members);
                break;
            case ExportDeclarationSyntax { Declaration: ExternBlockSyntax exported } export:
                foreach (StatementSyntax member in exported.Members)
                {
                    statements.Add(member is ExportDeclarationSyntax
                        ? member
                        : new ExportDeclarationSyntax(export.ExportKeyword, member));
                }
                break;
            default:
                statements.Add(statement);
                break;
        }
    }

    /// <summary>
    /// Parses <c>extern "library" { member; ... }</c>, where a member is <c>fun ...</c> (an extern function of the
    /// library, written without <c>extern "library"</c>), <c>handle Name close release</c> or
    /// <c>const NAME: Type = literal</c>, each possibly preceded by <c>export</c>. <c>handle</c> and <c>close</c> are
    /// contextual, like <c>extern</c>.
    /// </summary>
    private ExternBlockSyntax ParseExternBlock()
    {
        SyntaxToken sourceKeyword = NextToken();
        SyntaxToken externKeyword = new(
            SyntaxKind.ExternKeyword, sourceKeyword.Position, sourceKeyword.Text, sourceKeyword.Value);
        SyntaxToken library = MatchToken(SyntaxKind.StringToken);
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<StatementSyntax> members = [];
        SkipSeparators();
        while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
        {
            int start = Current.Position;
            if (ParseExternBlockMember(library) is { } member)
                members.Add(member);

            if (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            {
                SkipSeparators();
            }
            else if (Current.Kind != SyntaxKind.CloseBraceToken)
            {
                Diagnostics.Report("FLET1101", "Expected ';' or a line break between declarations.",
                    _source, Current.Span);
                if (Current.Position == start)
                    NextToken();
            }
        }

        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new ExternBlockSyntax(externKeyword, library, openBrace, members, closeBrace);
    }

    private StatementSyntax? ParseExternBlockMember(SyntaxToken library)
    {
        if (Current.Kind == SyntaxKind.ExportKeyword)
        {
            SyntaxToken exportKeyword = NextToken();
            return ParseExternBlockMember(library) is { } exported
                ? new ExportDeclarationSyntax(exportKeyword, exported)
                : null;
        }

        if (Current.Kind == SyntaxKind.FunKeyword)
        {
            // The member's own extern keyword is an empty token where its `fun` starts, so that the function's span
            // is its own line; the library literal is the block's.
            SyntaxToken externKeyword = new(SyntaxKind.ExternKeyword, Current.Position, string.Empty, null);
            return ParseExternFunctionSignature(externKeyword, library);
        }

        if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "handle" &&
            Peek(1).Kind == SyntaxKind.IdentifierToken)
        {
            SyntaxToken handleKeyword = NextToken();
            SyntaxToken identifier = NextToken();
            SyntaxToken closeKeyword;
            if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "close")
            {
                closeKeyword = NextToken();
            }
            else
            {
                Diagnostics.Report("FLET1103",
                    $"Expected 'close' and the release function after 'handle {identifier.Text}': " +
                    $"handle {identifier.Text} close library_release_function.",
                    _source, Current.Span);
                closeKeyword = new SyntaxToken(SyntaxKind.IdentifierToken, Current.Position, string.Empty);
            }
            SyntaxToken closeSymbol = MatchToken(SyntaxKind.IdentifierToken);
            return new ExternHandleDeclarationSyntax(handleKeyword, identifier, closeKeyword, closeSymbol, library);
        }

        if (Current.Kind == SyntaxKind.ConstKeyword)
        {
            SyntaxToken constKeyword = NextToken();
            SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
            SyntaxToken colon = MatchToken(SyntaxKind.ColonToken);
            TypeReferenceSyntax type = ParseTypeReference();
            SyntaxToken equals = MatchToken(SyntaxKind.EqualsToken);
            ExpressionSyntax value = ParseExpression();
            return new ExternConstantDeclarationSyntax(constKeyword, identifier, colon, type, equals, value, library);
        }

        Diagnostics.Report("FLET1103",
            $"Expected 'fun', 'handle' or 'const' in an extern block, found '{Current.Text}'. A member is " +
            "written without 'extern \"library\"': the block gives every member its library.",
            _source, Current.Span);
        // Skip to the end of the line, so one stray member is one error.
        while (Current.Kind is not SyntaxKind.NewLineToken and not SyntaxKind.SemicolonToken and
               not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
            NextToken();
        return null;
    }

    /// <summary>
    /// Parses <c>extern "library" fun name(parameters): Return as "symbol" free "release"</c>. The signature is
    /// parsed exactly as a function's; an extern has no body, and one written anyway is kept so the compiler can
    /// say so. <c>free</c> is contextual, like <c>extern</c>: only a string literal after it makes it the clause.
    /// </summary>
    private FunctionDeclarationSyntax ParseExternFunctionDeclaration()
    {
        SyntaxToken sourceKeyword = NextToken();
        SyntaxToken externKeyword = new(
            SyntaxKind.ExternKeyword, sourceKeyword.Position, sourceKeyword.Text, sourceKeyword.Value);
        SyntaxToken library = MatchToken(SyntaxKind.StringToken);
        return ParseExternFunctionSignature(externKeyword, library);
    }

    /// <summary>
    /// The part of an extern function after its library: <c>fun name(parameters): Return as "symbol" free "release"</c>.
    /// </summary>
    private FunctionDeclarationSyntax ParseExternFunctionSignature(SyntaxToken externKeyword, SyntaxToken library)
    {
        SyntaxToken funKeyword = MatchToken(SyntaxKind.FunKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = ParseParameterList(externParameters: true);
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        TypeReferenceSyntax? returnType = ParseOptionalReturnType(out SyntaxToken? returnTypeColon);

        SyntaxToken? asKeyword = null;
        SyntaxToken? symbol = null;
        if (Current.Kind == SyntaxKind.AsKeyword)
        {
            asKeyword = NextToken();
            symbol = MatchToken(SyntaxKind.StringToken);
        }

        SyntaxToken? freeKeyword = null;
        SyntaxToken? freeSymbol = null;
        if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "free" &&
            Peek(1).Kind == SyntaxKind.StringToken)
        {
            freeKeyword = NextToken();
            freeSymbol = NextToken();
        }

        BlockStatementSyntax? body = Current.Kind == SyntaxKind.OpenBraceToken ? ParseBlockStatement() : null;
        return new FunctionDeclarationSyntax(
            overrideKeyword: null,
            abstractKeyword: null,
            staticKeyword: null,
            funKeyword,
            identifier,
            openParenthesis,
            parameters,
            closeParenthesis,
            returnTypeColon,
            returnType,
            body,
            externKeyword,
            library,
            asKeyword,
            symbol,
            externFreeKeyword: freeKeyword,
            externFreeSymbol: freeSymbol);
    }

    private bool IsFunctionDeclarationStart() =>
        Current.Kind == SyntaxKind.FunKeyword && Peek(1).Kind == SyntaxKind.IdentifierToken ||
        Current.Kind is SyntaxKind.OverrideKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.StaticKeyword &&
        Enumerable.Range(1, 3).Any(offset => Peek(offset).Kind == SyntaxKind.FunKeyword) ||
        IsAsyncFunctionDeclarationStart();

    private ConstructorDeclarationSyntax ParseConstructorDeclaration()
    {
        SyntaxToken initKeyword = MatchToken(SyntaxKind.InitKeyword);
        SyntaxToken? name = Current.Kind == SyntaxKind.IdentifierToken ? NextToken() : null;
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = ParseParameterList();
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipSeparators();
        BlockStatementSyntax body = ParseRequiredBlock("constructor declaration");
        return new ConstructorDeclarationSyntax(
            initKeyword,
            openParenthesis,
            parameters,
            closeParenthesis,
            body,
            name);
    }

    private ReturnStatementSyntax ParseReturnStatement()
    {
        SyntaxToken returnKeyword = MatchToken(SyntaxKind.ReturnKeyword);
        bool hasExpression = Current.Kind is not SyntaxKind.NewLineToken and
            not SyntaxKind.SemicolonToken and
            not SyntaxKind.CloseBraceToken and
            not SyntaxKind.EndOfFileToken;
        ExpressionSyntax? expression = hasExpression ? ParseExpression() : null;
        return new ReturnStatementSyntax(returnKeyword, expression);
    }

    private EventDeclarationSyntax ParseEventDeclaration()
    {
        SyntaxToken onKeyword = MatchToken(SyntaxKind.OnKeyword);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            NextToken();
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = ParseParameterList();
        MatchToken(SyntaxKind.CloseParenthesisToken);
        SyntaxToken? asyncKeyword = IsAsyncModifier(0) ? NextToken() : null;
        SkipSeparators();
        BlockStatementSyntax body = ParseRequiredBlock("event declaration");
        return new EventDeclarationSyntax(onKeyword, pathSegments, parameters, body, asyncKeyword);
    }

    private EventContractDeclarationSyntax ParseEventContractDeclaration()
    {
        SyntaxToken eventKeyword = MatchToken(SyntaxKind.EventKeyword);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = ParseParameterList();
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        return new EventContractDeclarationSyntax(
            eventKeyword,
            identifier,
            openParenthesis,
            parameters,
            closeParenthesis);
    }

    private EmitStatementSyntax ParseEmitStatement()
    {
        SyntaxToken emitKeyword = MatchToken(SyntaxKind.EmitKeyword);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            NextToken();
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }

        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ExpressionSyntax> arguments = ParseCallArgumentList();
        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        return new EmitStatementSyntax(
            emitKeyword,
            pathSegments,
            openParenthesis,
            arguments,
            closeParenthesis);
    }

    /// <summary>
    /// A parameter list; an extern's (<paramref name="externParameters"/>) may give a list parameter its count's
    /// C type, <c>bytes: List&lt;UInt8&gt; count UInt32</c>, where <c>count</c> is contextual like <c>free</c>.
    /// </summary>
    private List<ParameterSyntax> ParseParameterList(bool externParameters = false)
    {
        List<ParameterSyntax> parameters = [];
        while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
        {
            parameters.Add(ParseParameter(externParameters));
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            NextToken();
        }
        return parameters;
    }

    /// <summary>The <c>: Type</c> after a parameter list, when there is one.</summary>
    private TypeReferenceSyntax? ParseOptionalReturnType(out SyntaxToken? colon)
    {
        colon = null;
        if (Current.Kind != SyntaxKind.ColonToken)
            return null;
        colon = NextToken();
        return ParseTypeReference();
    }

    private BlockStatementSyntax ParseRequiredBlock(string construct)
    {
        if (Current.Kind == SyntaxKind.OpenBraceToken)
            return ParseBlockStatement();

        Diagnostics.Report("FLET1104", $"Expected a block after '{construct}'.", _source, Current.Span);
        SyntaxToken missingBrace = new(SyntaxKind.OpenBraceToken, Current.Position, string.Empty);
        StatementSyntax recoveredStatement = ParseStatement();
        SyntaxToken missingCloseBrace = new(SyntaxKind.CloseBraceToken, recoveredStatement.Span.End, string.Empty);
        return new BlockStatementSyntax(missingBrace, [recoveredStatement], missingCloseBrace);
    }

    private VariableDeclarationSyntax ParseVariableDeclaration() =>
        ParseVariableDeclarator(refKeyword: Current.Kind == SyntaxKind.RefKeyword ? NextToken() : null);

    /// <summary>
    /// A declaration from its <c>var</c> or <c>const</c> on (both optional): the name and its type, written
    /// either first (<c>Int count</c>) or after a colon, then the initializer. The modifiers before it are
    /// already read; the declaration carries them.
    /// </summary>
    private VariableDeclarationSyntax ParseVariableDeclarator(
        SyntaxToken? refKeyword = null,
        SyntaxToken? privateKeyword = null,
        SyntaxToken? readonlyKeyword = null,
        SyntaxToken? staticKeyword = null)
    {
        SyntaxToken? keyword = Current.Kind is SyntaxKind.VarKeyword or SyntaxKind.ConstKeyword
            ? NextToken()
            : null;
        SyntaxToken identifier;
        SyntaxToken? colonToken = null;
        TypeReferenceSyntax? type = null;
        if (IsTypeFirstVariableDeclarationStart())
        {
            type = ParseTypeReference();
            identifier = MatchToken(SyntaxKind.IdentifierToken);
        }
        else
        {
            identifier = MatchToken(SyntaxKind.IdentifierToken);
            if (Current.Kind == SyntaxKind.ColonToken)
            {
                colonToken = NextToken();
                type = ParseTypeReference();
            }
        }
        SyntaxToken? equalsToken = null;
        ExpressionSyntax? initializer = null;
        if (Current.Kind == SyntaxKind.EqualsToken)
        {
            equalsToken = NextToken();
            initializer = ParseExpression();
        }
        DeclareInStateScope(keyword, identifier);
        return new VariableDeclarationSyntax(
            keyword,
            identifier,
            colonToken,
            type,
            equalsToken,
            initializer,
            refKeyword,
            privateKeyword,
            readonlyKeyword,
            staticKeyword);
    }

    private VariableDeclarationSyntax ParseClassFieldDeclaration()
    {
        SyntaxToken? privateKeyword = null;
        SyntaxToken? readonlyKeyword = null;
        SyntaxToken? staticKeyword = null;
        while (true)
        {
            if (Current.Kind == SyntaxKind.PrivateKeyword)
            {
                privateKeyword ??= NextToken();
                continue;
            }
            if (Current.Kind == SyntaxKind.ReadonlyKeyword)
            {
                readonlyKeyword ??= NextToken();
                continue;
            }
            if (Current.Kind == SyntaxKind.StaticKeyword)
            {
                staticKeyword ??= NextToken();
                continue;
            }
            break;
        }

        return ParseVariableDeclarator(
            privateKeyword: privateKeyword, readonlyKeyword: readonlyKeyword, staticKeyword: staticKeyword);
    }

    private bool IsTypeFirstVariableDeclarationStart()
    {
        if (Current.Kind is not SyntaxKind.IdentifierToken and not SyntaxKind.FunKeyword || IsAwaitExpressionStart())
            return false;

        int offset = GetTypeReferenceTokenLength(0);
        if (offset <= 0 || Peek(offset).Kind != SyntaxKind.IdentifierToken)
            return false;

        return Peek(offset + 1).Kind is SyntaxKind.EqualsToken or SyntaxKind.NewLineToken or
            SyntaxKind.SemicolonToken or SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken;
    }

    /// <summary>Whether a name, dotted or not, is directly followed by <c>&lt;</c>.</summary>
    private bool IsGenericNameAhead()
    {
        int offset = 1;
        while (Peek(offset).Kind == SyntaxKind.DotToken && Peek(offset + 1).Kind == SyntaxKind.IdentifierToken)
            offset += 2;
        return Peek(offset).Kind == SyntaxKind.LessToken;
    }

    private int GetTypeReferenceTokenLength(int offset)
    {
        if (Peek(offset).Kind == SyntaxKind.FunKeyword)
            return GetFunctionTypeTokenLength(offset);
        if (Peek(offset).Kind != SyntaxKind.IdentifierToken)
            return 0;

        int length = 1;
        while (Peek(offset + length).Kind == SyntaxKind.DotToken &&
               Peek(offset + length + 1).Kind == SyntaxKind.IdentifierToken)
        {
            length += 2;
        }
        if (Peek(offset + length).Kind != SyntaxKind.LessToken)
            return Peek(offset + length).Kind == SyntaxKind.QuestionToken ? length + 1 : length;

        length++;
        while (true)
        {
            int argumentLength = GetTypeReferenceTokenLength(offset + length);
            if (argumentLength == 0)
                return 0;
            length += argumentLength;
            if (Peek(offset + length).Kind != SyntaxKind.CommaToken)
                break;
            length++;
        }

        if (Peek(offset + length).Kind != SyntaxKind.GreaterToken)
            return 0;
        length++;
        return Peek(offset + length).Kind == SyntaxKind.QuestionToken ? length + 1 : length;
    }

    private ParameterSyntax ParseParameter(bool externParameter = false)
    {
        // ref, clone and readonly, in any order; the compiler refuses more than one (FLET1622).
        SyntaxToken? refKeyword = null;
        SyntaxToken? cloneKeyword = null;
        SyntaxToken? readonlyKeyword = null;
        while (true)
        {
            if (Current.Kind == SyntaxKind.RefKeyword && refKeyword is null)
                refKeyword = NextToken();
            else if (Current.Kind == SyntaxKind.ReadonlyKeyword && readonlyKeyword is null)
                readonlyKeyword = NextToken();
            else if (cloneKeyword is null && Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "clone" &&
                     Peek(1).Kind == SyntaxKind.IdentifierToken)
                cloneKeyword = NextToken();
            else
                break;
        }
        // `on` too: std.parallel's `on: Pool` option is a parameter, read as a name below.
        SyntaxToken identifier = MatchNameToken();
        ReportIfHidesState(identifier);
        SyntaxToken? colonToken = null;
        TypeReferenceSyntax? type = null;
        if (Current.Kind == SyntaxKind.ColonToken)
        {
            colonToken = NextToken();
            type = ParseTypeReference();
            if (readonlyKeyword is not null)
                type = WrapInRead(readonlyKeyword, type);
        }

        SyntaxToken? countKeyword = null;
        TypeReferenceSyntax? countType = null;
        if (externParameter && type is not null && Current.Kind == SyntaxKind.IdentifierToken &&
            Current.Text == "count" && Peek(1).Kind == SyntaxKind.IdentifierToken)
        {
            countKeyword = NextToken();
            countType = ParseTypeReference();
        }

        SyntaxToken? equalsToken = null;
        ExpressionSyntax? defaultValue = null;
        if (Current.Kind == SyntaxKind.EqualsToken)
        {
            equalsToken = NextToken();
            defaultValue = ParseBinaryExpression();
        }

        return new ParameterSyntax(identifier, colonToken, type, refKeyword, equalsToken, defaultValue, countKeyword,
            countType, cloneKeyword, readonlyKeyword);
    }

    /// <summary><c>readonly e: T</c> is <c>e: Read&lt;T&gt;</c>: the type the rest of the compiler sees.</summary>
    private static TypeReferenceSyntax WrapInRead(SyntaxToken readonlyKeyword, TypeReferenceSyntax type)
    {
        SyntaxToken name = new(SyntaxKind.IdentifierToken, readonlyKeyword.Position, "Read");
        SyntaxToken less = new(SyntaxKind.LessToken, type.Span.Start, "<");
        SyntaxToken greater = new(SyntaxKind.GreaterToken, Math.Max(type.Span.Start, type.Span.End - 1), ">");
        return new TypeReferenceSyntax(name, less, [type], [], greater);
    }

    private TypeReferenceSyntax ParseTypeReference()
    {
        if (Current.Kind == SyntaxKind.FunKeyword)
            return ParseFunctionTypeReference();
        // `worker fun(T): R`: a contextual word, a modifier only right before a function type.
        if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "worker" &&
            Peek(1).Kind == SyntaxKind.FunKeyword)
        {
            return ParseFunctionTypeReference(NextToken());
        }
        SyntaxToken nameToken = MatchToken(SyntaxKind.IdentifierToken);
        List<SyntaxToken> pathSegments = [nameToken];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken)
        {
            dotTokens.Add(NextToken());
            pathSegments.Add(MatchToken(SyntaxKind.IdentifierToken));
        }
        if (Current.Kind != SyntaxKind.LessToken)
        {
            SyntaxToken? nullableToken = Current.Kind == SyntaxKind.QuestionToken ? NextToken() : null;
            ReportDuplicateNullableSuffix(nullableToken);
            return new TypeReferenceSyntax(
                nameToken,
                questionToken: nullableToken,
                pathSegments: pathSegments,
                dotTokens: dotTokens);
        }

        SyntaxToken lessToken = NextToken();
        List<TypeReferenceSyntax> arguments = [];
        List<SyntaxToken> commaTokens = [];
        while (Current.Kind is not SyntaxKind.GreaterToken and not SyntaxKind.EndOfFileToken)
        {
            arguments.Add(ParseTypeReference());
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            commaTokens.Add(NextToken());
        }

        SyntaxToken greaterToken = MatchToken(SyntaxKind.GreaterToken);
        SyntaxToken? questionToken = Current.Kind == SyntaxKind.QuestionToken ? NextToken() : null;
        ReportDuplicateNullableSuffix(questionToken);
        return new TypeReferenceSyntax(
            nameToken,
            lessToken,
            arguments,
            commaTokens,
            greaterToken,
            questionToken,
            pathSegments,
            dotTokens);
    }

    private void ReportDuplicateNullableSuffix(SyntaxToken? nullableToken)
    {
        if (nullableToken is not null && Current.Kind == SyntaxKind.QuestionToken)
        {
            Diagnostics.Report(
                "FLET1108",
                "A type can have only one nullable suffix.",
                _source,
                NextToken().Span);
        }
    }

    private ExpressionSyntax ParseExpression()
    {
        ExpressionSyntax target = ParseBinaryExpression();
        if (!IsAssignmentOperator(Current.Kind))
            return target;

        SyntaxToken equalsToken = NextToken();
        SkipIfExpressionContinuation();
        ExpressionSyntax right = ParseExpression();
        if (target is NameExpressionSyntax name)
        {
            AssignmentExpressionSyntax assignment = new(name.IdentifierToken, equalsToken, right);
            NoteStateAssignment(assignment);
            return assignment;
        }
        if (target is MemberAccessExpressionSyntax memberAccess)
            return new MemberAssignmentExpressionSyntax(memberAccess, equalsToken, right);
        if (target is IndexExpressionSyntax index)
        {
            return new IndexAssignmentExpressionSyntax(index, equalsToken, right);
        }

        Diagnostics.Report(
            "FLET1107",
            "The left side of an assignment must be a variable, field, or index.",
            _source,
            target.Span);
        return right;
    }

    private ExpressionSyntax ParseBinaryExpression(int parentPrecedence = 0)
    {
        ExpressionSyntax left;
        int unaryPrecedence = SyntaxFacts.GetUnaryOperatorPrecedence(Current.Kind);

        if (Current.Kind == SyntaxKind.ThrowKeyword)
        {
            SyntaxToken throwKeyword = NextToken();
            left = new ThrowExpressionSyntax(throwKeyword, ParseBinaryExpression());
        }
        else if (Current.Kind == SyntaxKind.RefKeyword && IsShortLambdaStart())
        {
            left = ParseShortLambda();
        }
        else if (Current.Kind == SyntaxKind.RefKeyword)
        {
            SyntaxToken refKeyword = NextToken();
            left = new ReferenceExpressionSyntax(refKeyword, ParseBinaryExpression(7));
        }
        else if (IsAwaitExpressionStart())
        {
            left = ParsePostfixOperators(ParseAwaitExpression(), stopBeforePropagation: false);
        }
        else if (IsMoveExpressionStart())
        {
            left = ParseMoveExpression();
        }
        else if (unaryPrecedence != 0 && unaryPrecedence >= parentPrecedence)
        {
            SyntaxToken operatorToken = NextToken();
            SkipIfExpressionContinuation();
            ExpressionSyntax operand = ParseBinaryExpression(unaryPrecedence);
            left = new UnaryExpressionSyntax(operatorToken, operand);
        }
        else
        {
            left = ParsePostfixExpression();
        }

        while (true)
        {
            // `as` binds tighter than every binary operator and looser than a prefix operator, member access,
            // a call, an index or a postfix `?`: `a + b as Int` casts `b`, `-x as Int` casts `-x`.
            if (Current.Kind == SyntaxKind.AsKeyword && parentPrecedence < SyntaxFacts.CastPrecedence)
            {
                left = ParseCastExpression(left);
                continue;
            }

            if (Current.Kind == SyntaxKind.IsKeyword && parentPrecedence < 4)
            {
                SyntaxToken isKeyword = NextToken();
                TypeReferenceSyntax type = ParseTypeReference();
                SyntaxToken? bindingIdentifier = Current.Kind == SyntaxKind.IdentifierToken
                    ? NextToken()
                    : null;
                left = new IsExpressionSyntax(left, isKeyword, type, bindingIdentifier);
                continue;
            }

            int precedence = SyntaxFacts.GetBinaryOperatorPrecedence(Current.Kind);
            if (precedence == 0 || precedence <= parentPrecedence)
                break;

            SyntaxToken operatorToken = NextToken();
            SkipLineBreaksAfterBinaryOperator();
            ExpressionSyntax right = ParseBinaryExpression(precedence);
            left = new BinaryExpressionSyntax(left, operatorToken, right);
        }

        return left;
    }

    /// <summary>
    /// <c>(Enemy) thing</c> and <c>(Int) x</c>: a C-style cast, which Froglet does not have. It is recognized only
    /// where a parenthesized expression cannot be: a type in parentheses followed, on the same line, directly by an
    /// operand (a name, a literal, <c>this</c>). <c>(a) - b</c>, <c>(Point)(p)</c> and <c>(x)</c> stay expressions.
    /// The diagnostic says what to write, and parsing goes on with the operand.
    /// </summary>
    private bool TryParseCStyleCast(out ExpressionSyntax? operand)
    {
        operand = null;
        int typeLength = GetTypeReferenceTokenLength(1);
        if (typeLength == 0 || Peek(1 + typeLength).Kind != SyntaxKind.CloseParenthesisToken ||
            !IsCStyleCastOperandStart(Peek(2 + typeLength).Kind))
        {
            return false;
        }

        SyntaxToken open = NextToken();
        TypeReferenceSyntax type = ParseTypeReference();
        MatchToken(SyntaxKind.CloseParenthesisToken);
        operand = ParseBinaryExpression(SyntaxFacts.CastPrecedence);
        string value = operand.Span.Length is > 0 and <= 32 && _source.GetText(operand.Span) is var text &&
            !text.Contains('\n')
                ? text
                : "value";
        string baseName = FletTypeFacts.GetNonNullableTypeName(type.Name);
        string advice = FletTypeFacts.IsIntegerType(baseName)
            ? $"write Int({value}): a conversion, which fails instead of wrapping."
            : FletTypeFacts.IsNumericType(baseName)
                ? $"write Float({value}): a conversion."
                : $"write '{value} as {type.Name}', or 'if ({value} is {baseName} {SuggestBindingName(baseName)})' to " +
                  "test first.";
        Diagnostics.Report("FLET1113", "Froglet has no C-style cast: " + advice, _source,
            TextSpan.FromBounds(open.Span.Start, operand.Span.End));
        return true;
    }

    private static bool IsCStyleCastOperandStart(SyntaxKind kind) => kind is
        SyntaxKind.IdentifierToken or SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken or SyntaxKind.StringToken or
        SyntaxKind.InterpolatedStringToken or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or
        SyntaxKind.NullKeyword or SyntaxKind.ThisKeyword or SyntaxKind.SuperKeyword;

    /// <summary><c>enemy</c> for <c>Enemy</c>: the binding name an advice suggests for a type test.</summary>
    private static string SuggestBindingName(string typeName)
    {
        string last = typeName[(typeName.LastIndexOf('.') + 1)..];
        int generic = last.IndexOf('<');
        if (generic > 0)
            last = last[..generic];
        return last.Length == 0 ? "it" : char.ToLowerInvariant(last[0]) + last[1..];
    }

    private CastExpressionSyntax ParseCastExpression(ExpressionSyntax operand)
    {
        SyntaxToken asKeyword = NextToken();
        SyntaxToken? questionToken = Current.Kind == SyntaxKind.QuestionToken ? NextToken() : null;
        SkipLineBreaksAfterBinaryOperator();
        return new CastExpressionSyntax(operand, asKeyword, questionToken, ParseCastTargetType());
    }

    /// <summary>
    /// The type after <c>as</c>. A <c>&lt;</c> opens type arguments only when they close as a type's would, so
    /// <c>value as Int &lt; limit</c> compares the cast value with <c>limit</c>.
    /// </summary>
    private TypeReferenceSyntax ParseCastTargetType()
    {
        if (Current.Kind != SyntaxKind.IdentifierToken || GetTypeReferenceTokenLength(0) > 0)
            return ParseTypeReference();
        SyntaxToken nameToken = NextToken();
        List<SyntaxToken> pathSegments = [nameToken];
        List<SyntaxToken> dotTokens = [];
        while (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
        {
            dotTokens.Add(NextToken());
            pathSegments.Add(NextToken());
        }
        return new TypeReferenceSyntax(nameToken, pathSegments: pathSegments, dotTokens: dotTokens);
    }

    private static bool IsAssignmentOperator(SyntaxKind kind) => kind is
        SyntaxKind.EqualsToken or
        SyntaxKind.QuestionQuestionEqualsToken or
        SyntaxKind.PlusEqualsToken or
        SyntaxKind.MinusEqualsToken or
        SyntaxKind.StarEqualsToken or
        SyntaxKind.SlashEqualsToken or
        SyntaxKind.PercentEqualsToken;

    private bool IsRecordWithStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "with" &&
        Peek(1).Kind == SyntaxKind.OpenBraceToken;

    private ExpressionSyntax ParsePostfixExpression(bool stopBeforePropagation = false) =>
        ParsePostfixOperators(ParsePrimaryExpression(), stopBeforePropagation);

    // stopBeforePropagation leaves a trailing `?` to the caller: an await operand stops there, so that
    // `await load()?` propagates the awaited Result rather than trying to propagate the Future.
    private ExpressionSyntax ParsePostfixOperators(ExpressionSyntax expression, bool stopBeforePropagation)
    {
        while (Current.Kind is SyntaxKind.DotToken or SyntaxKind.QuestionDotToken or SyntaxKind.OpenParenthesisToken or
               SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken ||
               Current.Kind == SyntaxKind.QuestionToken && !stopBeforePropagation ||
               IsRecordWithStart())
        {
            if (IsRecordWithStart())
            {
                SyntaxToken sourceWithKeyword = NextToken();
                SyntaxToken withKeyword = new(
                    SyntaxKind.WithKeyword, sourceWithKeyword.Position, sourceWithKeyword.Text, sourceWithKeyword.Value);
                SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
                List<NamedArgumentSyntax> updates = [];
                SkipSeparators();
                while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                {
                    SyntaxToken field = MatchToken(SyntaxKind.IdentifierToken);
                    SyntaxToken colon = MatchToken(SyntaxKind.ColonToken);
                    updates.Add(new NamedArgumentSyntax(field, colon, ParseExpression()));
                    if (Current.Kind == SyntaxKind.CommaToken)
                        NextToken();
                    else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                                 SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                        Diagnostics.Report("FLET1101", "Expected a comma or line break between record updates.",
                            _source, Current.Span);
                    SkipSeparators();
                }
                SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
                expression = new RecordWithExpressionSyntax(expression, withKeyword, openBrace, updates, closeBrace);
                continue;
            }

            if (Current.Kind == SyntaxKind.QuestionToken)
            {
                expression = new ResultPropagationExpressionSyntax(expression, NextToken());
                continue;
            }

            if (Current.Kind is SyntaxKind.DotToken or SyntaxKind.QuestionDotToken)
            {
                SyntaxToken dotToken = NextToken();
                SyntaxToken nameToken = MatchNameToken();
                expression = new MemberAccessExpressionSyntax(expression, dotToken, nameToken);
                continue;
            }

            if (Current.Kind is SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
            {
                SyntaxToken openBracket = NextToken();
                ExpressionSyntax? first = Current.Kind == SyntaxKind.ColonToken ? null : ParseExpression();
                if (Current.Kind == SyntaxKind.ColonToken)
                {
                    if (openBracket.Kind == SyntaxKind.QuestionOpenBracketToken)
                    {
                        Diagnostics.Report(
                            "FLET1101",
                            "Optional indexing '?[' cannot be used with a slice.",
                            _source,
                            openBracket.Span);
                    }
                    SyntaxToken firstColon = NextToken();
                    ExpressionSyntax? end = Current.Kind is SyntaxKind.ColonToken or SyntaxKind.CloseBracketToken
                        ? null
                        : ParseExpression();
                    SyntaxToken? secondColon = null;
                    ExpressionSyntax? step = null;
                    if (Current.Kind == SyntaxKind.ColonToken)
                    {
                        secondColon = NextToken();
                        if (Current.Kind != SyntaxKind.CloseBracketToken)
                            step = ParseExpression();
                    }
                    SyntaxToken sliceCloseBracket = MatchToken(SyntaxKind.CloseBracketToken);
                    expression = new SliceExpressionSyntax(
                        expression,
                        openBracket,
                        first,
                        firstColon,
                        end,
                        secondColon,
                        step,
                        sliceCloseBracket);
                    continue;
                }

                ExpressionSyntax index = first ?? ParseExpression();
                SyntaxToken closeBracket = MatchToken(SyntaxKind.CloseBracketToken);
                expression = new IndexExpressionSyntax(expression, openBracket, index, closeBracket);
                continue;
            }

            SyntaxToken openParenthesis = NextToken();
            List<ExpressionSyntax> arguments = ParseCallArgumentList();
            SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
            expression = ParseTrailingChildBlock(
                new CallExpressionSyntax(expression, openParenthesis, arguments, closeParenthesis));
        }

        return expression;
    }

    private ExpressionSyntax ParsePrimaryExpression()
    {
        if (IsWhenPlatformStart())
            return ParseWhenPlatformExpression();

        if (IsMatchStart())
            return ParseMatchExpression();

        if (Current.Kind == SyntaxKind.FunKeyword)
            return ParseAnonymousFunction();

        if (IsAsyncLambdaStart())
            return ParseAnonymousFunction(NextToken());

        if (Current.Kind == SyntaxKind.IfKeyword)
        {
            return ParseIfExpression();
        }

        if (TryParseExtensionExpression(out ExpressionSyntax? extensionExpression))
            return extensionExpression!;

        // After the package syntaxes: a feature brought in with `use` whose rule starts with a name and `=>`
        // (`_ => 21`) keeps that meaning rather than becoming a short lambda.
        if (IsShortLambdaStart())
            return ParseShortLambda();

        // `name<T>(…)`, and the qualified `module.name<T>(…)` a reified native call such as fory.decode needs.
        int genericTypeLength = Current.Kind == SyntaxKind.IdentifierToken && IsGenericNameAhead()
                ? GetTypeReferenceTokenLength(0)
                : 0;
        if (genericTypeLength > 0 && Peek(genericTypeLength).Kind == SyntaxKind.OpenParenthesisToken)
        {
            TypeReferenceSyntax type = ParseTypeReference();
            return ParseGenericConstructionExpression(type);
        }

        if (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind is SyntaxKind.IdentifierToken or SyntaxKind.OnKeyword)
        {
            SyntaxToken dot = NextToken();
            return new ContextualMemberAccessExpressionSyntax(dot, MatchNameToken());
        }

        if (Current.Kind == SyntaxKind.OpenBracketToken)
        {
            return ParseListExpression();
        }

        if (Current.Kind == SyntaxKind.OpenBraceToken)
        {
            return ParseMapExpression();
        }

        if (Current.Kind == SyntaxKind.OpenParenthesisToken)
        {
            if (TryParseCStyleCast(out ExpressionSyntax? cStyleOperand))
                return cStyleOperand!;
            SyntaxToken open = NextToken();
            ExpressionSyntax expression = ParseExpression();
            SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
            return new ParenthesizedExpressionSyntax(open, expression, close);
        }

        if (Current.Kind == SyntaxKind.InterpolatedStringToken)
            return ParseInterpolatedStringExpression(NextToken());

        if (Current.Kind is SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken or SyntaxKind.StringToken or
            SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword)
            return new LiteralExpressionSyntax(NextToken());

        if (Current.Kind is SyntaxKind.IdentifierToken or SyntaxKind.ThisKeyword or SyntaxKind.SuperKeyword)
            return ReadName(NextToken());

        // An event handler starts a statement, never an expression: here `on` is a parameter's name.
        if (Current.Kind == SyntaxKind.OnKeyword)
            return ReadName(MatchNameToken());

        SyntaxToken unexpected = NextToken();
        Diagnostics.Report("FLET1102", $"Expected an expression, found '{unexpected.Text}'.",
            _source, unexpected.Span);
        return new LiteralExpressionSyntax(new SyntaxToken(SyntaxKind.NumberToken,
            unexpected.Position, string.Empty, 0L));
    }

    private InterpolatedStringExpressionSyntax ParseInterpolatedStringExpression(SyntaxToken token)
    {
        InterpolatedStringTokenValue value = (InterpolatedStringTokenValue)token.Value!;
        List<InterpolatedStringPartSyntax> parts = [];
        foreach (InterpolatedStringTokenPart part in value.Parts)
        {
            switch (part)
            {
                case InterpolatedStringTextTokenPart text:
                    parts.Add(new InterpolatedStringTextPartSyntax(text.Value, text.Span));
                    break;
                case InterpolatedStringExpressionTokenPart interpolation:
                {
                    // (A state read in "${…}" is a read like any other: the same blocks are open.)
                    Parser expressionParser = new(_source, interpolation.Tokens, _extensions) { _stateScopes = _stateScopes };
                    ExpressionSyntax expression;
                    if (expressionParser.Current.Kind == SyntaxKind.EndOfFileToken)
                    {
                        Diagnostics.Report(
                            "FLET1109",
                            "A string interpolation requires an expression between '${' and '}'.",
                            _source,
                            interpolation.Span);
                        expression = new LiteralExpressionSyntax(new SyntaxToken(
                            SyntaxKind.NumberToken,
                            interpolation.ExpressionSpan.Start,
                            "0",
                            0L));
                    }
                    else
                    {
                        expression = expressionParser.ParseExpression();
                        if (expressionParser.Current.Kind != SyntaxKind.EndOfFileToken)
                        {
                            expressionParser.Diagnostics.Report(
                                "FLET1102",
                                "Expected the end of the string interpolation expression.",
                                _source,
                                expressionParser.Current.Span);
                        }
                    }

                    Diagnostics.AddRange(expressionParser.Diagnostics);
                    parts.Add(new InterpolatedStringExpressionPartSyntax(expression, interpolation.Span));
                    break;
                }
            }
        }

        return new InterpolatedStringExpressionSyntax(token, parts);
    }

    private GenericConstructionExpressionSyntax ParseGenericConstructionExpression(TypeReferenceSyntax type)
    {
        SyntaxToken openParenthesis = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ExpressionSyntax> arguments = [];
        while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
        {
            arguments.Add(ParseCallArgument());
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            NextToken();
        }

        SyntaxToken closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        return new GenericConstructionExpressionSyntax(type, openParenthesis, arguments, closeParenthesis);
    }

    private ListExpressionSyntax ParseListExpression()
    {
        SyntaxToken openBracket = MatchToken(SyntaxKind.OpenBracketToken);
        List<ExpressionSyntax> elements = [];
        SkipLineBreaks();

        while (Current.Kind is not SyntaxKind.CloseBracketToken and not SyntaxKind.EndOfFileToken)
        {
            elements.Add(ParseExpression());
            SkipLineBreaks();
            if (Current.Kind != SyntaxKind.CommaToken)
            {
                break;
            }
            NextToken();
            SkipLineBreaks();
        }

        SyntaxToken closeBracket = MatchToken(SyntaxKind.CloseBracketToken);
        return new ListExpressionSyntax(openBracket, elements, closeBracket);
    }

    private MapExpressionSyntax ParseMapExpression()
    {
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<MapEntrySyntax> entries = [];
        SkipLineBreaks();

        while (Current.Kind is not SyntaxKind.CloseBraceToken and not SyntaxKind.EndOfFileToken)
        {
            ExpressionSyntax key = ParseMapKey();
            SyntaxToken colonToken = MatchToken(SyntaxKind.ColonToken);
            ExpressionSyntax value = ParseExpression();
            entries.Add(new MapEntrySyntax(key, colonToken, value));
            SkipLineBreaks();
            if (Current.Kind != SyntaxKind.CommaToken)
            {
                break;
            }
            NextToken();
            SkipLineBreaks();
        }

        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new MapExpressionSyntax(openBrace, entries, closeBrace);
    }

    private ExpressionSyntax ParseMapKey()
    {
        if (Current.Kind == SyntaxKind.IdentifierToken && Peek(1).Kind == SyntaxKind.ColonToken)
        {
            SyntaxToken identifier = NextToken();
            return new LiteralExpressionSyntax(new SyntaxToken(
                SyntaxKind.StringToken,
                identifier.Position,
                identifier.Text,
                identifier.Text));
        }

        return ParseExpression();
    }

    /// <summary>
    /// A name where only a name can stand — an enum variant, a member after a dot — which a contextual keyword may
    /// spell: `on` begins an event handler only at the start of a statement, so `enum Switch { on, off }`,
    /// `Switch.on` and `.on` keep it as a name.
    /// </summary>
    private SyntaxToken MatchNameToken()
    {
        if (Current.Kind == SyntaxKind.OnKeyword)
        {
            SyntaxToken keyword = NextToken();
            return new SyntaxToken(SyntaxKind.IdentifierToken, keyword.Position, keyword.Text);
        }
        return MatchToken(SyntaxKind.IdentifierToken);
    }

    private SyntaxToken MatchToken(SyntaxKind kind)
    {
        if (Current.Kind == kind)
            return NextToken();

        Diagnostics.Report("FLET1103", $"Expected {kind}, found {Current.Kind}.", _source, Current.Span);
        return new SyntaxToken(kind, Current.Position, string.Empty);
    }

    private SyntaxToken NextToken()
    {
        SyntaxToken current = Current;
        _position++;
        return current;
    }

    private void SkipSeparators()
    {
        while (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            NextToken();
    }

    private void SkipLineBreaks()
    {
        while (Current.Kind == SyntaxKind.NewLineToken)
            NextToken();
    }

    private bool IsElseAfterSeparators()
    {
        int offset = 0;
        while (Peek(offset).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            offset++;

        return Peek(offset).Kind == SyntaxKind.ElseKeyword;
    }

    private bool IsAfterSeparators(params SyntaxKind[] kinds)
    {
        int offset = 0;
        while (Peek(offset).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            offset++;

        return kinds.Contains(Peek(offset).Kind);
    }
}
