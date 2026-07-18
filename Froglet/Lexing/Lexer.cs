using System.Globalization;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Lexing;

public sealed class Lexer
{
    private readonly SourceText _source;
    private int _position;

    public Lexer(SourceText source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public DiagnosticBag Diagnostics { get; } = new();

    private char Current => Peek(0);

    private char Peek(int offset)
    {
        int index = _position + offset;
        return index >= _source.Length ? '\0' : _source[index];
    }

    public SyntaxToken Lex()
    {
        SkipTrivia();

        int start = _position;

        if (Current == '\0')
            return new SyntaxToken(SyntaxKind.EndOfFileToken, _position, string.Empty);

        if (Current is '\r' or '\n')
        {
            if (Current == '\r' && Peek(1) == '\n')
                _position += 2;
            else
                _position++;

            return Token(SyntaxKind.NewLineToken, start);
        }

        if (char.IsDigit(Current))
            return LexNumber();

        if (Current == '"')
            return LexString();

        if (char.IsLetter(Current) || Current == '_')
        {
            while (char.IsLetterOrDigit(Current) || Current == '_')
                _position++;

            string text = _source.GetText(TextSpan.FromBounds(start, _position));
            SyntaxKind kind = SyntaxFacts.GetKeywordKind(text);
            object? value = kind switch
            {
                SyntaxKind.TrueKeyword => true,
                SyntaxKind.FalseKeyword => false,
                _ => null
            };
            return new SyntaxToken(kind, start, text, value);
        }

        return LexPunctuation(start);
    }

    public IReadOnlyList<SyntaxToken> LexAll()
    {
        List<SyntaxToken> tokens = [];
        SyntaxToken token;

        do
        {
            token = Lex();
            tokens.Add(token);
        } while (token.Kind != SyntaxKind.EndOfFileToken);

        return tokens;
    }

    private SyntaxToken LexNumber()
    {
        int start = _position;
        bool hasDecimalPoint = false;

        while (char.IsDigit(Current) || (!hasDecimalPoint && Current == '.' && char.IsDigit(Peek(1))))
        {
            if (Current == '.')
                hasDecimalPoint = true;
            _position++;
        }

        string text = _source.GetText(TextSpan.FromBounds(start, _position));
        if (hasDecimalPoint)
        {
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double floatValue))
                return new SyntaxToken(SyntaxKind.NumberToken, start, text, floatValue);
        }
        else if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integerValue))
        {
            return new SyntaxToken(SyntaxKind.NumberToken, start, text, integerValue);
        }

        Diagnostics.Report("FLET1002", $"Invalid numeric literal '{text}'.", _source,
            TextSpan.FromBounds(start, _position));
        return new SyntaxToken(SyntaxKind.NumberToken, start, text, 0L);
    }

    private SyntaxToken LexString()
    {
        int start = _position++;
        StringBuilder value = new();
        bool terminated = false;

        while (Current != '\0' && Current is not '\r' and not '\n')
        {
            if (Current == '"')
            {
                _position++;
                terminated = true;
                break;
            }

            if (Current == '\\')
            {
                _position++;
                char escaped = Current switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '"' => '"',
                    '\\' => '\\',
                    _ => '\0'
                };

                if (escaped == '\0')
                {
                    int escapeLength = Current == '\0' ? 1 : 2;
                    string message = Current == '\0'
                        ? "Unterminated escape sequence."
                        : $"Unknown escape sequence '\\{Current}'.";
                    Diagnostics.Report("FLET1003", message, _source,
                        new TextSpan(Math.Max(start, _position - 1), escapeLength));
                    if (Current != '\0')
                        value.Append(Current);
                }
                else
                {
                    value.Append(escaped);
                }

                if (Current != '\0')
                    _position++;
                continue;
            }

            value.Append(Current);
            _position++;
        }

        if (!terminated)
        {
            Diagnostics.Report("FLET1004", "Unterminated string literal.", _source,
                TextSpan.FromBounds(start, _position));
        }

        string text = _source.GetText(TextSpan.FromBounds(start, _position));
        return new SyntaxToken(SyntaxKind.StringToken, start, text, value.ToString());
    }

    private SyntaxToken LexPunctuation(int start)
    {
        SyntaxKind kind;
        switch (Current)
        {
            case '?' when Peek(1) == '?' && Peek(2) == '=':
                kind = SyntaxKind.QuestionQuestionEqualsToken;
                _position += 3;
                break;
            case '?' when Peek(1) == '?':
                kind = SyntaxKind.QuestionQuestionToken;
                _position += 2;
                break;
            case '?' when Peek(1) == '.':
                kind = SyntaxKind.QuestionDotToken;
                _position += 2;
                break;
            case '+' when Peek(1) == '=':
                kind = SyntaxKind.PlusEqualsToken;
                _position += 2;
                break;
            case '-' when Peek(1) == '=':
                kind = SyntaxKind.MinusEqualsToken;
                _position += 2;
                break;
            case '*' when Peek(1) == '=':
                kind = SyntaxKind.StarEqualsToken;
                _position += 2;
                break;
            case '/' when Peek(1) == '=':
                kind = SyntaxKind.SlashEqualsToken;
                _position += 2;
                break;
            case '%' when Peek(1) == '=':
                kind = SyntaxKind.PercentEqualsToken;
                _position += 2;
                break;
            case '=' when Peek(1) == '=':
                kind = SyntaxKind.EqualsEqualsToken;
                _position += 2;
                break;
            case '!' when Peek(1) == '=':
                kind = SyntaxKind.BangEqualsToken;
                _position += 2;
                break;
            case '<' when Peek(1) == '=':
                kind = SyntaxKind.LessOrEqualsToken;
                _position += 2;
                break;
            case '>' when Peek(1) == '=':
                kind = SyntaxKind.GreaterOrEqualsToken;
                _position += 2;
                break;
            case '&' when Peek(1) == '&':
                kind = SyntaxKind.AmpersandAmpersandToken;
                _position += 2;
                break;
            case '|' when Peek(1) == '|':
                kind = SyntaxKind.PipePipeToken;
                _position += 2;
                break;
            case '.' when Peek(1) == '.':
                kind = SyntaxKind.DotDotToken;
                _position += 2;
                break;
            default:
                kind = Current switch
                {
                    '+' => SyntaxKind.PlusToken,
                    '-' => SyntaxKind.MinusToken,
                    '*' => SyntaxKind.StarToken,
                    '/' => SyntaxKind.SlashToken,
                    '%' => SyntaxKind.PercentToken,
                    '!' => SyntaxKind.BangToken,
                    '?' => SyntaxKind.QuestionToken,
                    '=' => SyntaxKind.EqualsToken,
                    '<' => SyntaxKind.LessToken,
                    '>' => SyntaxKind.GreaterToken,
                    '(' => SyntaxKind.OpenParenthesisToken,
                    ')' => SyntaxKind.CloseParenthesisToken,
                    '{' => SyntaxKind.OpenBraceToken,
                    '}' => SyntaxKind.CloseBraceToken,
                    '[' => SyntaxKind.OpenBracketToken,
                    ']' => SyntaxKind.CloseBracketToken,
                    '.' => SyntaxKind.DotToken,
                    ':' => SyntaxKind.ColonToken,
                    ',' => SyntaxKind.CommaToken,
                    ';' => SyntaxKind.SemicolonToken,
                    '@' => SyntaxKind.AtToken,
                    _ => SyntaxKind.BadToken
                };
                _position++;
                break;
        }

        SyntaxToken token = Token(kind, start);
        if (kind == SyntaxKind.BadToken)
        {
            Diagnostics.Report("FLET1001", $"Unexpected character '{token.Text}'.", _source, token.Span);
        }

        return token;
    }

    private SyntaxToken Token(SyntaxKind kind, int start)
    {
        string text = _source.GetText(TextSpan.FromBounds(start, _position));
        return new SyntaxToken(kind, start, text);
    }

    private void SkipTrivia()
    {
        while (true)
        {
            while (Current is ' ' or '\t' or '\f')
                _position++;

            if (Current == '/' && Peek(1) == '/')
            {
                _position += 2;
                while (Current != '\0' && Current is not '\r' and not '\n')
                    _position++;
                continue;
            }

            if (Current == '/' && Peek(1) == '*')
            {
                int start = _position;
                _position += 2;
                while (Current != '\0' && !(Current == '*' && Peek(1) == '/'))
                    _position++;

                if (Current == '\0')
                {
                    Diagnostics.Report("FLET1005", "Unterminated multi-line comment.", _source,
                        TextSpan.FromBounds(start, _position));
                    return;
                }

                _position += 2;
                continue;
            }

            return;
        }
    }
}
