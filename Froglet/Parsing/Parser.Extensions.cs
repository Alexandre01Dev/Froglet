using Froglet.Extensions;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    /// <summary>How many extension constructs the parser is inside right now.</summary>
    private int _extensionNesting;

    private bool _extensionNestingReported;

    /// <summary>The index of <see cref="Current"/>: <c>_position</c> keeps counting past the end-of-file token, this does not.</summary>
    private int TokenIndex => Math.Min(_position, _tokens.Length - 1);

    /// <summary>
    /// True when one more extension construct would nest deeper than <see cref="FletPackageLimits.MaxExpansionDepth"/>.
    /// Lowering refuses such a program anyway (FLET1711); stopping here also keeps a hostile source such as
    /// <c>wrap wrap wrap … x</c> from recursing until the parser runs out of stack.
    /// </summary>
    private bool ExtensionNestingExceeded()
    {
        if (_extensionNesting < FletPackageLimits.MaxExpansionDepth)
            return false;
        if (!_extensionNestingReported)
        {
            _extensionNestingReported = true;
            Diagnostics.Report(
                "FLET1711",
                $"Extension constructs are nested more than {FletPackageLimits.MaxExpansionDepth} levels deep.",
                _source,
                Current.Span);
        }
        return true;
    }

    /// <summary>
    /// Parses one activated JSON-declared syntax extension at a statement position, or reports
    /// that an installed-but-inactive extension keyword needs its `use` activation. The parser
    /// has no knowledge of any specific keyword: everything is driven by the compiled registry.
    /// </summary>
    private bool TryParseExtensionStatement(bool memberContext, out StatementSyntax? statement)
    {
        statement = null;
        if (Current.Kind != SyntaxKind.IdentifierToken || _extensions.IsEmpty)
            return false;

        if (_extensions.TryGetSyntaxes(Current.Text, out IReadOnlyList<FletActiveSyntax> candidates))
        {
            foreach (FletActiveSyntax candidate in candidates)
            {
                if (candidate.Definition.Category is FletSyntaxCategory.ExpressionHead
                    or FletSyntaxCategory.Annotation)
                {
                    continue;
                }
                // Member positions only accept forms whose declared contexts include class bodies;
                // the lowering pass re-validates the context precisely (FLET1710).
                if (memberContext &&
                    (candidate.Definition.Contexts & FletSyntaxContexts.ClassBody) == 0)
                {
                    continue;
                }
                if (!IsSecondElementMatch(candidate.Definition))
                    continue;
                statement = ExtensionNestingExceeded()
                    ? SkipUnactivatedExtensionConstruct()
                    : ParseExtensionDeclaration(candidate);
                return true;
            }
        }

        // An identifier or `class` after the word, or the second word of one of its forms (`pool for`): the module
        // means the syntax, not a name of its own that happens to be spelled like it (`pool.submit(x)`).
        if (_extensions.TryGetInactiveKeyword(Current.Text, out FletInactiveKeyword? inactive) &&
            (Peek(1).Kind is SyntaxKind.IdentifierToken or SyntaxKind.ClassKeyword ||
             inactive!.Definitions.Any(definition => definition.Pattern.Count > 1 &&
                 definition.Pattern[1].Kind is FletPatternElementKind.Keyword or FletPatternElementKind.Parentheses &&
                 IsSecondElementMatch(definition))))
        {
            Diagnostics.Report(inactive!.Code, inactive.Message, _source, Current.Span);
            statement = SkipUnactivatedExtensionConstruct();
            return true;
        }

        return false;
    }

    private bool TryParseExtensionExpression(out ExpressionSyntax? expression)
    {
        expression = null;
        if (Current.Kind != SyntaxKind.IdentifierToken || _extensions.IsEmpty)
            return false;
        if (!_extensions.TryGetSyntaxes(Current.Text, out IReadOnlyList<FletActiveSyntax> candidates))
            return false;

        foreach (FletActiveSyntax candidate in candidates)
        {
            if (candidate.Definition.Category != FletSyntaxCategory.ExpressionHead)
                continue;
            if (!IsSecondElementMatch(candidate.Definition))
                continue;
            if (ExtensionNestingExceeded())
            {
                SyntaxToken skipped = NextToken();
                expression = new LiteralExpressionSyntax(new SyntaxToken(SyntaxKind.NullKeyword, skipped.Position, "null"));
                return true;
            }
            SyntaxToken keyword = NextToken();
            List<FletSyntaxCapture> captures = [];
            ParseAllPatternElements(candidate, keyword, captures, out TextSpan fullSpan);
            expression = new ExtensionExpressionSyntax(
                candidate.Definition,
                candidate.FeatureName,
                keyword,
                captures,
                fullSpan);
            return true;
        }
        return false;
    }

    private ExtensionDeclarationSyntax ParseExtensionDeclaration(FletActiveSyntax candidate)
    {
        SyntaxToken keyword = NextToken();
        List<FletSyntaxCapture> captures = [];
        ParseAllPatternElements(candidate, keyword, captures, out TextSpan fullSpan);
        return new ExtensionDeclarationSyntax(
            candidate.Definition,
            candidate.FeatureName,
            keyword,
            captures,
            fullSpan);
    }

    private void ParseAllPatternElements(
        FletActiveSyntax candidate,
        SyntaxToken keyword,
        List<FletSyntaxCapture> captures,
        out TextSpan fullSpan)
    {
        int end = keyword.Span.End;
        _extensionNesting++;
        try
        {
            foreach (FletPatternElement element in candidate.Definition.Pattern.Skip(1))
            {
                if (!ParsePatternElement(candidate, element, captures, ref end))
                    break;
            }
        }
        finally
        {
            _extensionNesting--;
        }
        fullSpan = TextSpan.FromBounds(keyword.Span.Start, Math.Max(end, keyword.Span.End));
    }

    private bool ParsePatternElement(
        FletActiveSyntax candidate,
        FletPatternElement element,
        List<FletSyntaxCapture> captures,
        ref int end)
    {
        switch (element.Kind)
        {
            case FletPatternElementKind.Keyword:
                if (!IsLiteralWord(Current, element.Text!))
                {
                    ReportPatternMismatch(candidate, $"keyword '{element.Text}'");
                    return false;
                }
                end = NextToken().Span.End;
                return true;
            case FletPatternElementKind.Punctuation:
                if (!string.Equals(Current.Text, element.Text, StringComparison.Ordinal))
                {
                    ReportPatternMismatch(candidate, $"'{element.Text}'");
                    return false;
                }
                end = NextToken().Span.End;
                return true;
            case FletPatternElementKind.Identifier:
            {
                SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
                captures.Add(new FletSyntaxCapture(
                    element.Capture!,
                    element.Kind,
                    identifier,
                    identifier.Span));
                end = identifier.Span.End;
                return true;
            }
            case FletPatternElementKind.QualifiedName:
            {
                SyntaxToken first = MatchToken(SyntaxKind.IdentifierToken);
                List<string> segments = [first.Text];
                int nameEnd = first.Span.End;
                while (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
                {
                    NextToken();
                    SyntaxToken segment = NextToken();
                    segments.Add(segment.Text);
                    nameEnd = segment.Span.End;
                }
                captures.Add(new FletSyntaxCapture(
                    element.Capture!,
                    element.Kind,
                    string.Join('.', segments),
                    TextSpan.FromBounds(first.Span.Start, nameEnd)));
                end = nameEnd;
                return true;
            }
            case FletPatternElementKind.TypeReference:
            {
                TypeReferenceSyntax type = ParseTypeReference();
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, type, type.Span));
                end = type.Span.End;
                return true;
            }
            case FletPatternElementKind.ParameterList:
            {
                SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
                List<ParameterSyntax> parameters = ParseParameterList();
                SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
                captures.Add(new FletSyntaxCapture(
                    element.Capture!,
                    element.Kind,
                    parameters,
                    TextSpan.FromBounds(open.Span.Start, close.Span.End)));
                end = close.Span.End;
                return true;
            }
            case FletPatternElementKind.Expression:
            {
                ExpressionSyntax expression = ParseExpression();
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, expression, expression.Span));
                end = expression.Span.End;
                return true;
            }
            case FletPatternElementKind.Statement:
            {
                StatementSyntax statement = ParseStatement();
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, statement, statement.Span));
                end = statement.Span.End;
                return true;
            }
            case FletPatternElementKind.Block:
            {
                SkipSeparators();
                BlockStatementSyntax block = ParseRequiredBlock(candidate.Definition.Id);
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, block, block.Span));
                end = block.Span.End;
                return true;
            }
            case FletPatternElementKind.ClassBody:
            {
                ExtensionClassBodyCapture body = ParseExtensionClassBody();
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, body, body.Span));
                end = body.Span.End;
                return true;
            }
            case FletPatternElementKind.MemberDeclaration:
            {
                StatementSyntax member = ParseClassMember();
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, member, member.Span));
                end = member.Span.End;
                return true;
            }
            case FletPatternElementKind.Tokens:
            {
                // Braces balanced, nothing parsed: the text goes to a froglet lowering, which has its own grammar.
                SyntaxToken open = MatchToken(SyntaxKind.OpenBraceToken);
                int depth = 1;
                int closeEnd = open.Span.End;
                while (depth > 0 && Current.Kind != SyntaxKind.EndOfFileToken)
                {
                    if (Current.Kind == SyntaxKind.OpenBraceToken)
                        depth++;
                    else if (Current.Kind == SyntaxKind.CloseBraceToken)
                        depth--;
                    closeEnd = NextToken().Span.End;
                }
                if (depth > 0)
                {
                    ReportPatternMismatch(candidate, "a closing '}'");
                    return false;
                }
                TextSpan span = TextSpan.FromBounds(open.Span.Start, closeEnd);
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, _source.GetText(span), span));
                end = closeEnd;
                return true;
            }
            case FletPatternElementKind.Parentheses:
            {
                // Parentheses balanced, nothing parsed, as Tokens does with braces.
                if (!IsParenthesesMatchAt(element, 0))
                {
                    ReportPatternMismatch(candidate, element.Text is null
                        ? "'(' and its closing ')'"
                        : $"'( … )' followed by {string.Join(" or ", element.Text.Split(' ').Select(word => $"'{word}'"))}");
                    return false;
                }
                SyntaxToken open = NextToken();
                int depth = 1;
                int closeEnd = open.Span.End;
                while (depth > 0)
                {
                    if (Current.Kind == SyntaxKind.OpenParenthesisToken)
                        depth++;
                    else if (Current.Kind == SyntaxKind.CloseParenthesisToken)
                        depth--;
                    closeEnd = NextToken().Span.End;
                }
                TextSpan span = TextSpan.FromBounds(open.Span.Start, closeEnd);
                captures.Add(new FletSyntaxCapture(element.Capture!, element.Kind, _source.GetText(span), span));
                end = closeEnd;
                return true;
            }
            case FletPatternElementKind.Optional:
            {
                if (!IsElementStartMatch(element.Elements![0]))
                    return true;
                foreach (FletPatternElement child in element.Elements!)
                {
                    if (!ParsePatternElement(candidate, child, captures, ref end))
                        return false;
                }
                return true;
            }
            case FletPatternElementKind.Repeat:
            {
                int count = 0;
                while (count < element.MaxCount && IsElementStartMatch(element.Elements![0]))
                {
                    int iterationStart = TokenIndex;
                    foreach (FletPatternElement child in element.Elements!)
                    {
                        if (!ParsePatternElement(candidate, child, captures, ref end))
                            return false;
                    }
                    count++;
                    // An iteration that consumed nothing would match the same tokens again, maxCount times, and nested
                    // repeats would multiply that: progress is required, so the work stays linear in the tokens.
                    if (TokenIndex == iterationStart)
                        break;
                    if (element.Separator is not null)
                    {
                        if (!string.Equals(Current.Text, element.Separator, StringComparison.Ordinal))
                            break;
                        end = NextToken().Span.End;
                    }
                }
                return true;
            }
            case FletPatternElementKind.Choice:
            {
                foreach (FletPatternElement alternative in element.Elements!)
                {
                    if (!IsElementStartMatch(alternative))
                        continue;
                    return ParsePatternElement(candidate, alternative, captures, ref end);
                }
                ReportPatternMismatch(candidate, "one of the declared alternatives");
                return false;
            }
            default:
                ReportPatternMismatch(candidate, element.Kind.ToString());
                return false;
        }
    }

    /// <summary>Parses a `{ members }` class body reusing the standard member grammar.</summary>
    private ExtensionClassBodyCapture ParseExtensionClassBody()
    {
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<StatementSyntax> members = ParseClassBodyMembers();
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new ExtensionClassBodyCapture(openBrace, members, closeBrace);
    }

    private AnnotationStatementSyntax ParseAnnotationStatement()
    {
        SyntaxToken atToken = MatchToken(SyntaxKind.AtToken);
        List<SyntaxToken> pathSegments = [MatchToken(SyntaxKind.IdentifierToken)];
        while (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
        {
            NextToken();
            pathSegments.Add(NextToken());
        }

        SyntaxToken? openParenthesis = null;
        SyntaxToken? closeParenthesis = null;
        List<AnnotationArgumentSyntax> arguments = [];
        if (Current.Kind == SyntaxKind.OpenParenthesisToken)
        {
            openParenthesis = NextToken();
            // The built-in annotations take their first argument by position: @allow(FLET2801, reason: "…") and
            // @symbol("geo_area_of_circle"), the C symbol frog build --lib exports a declaration as.
            string qualified = string.Join('.', pathSegments.Select(segment => segment.Text));
            if (qualified is "platform" or "target")
            {
                // @platform(ios, android): platform names by position (FROGLET_SPEC.md §15.4.5); each becomes an
                // argument whose name is the platform's token, checked against §15.4.1 by the platform selector.
                while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
                {
                    SyntaxToken platformName = MatchToken(SyntaxKind.IdentifierToken);
                    arguments.Add(new AnnotationArgumentSyntax(
                        platformName,
                        new SyntaxToken(SyntaxKind.EqualsToken, platformName.Span.Start, string.Empty),
                        new NameExpressionSyntax(platformName)));
                    if (Current.Kind != SyntaxKind.CommaToken)
                        break;
                    NextToken();
                }
                return new AnnotationStatementSyntax(
                    atToken,
                    pathSegments,
                    openParenthesis,
                    arguments,
                    MatchToken(SyntaxKind.CloseParenthesisToken));
            }
            if (qualified == "allow" || (qualified == "symbol" && Current.Kind != SyntaxKind.CloseParenthesisToken))
            {
                ExpressionSyntax code = ParseExpression();
                SyntaxToken codeName = new(SyntaxKind.IdentifierToken, code.Span.Start, qualified == "allow" ? "code" : "name");
                SyntaxToken codeEquals = new(SyntaxKind.EqualsToken, code.Span.Start, string.Empty);
                arguments.Add(new AnnotationArgumentSyntax(codeName, codeEquals, code));
                if (Current.Kind == SyntaxKind.CommaToken)
                    NextToken();
            }

            while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
            {
                SyntaxToken name = MatchToken(SyntaxKind.IdentifierToken);
                SyntaxToken separator = Current.Kind is SyntaxKind.ColonToken or SyntaxKind.EqualsToken
                    ? NextToken()
                    : MatchToken(SyntaxKind.EqualsToken);
                ExpressionSyntax value = ParseExpression();
                arguments.Add(new AnnotationArgumentSyntax(name, separator, value));
                if (Current.Kind != SyntaxKind.CommaToken)
                    break;
                NextToken();
            }
            closeParenthesis = MatchToken(SyntaxKind.CloseParenthesisToken);
        }

        return new AnnotationStatementSyntax(
            atToken,
            pathSegments,
            openParenthesis,
            arguments,
            closeParenthesis);
    }

    private bool IsSecondElementMatch(FletSyntaxExtension definition)
    {
        if (definition.Pattern.Count < 2)
            return true;
        return IsElementStartMatchAt(definition.Pattern[1], 1);
    }

    private bool IsElementStartMatch(FletPatternElement element) => IsElementStartMatchAt(element, 0);

    private bool IsElementStartMatchAt(FletPatternElement element, int offset) => element.Kind switch
    {
        FletPatternElementKind.Keyword => IsLiteralWord(Peek(offset), element.Text!),
        FletPatternElementKind.Punctuation =>
            string.Equals(Peek(offset).Text, element.Text, StringComparison.Ordinal),
        FletPatternElementKind.Identifier or FletPatternElementKind.QualifiedName or
            FletPatternElementKind.TypeReference =>
            Peek(offset).Kind == SyntaxKind.IdentifierToken,
        FletPatternElementKind.ParameterList => Peek(offset).Kind == SyntaxKind.OpenParenthesisToken,
        FletPatternElementKind.Block or FletPatternElementKind.ClassBody or FletPatternElementKind.Tokens =>
            Peek(offset).Kind == SyntaxKind.OpenBraceToken,
        FletPatternElementKind.Parentheses => IsParenthesesMatchAt(element, offset),
        FletPatternElementKind.Optional or FletPatternElementKind.Repeat or FletPatternElementKind.Choice =>
            element.Elements is { Count: > 0 } && IsElementStartMatchAt(element.Elements[0], offset),
        _ => true
    };

    /// <summary>
    /// '(' at <paramref name="offset"/>, its balancing ')', and after it one of the element's words when it names any:
    /// a lookahead, so that a call spelled like the syntax (<c>pool(3)</c>) stays a call.
    /// </summary>
    private bool IsParenthesesMatchAt(FletPatternElement element, int offset)
    {
        if (Peek(offset).Kind != SyntaxKind.OpenParenthesisToken)
            return false;
        int depth = 0;
        for (int index = offset; ; index++)
        {
            SyntaxToken token = Peek(index);
            if (token.Kind == SyntaxKind.EndOfFileToken)
                return false;
            if (token.Kind == SyntaxKind.OpenParenthesisToken)
                depth++;
            else if (token.Kind == SyntaxKind.CloseParenthesisToken && --depth == 0)
            {
                if (element.Text is null)
                    return true;
                SyntaxToken next = Peek(index + 1);
                return element.Text.Split(' ').Any(word => IsLiteralWord(next, word));
            }
        }
    }

    private static bool IsLiteralWord(SyntaxToken token, string text) =>
        string.Equals(token.Text, text, StringComparison.Ordinal) &&
        (token.Kind == SyntaxKind.IdentifierToken ||
         SyntaxFacts.GetKeywordKind(text) == token.Kind);

    private void ReportPatternMismatch(FletActiveSyntax candidate, string expected)
    {
        Diagnostics.Report(
            "FLET1718",
            $"Syntax '{candidate.Definition.Id}' from feature '{candidate.FeatureName}' expects " +
            $"{expected} here.",
            _source,
            Current.Span);
    }

    /// <summary>
    /// Skips one unactivated extension construct (including a balanced brace body) so one missing
    /// `use` activation produces one diagnostic instead of a cascade of parse errors.
    /// </summary>
    private StatementSyntax SkipUnactivatedExtensionConstruct()
    {
        SyntaxToken keyword = NextToken();
        int braceDepth = 0;
        while (Current.Kind != SyntaxKind.EndOfFileToken)
        {
            if (Current.Kind == SyntaxKind.OpenBraceToken)
            {
                braceDepth++;
            }
            else if (Current.Kind == SyntaxKind.CloseBraceToken)
            {
                braceDepth--;
                if (braceDepth <= 0)
                {
                    NextToken();
                    break;
                }
            }
            else if (braceDepth == 0 &&
                     Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            {
                break;
            }
            NextToken();
        }

        SyntaxToken nullToken = new(SyntaxKind.NullKeyword, keyword.Position, "null");
        return new ExpressionStatementSyntax(new LiteralExpressionSyntax(nullToken));
    }
}
