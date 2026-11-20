using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>Record field patterns in match arms (Froglet 0.2, phase A7): <c>Person { name, age: 37 }</c>.</summary>
internal sealed partial class Parser
{
    /// <summary>A record pattern starts with a type name, optionally qualified, directly followed by a brace.</summary>
    private bool IsRecordPatternStart() =>
        Current.Kind == SyntaxKind.IdentifierToken &&
        (Peek(1).Kind == SyntaxKind.OpenBraceToken ||
         Peek(1).Kind == SyntaxKind.DotToken && Peek(2).Kind == SyntaxKind.IdentifierToken &&
         Peek(3).Kind == SyntaxKind.OpenBraceToken);

    /// <summary>The token length of a record pattern at <paramref name="offset"/>, or 0 if there is none.</summary>
    private int GetRecordPatternTokenLength(int offset)
    {
        if (Peek(offset).Kind != SyntaxKind.IdentifierToken)
            return 0;
        int length = 1;
        if (Peek(offset + 1).Kind == SyntaxKind.DotToken && Peek(offset + 2).Kind == SyntaxKind.IdentifierToken)
            length = 3;
        if (Peek(offset + length).Kind != SyntaxKind.OpenBraceToken)
            return 0;
        int depth = 0;
        do
        {
            SyntaxKind kind = Peek(offset + length++).Kind;
            if (kind == SyntaxKind.EndOfFileToken)
                return 0;
            if (kind == SyntaxKind.OpenBraceToken)
                depth++;
            else if (kind == SyntaxKind.CloseBraceToken)
                depth--;
        } while (depth > 0);
        return length;
    }

    private RecordPatternSyntax ParseRecordPattern()
    {
        List<SyntaxToken> typePath = [MatchToken(SyntaxKind.IdentifierToken)];
        if (Current.Kind == SyntaxKind.DotToken)
        {
            NextToken();
            typePath.Add(MatchToken(SyntaxKind.IdentifierToken));
        }
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<RecordFieldPatternSyntax> fields = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            int start = _position;
            SyntaxToken fieldName = MatchToken(SyntaxKind.IdentifierToken);
            SyntaxToken? colon = null;
            MatchPatternSyntax? pattern = null;
            if (Current.Kind == SyntaxKind.ColonToken)
            {
                colon = NextToken();
                SkipLineBreaks();
                pattern = ParseNestedMatchPattern();
            }
            fields.Add(new RecordFieldPatternSyntax(fieldName, colon, pattern));
            SkipLineBreaks();
            if (Current.Kind == SyntaxKind.CommaToken)
            {
                NextToken();
                SkipSeparators();
            }
            else if (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
            {
                Diagnostics.Report("FLET1112", "Expected ',' or '}' between record pattern fields.", _source,
                    Current.Span);
                if (_position == start)
                    NextToken();
            }
        }
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return new RecordPatternSyntax(typePath, openBrace, fields, closeBrace);
    }
}
