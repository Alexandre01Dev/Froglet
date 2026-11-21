using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>
/// Line continuation: where a line break cannot end a statement, it is read as whitespace, so a long expression or
/// argument list can be laid out over several lines.
/// </summary>
/// <remarks>
/// Only places where the grammar still needs a token qualify, which keeps a line break meaningful everywhere else
/// and leaves error recovery unchanged: after a binary operator (its right operand must follow), after the
/// <c>(</c> of a call and after the <c>,</c> between arguments. Before <c>,</c> or <c>)</c> a break is skipped only
/// when one of those actually follows, so a call left unclosed still stops at the end of its line. A line that
/// starts with an operator is not a continuation: <c>a</c> then <c>- b</c> on the next line are two statements.
/// </remarks>
internal sealed partial class Parser
{
    /// <summary>Skips the line breaks after a binary operator, whose right operand must follow.</summary>
    private void SkipLineBreaksAfterBinaryOperator() => SkipLineBreaks();

    /// <summary>
    /// Parses a call's arguments, from just after its <c>(</c> to just before its <c>)</c>, allowing a line break
    /// after <c>(</c>, around each <c>,</c> and before <c>)</c>.
    /// </summary>
    private List<ExpressionSyntax> ParseCallArgumentList()
    {
        List<ExpressionSyntax> arguments = [];
        SkipLineBreaks();
        while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
        {
            arguments.Add(ParseCallArgument());
            SkipLineBreaksBeforeArgumentSeparator();
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            NextToken();
            SkipLineBreaks();
        }

        return arguments;
    }

    private void SkipLineBreaksBeforeArgumentSeparator()
    {
        int offset = 0;
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
            offset++;
        if (offset > 0 && Peek(offset).Kind is SyntaxKind.CommaToken or SyntaxKind.CloseParenthesisToken)
        {
            for (int index = 0; index < offset; index++)
                NextToken();
        }
    }
}
