using System.Globalization;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Lexing;

public sealed partial class Lexer
{
    /// <summary>
    /// How many string interpolations may nest inside each other (<c>"${ "${ ... }" }"</c>). Each level is lexed by a
    /// lexer of its own, called from the one around it, so without a bound a crafted string exhausts the stack and
    /// kills the process; and each level lexes what it holds twice (to find its closing brace, then for its tokens),
    /// so the work doubles per level. Deeper nesting is FLET1007. Real code nests two or three levels.
    /// </summary>
    internal const int MaxInterpolationDepth = 8;

    private readonly SourceText _source;
    private readonly int _limit;
    private readonly int _interpolationDepth;
    private int _position;

    public Lexer(SourceText source) : this(source, 0, source?.Length ?? 0)
    {
    }

    /// <summary>Lexes <paramref name="source"/> from <paramref name="start"/> to <paramref name="limit"/>; token positions stay those of the whole text.</summary>
    public Lexer(SourceText source, int start, int limit) : this(source, start, limit, 0)
    {
    }

    /// <summary>A lexer for text inside <paramref name="interpolationDepth"/> string interpolations.</summary>
    private Lexer(SourceText source, int start, int limit, int interpolationDepth)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        if (start < 0 || limit < start || limit > source.Length)
            throw new ArgumentOutOfRangeException(nameof(start));

        _position = start;
        _limit = limit;
        _interpolationDepth = interpolationDepth;
        if (start == 0 && limit == source.Length && IsMarkupFile(source.FilePath))
            EnableMarkup(null);
    }

    public DiagnosticBag Diagnostics { get; } = new();

    private char Current => Peek(0);

    private char Peek(int offset)
    {
        int index = _position + offset;
        return index >= _limit ? '\0' : _source[index];
    }

    public SyntaxToken Lex()
    {
        SyntaxToken token = _pending.Count > 0 ? _pending.Dequeue() : LexCore();
        if (token.Kind != SyntaxKind.NewLineToken)
            _previousKind = token.Kind;
        _previousRawKind = token.Kind;
        return token;
    }

    private SyntaxToken LexCore()
    {
        SkipTrivia();

        int start = _position;

        if (Current == '\0')
        {
            if (TryQueueUiInclude())
                return _pending.Dequeue();
            return new SyntaxToken(SyntaxKind.EndOfFileToken, _position, string.Empty);
        }

        if (IsMarkupStart())
        {
            LexMarkup();
            return _pending.Dequeue();
        }

        if (_markup && TryLexUiStatement())
            return _pending.Dequeue();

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

        int numericEnd = _position;
        string numberText = _source.GetText(TextSpan.FromBounds(start, numericEnd));
        bool hasUnit = TryGetUnitSuffix(out string unit, out UnitLiteralDimension dimension);
        if (hasUnit)
            _position += unit.Length;

        if (hasDecimalPoint)
        {
            if (double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out double floatValue) &&
                double.IsFinite(floatValue))
            {
                return CreateNumericToken(start, numberText, hasUnit, unit, dimension, floatValue);
            }
        }
        else if (long.TryParse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integerValue))
        {
            return CreateNumericToken(start, numberText, hasUnit, unit, dimension, integerValue);
        }

        string text = _source.GetText(TextSpan.FromBounds(start, _position));
        Diagnostics.Report("FLET1002", $"Invalid numeric literal '{text}'.", _source,
            TextSpan.FromBounds(start, _position));
        return new SyntaxToken(SyntaxKind.NumberToken, start, text, 0L);
    }

    private SyntaxToken CreateNumericToken(
        int start,
        string numberText,
        bool hasUnit,
        string unit,
        UnitLiteralDimension dimension,
        double originalValue)
    {
        if (!hasUnit)
        {
            if (numberText.Contains('.'))
                return new SyntaxToken(SyntaxKind.NumberToken, start, numberText, originalValue);

            long integerValue = long.Parse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture);
            return new SyntaxToken(SyntaxKind.NumberToken, start, numberText, integerValue);
        }

        double normalizedValue = dimension switch
        {
            UnitLiteralDimension.Duration when unit == "ms" => originalValue / 1000d,
            UnitLiteralDimension.Duration when unit == "min" => originalValue * 60d,
            UnitLiteralDimension.Duration => originalValue,
            UnitLiteralDimension.Angle when unit == "deg" => originalValue * (Math.PI / 180d),
            UnitLiteralDimension.Angle when unit == "turn" => originalValue * (Math.PI * 2d),
            UnitLiteralDimension.Angle => originalValue,
            _ => originalValue
        };
        string text = _source.GetText(TextSpan.FromBounds(start, _position));
        if (!double.IsFinite(normalizedValue))
        {
            Diagnostics.Report("FLET1002", $"Invalid numeric literal '{text}': normalized value is out of range.",
                _source, TextSpan.FromBounds(start, _position));
            normalizedValue = 0;
        }

        return new SyntaxToken(
            SyntaxKind.UnitNumberToken,
            start,
            text,
            new UnitLiteralTokenValue(originalValue, unit, normalizedValue, dimension));
    }

    private bool TryGetUnitSuffix(out string unit, out UnitLiteralDimension dimension)
    {
        string? candidate = Current switch
        {
            't' => "turn",
            'r' when Peek(1) == 'e' => "rem",
            'r' => "rad",
            'd' => "deg",
            'm' when Peek(1) == 'i' => "min",
            'm' => "ms",
            'v' when Peek(1) == 'w' => "vw",
            'v' => "vh",
            'p' => "px",
            'e' => "em",
            'f' => "fr",
            's' => "s",
            _ => null
        };
        if (candidate is not null && MatchesAtPosition(candidate) &&
            !IsIdentifierContinuation(Peek(candidate.Length)))
        {
            unit = candidate;
            dimension = candidate switch
            {
                "px" or "em" or "rem" or "vw" or "vh" or "fr" => UnitLiteralDimension.Length,
                "ms" or "s" or "min" => UnitLiteralDimension.Duration,
                "deg" or "rad" or "turn" => UnitLiteralDimension.Angle,
                _ => throw new InvalidOperationException($"Unknown unit suffix '{candidate}'.")
            };
            return true;
        }

        if (Current == '%')
        {
            char following = Peek(1);
            if (!char.IsDigit(following) && !char.IsLetter(following) && following != '_' && following != '(')
            {
                unit = "%";
                dimension = UnitLiteralDimension.Length;
                return true;
            }
        }

        unit = string.Empty;
        dimension = default;
        return false;
    }

    private bool MatchesAtPosition(string text)
    {
        if (_position + text.Length > _limit)
            return false;

        for (int index = 0; index < text.Length; index++)
        {
            if (_source[_position + index] != text[index])
                return false;
        }

        return true;
    }

    private static bool IsIdentifierContinuation(char character) =>
        char.IsLetterOrDigit(character) || character == '_';

    private SyntaxToken LexString()
    {
        int start = _position++;
        int textStart = _position;
        StringBuilder textValue = new();
        List<InterpolatedStringTokenPart> parts = [];
        bool isInterpolated = false;
        bool terminated = false;
        bool interpolationTerminated = true;

        while (Current != '\0' && Current is not '\r' and not '\n')
        {
            if (Current == '"')
            {
                if (isInterpolated)
                    FlushTextPart();
                _position++;
                terminated = true;
                break;
            }

            if (Current == '$' && Peek(1) == '{')
            {
                isInterpolated = true;
                FlushTextPart();
                int interpolationStart = _position;
                _position += 2;
                int expressionStart = _position;
                bool tooDeep = _interpolationDepth >= MaxInterpolationDepth;
                int closeBrace = tooDeep ? -1 : FindInterpolationCloseBrace(expressionStart);
                if (closeBrace < 0)
                {
                    // Too deep, the rest is given up as an unterminated interpolation would be: no lexer is made
                    // for it, and the levels around report FLET1006 as they find no closing brace.
                    Diagnostics.Report(
                        tooDeep ? "FLET1007" : "FLET1006",
                        tooDeep
                            ? $"String interpolations nest more than {MaxInterpolationDepth} levels deep."
                            : "Unterminated string interpolation; expected '}'.",
                        _source,
                        new TextSpan(interpolationStart, 2));
                    parts.Add(new InterpolatedStringExpressionTokenPart(
                        [new SyntaxToken(SyntaxKind.EndOfFileToken, _limit, string.Empty)],
                        new TextSpan(expressionStart, 0),
                        TextSpan.FromBounds(interpolationStart, expressionStart)));
                    _position = _limit;
                    interpolationTerminated = false;
                    break;
                }

                Lexer expressionLexer = new(_source, expressionStart, closeBrace, _interpolationDepth + 1);
                IReadOnlyList<SyntaxToken> expressionTokens = expressionLexer.LexAll();
                Diagnostics.AddRange(expressionLexer.Diagnostics);
                _position = closeBrace + 1;
                parts.Add(new InterpolatedStringExpressionTokenPart(
                    expressionTokens,
                    TextSpan.FromBounds(expressionStart, closeBrace),
                    TextSpan.FromBounds(interpolationStart, _position)));
                textStart = _position;
                continue;
            }

            if (Current == '\\')
            {
                int escapeStart = _position;
                _position++;
                if (Current == '$')
                {
                    textValue.Append('$');
                    _position++;
                    continue;
                }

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
                        new TextSpan(escapeStart, escapeLength));
                    if (Current != '\0')
                        textValue.Append(Current);
                }
                else
                {
                    textValue.Append(escaped);
                }

                if (Current != '\0')
                    _position++;
                continue;
            }

            textValue.Append(Current);
            _position++;
        }

        if (isInterpolated)
            FlushTextPart();
        if (!terminated && interpolationTerminated)
        {
            Diagnostics.Report("FLET1004", "Unterminated string literal.", _source,
                TextSpan.FromBounds(start, _position));
        }

        string tokenText = _source.GetText(TextSpan.FromBounds(start, _position));
        if (isInterpolated)
        {
            return new SyntaxToken(
                SyntaxKind.InterpolatedStringToken,
                start,
                tokenText,
                new InterpolatedStringTokenValue(parts));
        }

        return new SyntaxToken(SyntaxKind.StringToken, start, tokenText, textValue.ToString());

        void FlushTextPart()
        {
            if (textValue.Length == 0)
            {
                textStart = _position;
                return;
            }

            parts.Add(new InterpolatedStringTextTokenPart(
                textValue.ToString(),
                TextSpan.FromBounds(textStart, _position)));
            textValue.Clear();
            textStart = _position;
        }
    }

    private int FindInterpolationCloseBrace(int expressionStart)
    {
        Lexer scanner = new(_source, expressionStart, _limit, _interpolationDepth + 1);
        int nestedBraces = 0;
        while (true)
        {
            SyntaxToken token = scanner.Lex();
            if (token.Kind is SyntaxKind.EndOfFileToken or SyntaxKind.NewLineToken)
            {
                // The scanner's own diagnostics are dropped (the expression is lexed again once its brace is
                // known), except that the nesting went too deep: that one is passed up, level by level, so the
                // outermost string reports it beside its FLET1006.
                Diagnostics.AddRange(scanner.Diagnostics.Where(diagnostic => diagnostic.Code == "FLET1007"));
                return -1;
            }

            if (token.Kind == SyntaxKind.OpenBraceToken)
            {
                nestedBraces++;
            }
            else if (token.Kind == SyntaxKind.CloseBraceToken)
            {
                if (nestedBraces == 0)
                    return token.Position;
                nestedBraces--;
            }
        }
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
            case '?' when Peek(1) == '[':
                kind = SyntaxKind.QuestionOpenBracketToken;
                _position += 2;
                break;
            case '+' when Peek(1) == '=':
                kind = SyntaxKind.PlusEqualsToken;
                _position += 2;
                break;
            case '-' when Peek(1) == '>':
                kind = SyntaxKind.ArrowToken;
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
            case '=' when Peek(1) == '>':
                kind = SyntaxKind.ArrowToken;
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
