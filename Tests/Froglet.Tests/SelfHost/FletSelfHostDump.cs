using System.Collections;
using System.Globalization;
using System.Reflection;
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

    /// <summary>
    /// The tree of <paramref name="text"/> (SyntaxTree.Parse), then its diagnostics: each node is
    /// <c>&lt;Class&gt; &lt;Kind&gt; &lt;start&gt; &lt;length&gt;</c>, then one line per public property, found by the same walk as
    /// SyntaxNodeChildren (base classes first, DeclaredOnly public instance properties, Kind and Span left out).
    /// </summary>
    public static string Parse(string text, string filePath)
    {
        SyntaxTree tree = SyntaxTree.Parse(text, filePath);
        FletSelfHostDump dump = new();
        dump.Node(tree.Root);
        foreach (Diagnostic diagnostic in tree.Diagnostics)
            dump.Diagnostic(diagnostic);
        return dump.ToString();
    }

    public void Node(SyntaxNode node)
    {
        Froglet.Text.TextSpan span = node.Span;
        Line($"{node.GetType().Name} {node.Kind} {span.Start} {span.Length}");
        _indent++;
        foreach (PropertyInfo property in NodeProperties(node.GetType()))
        {
            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (TargetInvocationException exception)
            {
                Line($"{property.Name}: !throws {(exception.InnerException ?? exception).GetType().Name}");
                continue;
            }
            NodeValue(property.Name + ": ", value, isItem: false);
        }
        _indent--;
    }

    private static IEnumerable<PropertyInfo> NodeProperties(Type type)
    {
        List<Type> levels = [];
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
            levels.Add(current);
        levels.Reverse();

        foreach (Type level in levels)
        {
            foreach (PropertyInfo property in level.GetProperties(
                         BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.GetIndexParameters().Length > 0 || property.GetMethod is null)
                    continue;
                if (property.Name is nameof(SyntaxNode.Kind) or nameof(SyntaxNode.Span))
                    continue;
                yield return property;
            }
        }
    }

    /// <summary>One property (<paramref name="prefix"/> is <c>Name: </c>) or one list item (no prefix).</summary>
    private void NodeValue(string prefix, object? value, bool isItem)
    {
        switch (value)
        {
            case null:
                Line(prefix + "null");
                return;
            case SyntaxNode node when isItem:
                Node(node);
                return;
            case SyntaxNode node:
                Line(prefix + "node");
                _indent++;
                Node(node);
                _indent--;
                return;
            case SyntaxToken token:
                Line(prefix + $"tok {token.Kind} {token.Position} {token.Text.Length} {Quote(token.Text)} {Value(token.Value)}");
                return;
            case string text:
                Line(prefix + "s:" + Quote(text));
                return;
            case bool flag:
                Line(prefix + "b:" + (flag ? "true" : "false"));
                return;
            case int or long:
                Line(prefix + "i:" + Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            case double number:
                Line(prefix + "f:" + FormatFloat(number));
                return;
            case Enum member:
                Line(prefix + "e:" + member);
                return;
            case IEnumerable sequence:
                List<object?> items = [.. sequence.Cast<object?>()];
                Line(prefix + $"list {items.Count}");
                _indent++;
                foreach (object? item in items)
                    NodeValue("", item, isItem: true);
                _indent--;
                return;
            default:
                Line(prefix + "?" + value.GetType().Name);
                return;
        }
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
