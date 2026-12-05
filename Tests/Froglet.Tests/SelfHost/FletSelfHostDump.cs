using System.Globalization;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.Syntax;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The canonical dumps of the C# front end that the self-hosted compiler (Tools/FletSelfHost) prints too, in
/// Tools/FletSelfHost/Dump: one line per token, node or diagnostic, so that two dumps are equal exactly when the two
/// compilers agree.
/// </summary>
internal sealed class FletSelfHostDump
{
    private readonly StringBuilder _builder = new();
    private int _indent;

    public override string ToString() => _builder.ToString();

    public static string Lex(string text, string filePath)
    {
        Lexer lexer = new(Froglet.Text.SourceText.From(text, filePath));
        IReadOnlyList<SyntaxToken> tokens = lexer.LexAll();
        FletSelfHostDump dump = new();
        foreach (SyntaxToken token in tokens)
            dump.Token(token);
        foreach (Diagnostic diagnostic in lexer.Diagnostics)
            dump.Diagnostic(diagnostic);
        return dump.ToString();
    }

    public static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n")
            .Replace("\t", "\\t") + "\"";

    /// <summary>A Float as Froglet's <c>str</c> writes it.</summary>
    public static string FormatFloat(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public void Line(string text)
    {
        for (int i = 0; i < _indent; i++)
            _builder.Append("  ");
        _builder.Append(text).Append('\n');
    }

    public static string Value(object? value) => value switch
    {
        null => "-",
        bool flag => "b:" + (flag ? "true" : "false"),
        long integer => "i:" + integer.ToString(CultureInfo.InvariantCulture),
        double number => "f:" + FormatFloat(number),
        string text => "s:" + Quote(text),
        UnitLiteralTokenValue unit => "u:" + FormatFloat(unit.OriginalValue) + "|" + unit.Unit + "|" +
            FormatFloat(unit.NormalizedValue) + "|" + unit.Dimension,
        InterpolatedStringTokenValue => "interp",
        _ => "?" + value.GetType().Name
    };

    public void Token(SyntaxToken token)
    {
        Line($"{token.Kind} {token.Position} {token.Text.Length} {Quote(token.Text)} {Value(token.Value)}");
        if (token.Value is not InterpolatedStringTokenValue interpolated)
            return;

        _indent++;
        foreach (InterpolatedStringTokenPart part in interpolated.Parts)
        {
            switch (part)
            {
                case InterpolatedStringTextTokenPart text:
                    Line($"text {text.Span.Start} {text.Span.Length} {Quote(text.Value)}");
                    break;
                case InterpolatedStringExpressionTokenPart expression:
                    Line($"expr {expression.Span.Start} {expression.Span.Length} {expression.ExpressionSpan.Start} " +
                         $"{expression.ExpressionSpan.Length}");
                    _indent++;
                    foreach (SyntaxToken inner in expression.Tokens)
                        Token(inner);
                    _indent--;
                    break;
            }
        }
        _indent--;
    }

    public void Diagnostic(Diagnostic diagnostic) =>
        Line($"diag {diagnostic.Code} {diagnostic.Span.Start} {diagnostic.Span.Length} " +
             $"{diagnostic.Position.Line}:{diagnostic.Position.Column} {Quote(diagnostic.Message)}");
}
