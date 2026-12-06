using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>How a <c>project.pad</c> is written (Docs/MANIFEST.md).</summary>
public enum FletManifestFormat
{
    /// <summary>The line format of FROGLET_SPEC.md §15.1: one directive per line. Read until its end of support.</summary>
    Lines,

    /// <summary>The project block: <c>project name { … }</c>, in Froglet syntax, data only.</summary>
    Block
}

/// <summary>The kind of a value of the project block.</summary>
public enum FletManifestValueKind
{
    String,
    Number,
    Boolean,
    Name,
    List
}

/// <summary>
/// A literal of the project block: a string (its text unescaped), a number (its text as written), a boolean, a name
/// (words joined by <c>-</c> or <c>.</c>, such as <c>osx-arm64</c> or <c>core.ecs</c>) or a list of values.
/// </summary>
public sealed class FletManifestValue
{
    internal FletManifestValue(FletManifestValueKind kind, string text, TextSpan span,
        IReadOnlyList<FletManifestValue>? items = null)
    {
        Kind = kind;
        Text = text;
        Span = span;
        Items = items ?? Array.Empty<FletManifestValue>();
    }

    public FletManifestValueKind Kind { get; }

    /// <summary>The string's text without quotes or escapes, the number or name as written, <c>true</c>/<c>false</c>;
    /// empty for a list.</summary>
    public string Text { get; }

    /// <summary>The value's span in the manifest, quotes and brackets included.</summary>
    public TextSpan Span { get; }

    /// <summary>A list's elements.</summary>
    public IReadOnlyList<FletManifestValue> Items { get; }

    /// <summary>The value as a manifest word (a string stays marked as quoted).</summary>
    public FletManifestWord ToWord() => new(Text, Span, Kind == FletManifestValueKind.String);
}

/// <summary>The shape of an entry of the project block.</summary>
public enum FletManifestEntryShape
{
    /// <summary><c>key = value</c>.</summary>
    Property,

    /// <summary><c>key [argument…] { entries }</c>.</summary>
    Block,

    /// <summary><c>key argument, argument…</c>, or the key alone.</summary>
    Statement
}

/// <summary>One entry of the project block or of a nested block.</summary>
public sealed class FletManifestEntrySyntax
{
    internal FletManifestEntrySyntax(
        FletManifestValue key,
        FletManifestEntryShape shape,
        IReadOnlyList<FletManifestValue> arguments,
        FletManifestValue? value,
        IReadOnlyList<FletManifestEntrySyntax> entries,
        TextSpan? openBrace,
        TextSpan? closeBrace,
        TextSpan span)
    {
        Key = key;
        Shape = shape;
        Arguments = arguments;
        Value = value;
        Entries = entries;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Span = span;
    }

    /// <summary>The key: a name, or a string.</summary>
    public FletManifestValue Key { get; }

    public FletManifestEntryShape Shape { get; }

    /// <summary>A statement's arguments, or a block's labels (<c>native sqlite3 { … }</c>).</summary>
    public IReadOnlyList<FletManifestValue> Arguments { get; }

    /// <summary>A property's value.</summary>
    public FletManifestValue? Value { get; }

    /// <summary>A block's entries.</summary>
    public IReadOnlyList<FletManifestEntrySyntax> Entries { get; }

    public TextSpan? OpenBrace { get; }

    /// <summary>A block's closing brace, null when it is missing.</summary>
    public TextSpan? CloseBrace { get; }

    /// <summary>From the key to the end of the value, of the last argument or of the closing brace.</summary>
    public TextSpan Span { get; }
}

/// <summary>A parsed <c>project … { … }</c> block.</summary>
public sealed class FletManifestDocument
{
    internal FletManifestDocument(
        SourceText source,
        TextSpan projectKeyword,
        FletManifestValue? name,
        TextSpan openBrace,
        TextSpan? closeBrace,
        IReadOnlyList<FletManifestEntrySyntax> entries,
        bool isPack = false)
    {
        Source = source;
        IsPack = isPack;
        ProjectKeyword = projectKeyword;
        Name = name;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Entries = entries;
    }

    public SourceText Source { get; }

    /// <summary>
    /// Whether the header is <c>pack</c>: a package with no code that brings the packages of its <c>packages { }</c>
    /// block (Docs/DESIGN-PACKS.md).
    /// </summary>
    public bool IsPack { get; }

    /// <summary>The header word, <c>project</c> or <c>pack</c>.</summary>
    public TextSpan ProjectKeyword { get; }

    /// <summary>The package name after <c>project</c>, or null for <c>project { … }</c>.</summary>
    public FletManifestValue? Name { get; }

    public TextSpan OpenBrace { get; }

    /// <summary>The closing brace of the project, null when it is missing.</summary>
    public TextSpan? CloseBrace { get; }

    public IReadOnlyList<FletManifestEntrySyntax> Entries { get; }
}

/// <summary>
/// Reads the project block of <c>project.pad</c> with the Froglet lexer (Docs/MANIFEST.md §2). The block is data
/// only: literals, lists and nested blocks; anything else is FLET1522. Untrusted input (the registry reads published
/// manifests), so every size is bounded and fails closed (FLET1525).
/// </summary>
public static class FletManifestSyntax
{
    public const string SyntaxCode = "FLET1522";
    public const string ShapeCode = "FLET1524";
    public const string LimitCode = "FLET1525";

    /// <summary>The longest manifest read, in characters.</summary>
    public const int MaxTextLength = 1 << 20;

    /// <summary>How deep blocks and lists may nest, the project block included.</summary>
    public const int MaxDepth = 8;

    /// <summary>The most entries of a manifest, nested ones included.</summary>
    public const int MaxEntries = 10_000;

    /// <summary>The most elements of one list or arguments of one statement.</summary>
    public const int MaxListItems = 4_096;

    /// <summary>The longest string literal, in characters.</summary>
    public const int MaxStringLength = 64 * 1024;

    /// <summary>
    /// Whether <paramref name="text"/> is a project block: after blank lines and comments (<c>#</c>, <c>//</c>,
    /// <c>/* */</c>), its first word is <c>project</c> followed by a name or <c>{</c>. <c>project</c> was never a
    /// valid first word of the line format. A pack's manifest starts with <c>pack</c> instead, which was never one
    /// either (Docs/DESIGN-PACKS.md).
    /// </summary>
    public static bool IsBlock(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int index = SkipBlanksAndComments(text, 0);
        return StartsWithHeader(text, index, ProjectHeader) || StartsWithHeader(text, index, PackHeader);
    }

    /// <summary>The header word of a project's block.</summary>
    public const string ProjectHeader = "project";

    /// <summary>The header word of a pack's block.</summary>
    public const string PackHeader = "pack";

    private static bool StartsWithHeader(string text, int index, string keyword)
    {
        if (string.CompareOrdinal(text, index, keyword, 0, keyword.Length) != 0)
            return false;
        int after = index + keyword.Length;
        if (after >= text.Length)
            return true;
        char next = text[after];
        return next is ' ' or '\t' or '{' or '\r' or '\n' or '/';
    }

    /// <summary>
    /// Whether <paramref name="text"/> holds nothing but blanks and comments (<c>#</c>, <c>//</c>, closed
    /// <c>/* */</c>): a manifest not written yet, which says nothing in either format. A <c>/*</c> never closed is not
    /// empty: it would hide what follows it.
    /// </summary>
    public static bool IsEmpty(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return SkipBlanksAndComments(text, 0, out bool unclosed) == text.Length && !unclosed;
    }

    internal static int SkipBlanksAndComments(string text, int index) => SkipBlanksAndComments(text, index, out _);

    private static int SkipBlanksAndComments(string text, int index, out bool unclosedComment)
    {
        unclosedComment = false;
        while (index < text.Length)
        {
            char current = text[index];
            if (current is ' ' or '\t' or '\r' or '\n' or '\f' or '﻿')
            {
                index++;
                continue;
            }
            if (current == '#' || (current == '/' && index + 1 < text.Length && text[index + 1] == '/'))
            {
                while (index < text.Length && text[index] is not '\r' and not '\n')
                    index++;
                continue;
            }
            if (current == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                int end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                unclosedComment = end < 0;
                index = end < 0 ? text.Length : end + 2;
                continue;
            }
            break;
        }
        return index;
    }

    /// <summary>Parses a project block. Errors go to <paramref name="diagnostics"/>; the tree is returned whenever
    /// the <c>project</c> header was found, so editors can still complete and hover.</summary>
    public static FletManifestDocument? Parse(SourceText source, DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (source.Length > MaxTextLength)
        {
            diagnostics.Report(LimitCode,
                $"The manifest is {source.Length} characters long; at most {MaxTextLength} are read.",
                source, new TextSpan(0, 0));
            return null;
        }
        return new Parser(source, diagnostics).ParseDocument();
    }

    private sealed class Parser
    {
        private readonly SourceText _source;
        private readonly DiagnosticBag _diagnostics;
        private readonly List<SyntaxToken> _tokens;
        private int _position;
        private int _entryCount;
        private bool _limitReported;
        private bool _unclosedReported;

        public Parser(SourceText source, DiagnosticBag diagnostics)
        {
            _source = source;
            _diagnostics = diagnostics;
            Lexer lexer = new(source);
            List<SyntaxToken> tokens = [];
            SyntaxToken token;
            do
            {
                token = lexer.Lex();
                if (token.Kind == SyntaxKind.BadToken)
                {
                    // '#' is the line format's comment: say what the block uses instead.
                    if (token.Text == "#")
                        Report(token.Span, "Comments start with // in the project block (# is the line format's).");
                    continue;
                }
                tokens.Add(token);
            } while (token.Kind != SyntaxKind.EndOfFileToken);
            _tokens = tokens;
            foreach (Diagnostic diagnostic in lexer.Diagnostics)
            {
                if (diagnostic.Code == "FLET1001" && source.GetText(diagnostic.Span) == "#")
                    continue;
                _diagnostics.AddRange([diagnostic]);
            }
        }

        private SyntaxToken Current => Peek(0);

        private SyntaxToken Peek(int offset)
        {
            int index = Math.Min(_position + offset, _tokens.Count - 1);
            return _tokens[index];
        }

        private SyntaxToken Next()
        {
            SyntaxToken current = Current;
            if (_position < _tokens.Count - 1)
                _position++;
            return current;
        }

        private void Report(TextSpan span, string message, string code = SyntaxCode) =>
            _diagnostics.Report(code, message, _source, span);

        private void ReportLimit(TextSpan span, string message)
        {
            if (_limitReported)
                return;
            _limitReported = true;
            Report(span, message, LimitCode);
        }

        private void SkipNewLines()
        {
            while (Current.Kind == SyntaxKind.NewLineToken)
                Next();
        }

        public FletManifestDocument? ParseDocument()
        {
            SkipNewLines();
            SyntaxToken keyword = Current;
            if (!IsWord(keyword) || keyword.Text is not (ProjectHeader or PackHeader))
            {
                Report(keyword.Span.Length == 0 ? new TextSpan(keyword.Position, 0) : keyword.Span,
                    "Expected 'project <name> {' at the start of the manifest.");
                return null;
            }
            bool isPack = keyword.Text == PackHeader;
            Next();

            FletManifestValue? name = null;
            if (IsWord(Current))
                name = ParseName();
            else if (Current.Kind == SyntaxKind.StringToken)
            {
                // Reported once: the string is skipped, so the '{' that follows is not reported missing too.
                Report(Next().Span, isPack
                    ? "The pack's name is written without quotes: pack frogengine.gamekit { … }."
                    : "The project's name is written without quotes: project weather { … }.");
            }
            else if (isPack)
            {
                // A pack exists to be published and added by name: it always has one.
                Report(Current.Span, "A pack is named: pack owner.name { … }.");
            }

            SkipNewLines();
            if (Current.Kind != SyntaxKind.OpenBraceToken)
            {
                Report(Current.Span, $"Expected '{{' after '{keyword.Text}" + (name is null ? "" : " " + name.Text) + "'.");
                return null;
            }
            TextSpan open = Next().Span;
            (List<FletManifestEntrySyntax> entries, TextSpan? close) = ParseEntries(depth: 1, open);

            SkipNewLines();
            if (close is not null && Current.Kind != SyntaxKind.EndOfFileToken)
            {
                Report(Current.Span, "Only comments may follow the project's closing '}'.");
            }
            return new FletManifestDocument(_source, keyword.Span, name, open, close, entries, isPack);
        }

        /// <summary>Entries up to the closing brace, which is consumed; null when the file ends first.</summary>
        private (List<FletManifestEntrySyntax>, TextSpan?) ParseEntries(int depth, TextSpan open)
        {
            List<FletManifestEntrySyntax> entries = [];
            while (true)
            {
                while (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or SyntaxKind.CommaToken)
                    Next();
                if (Current.Kind == SyntaxKind.CloseBraceToken)
                    return (entries, Next().Span);
                if (Current.Kind == SyntaxKind.EndOfFileToken)
                {
                    if (!_unclosedReported)
                        Report(open, "This '{' has no closing '}'.");
                    _unclosedReported = true;
                    return (entries, null);
                }

                int start = _position;
                FletManifestEntrySyntax? entry = ParseEntry(depth);
                if (entry is not null)
                {
                    if (++_entryCount > MaxEntries)
                        ReportLimit(entry.Span, $"The manifest has more than {MaxEntries} entries.");
                    else
                        entries.Add(entry);
                }
                if (entry is null || !AtEntryEnd())
                {
                    if (entry is not null)
                        Report(Current.Span, $"Unexpected '{Current.Text}': put one entry per line, or separate them with ',' or ';'.");
                    Recover();
                }
                if (_position == start)
                    Next();
            }
        }

        private bool AtEntryEnd() => Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken
            or SyntaxKind.CommaToken or SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken;

        /// <summary>Skips to the end of the entry: a newline, ';' or ',' outside brackets, or a '}' (not consumed).</summary>
        private void Recover()
        {
            int nesting = 0;
            while (Current.Kind != SyntaxKind.EndOfFileToken)
            {
                switch (Current.Kind)
                {
                    case SyntaxKind.OpenBraceToken or SyntaxKind.OpenBracketToken:
                        nesting++;
                        break;
                    case SyntaxKind.CloseBracketToken when nesting > 0:
                        nesting--;
                        break;
                    case SyntaxKind.CloseBraceToken:
                        if (nesting == 0)
                            return;
                        nesting--;
                        break;
                    case SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or SyntaxKind.CommaToken when nesting == 0:
                        return;
                }
                Next();
            }
        }

        private FletManifestEntrySyntax? ParseEntry(int depth)
        {
            FletManifestValue? key = Current.Kind == SyntaxKind.StringToken
                ? ParseString()
                : IsWord(Current) ? ParseName() : null;
            if (key is null)
            {
                Report(Current.Span, $"Expected a key, not '{Current.Text}'.");
                return null;
            }

            if (Current.Kind == SyntaxKind.EqualsToken)
            {
                Next();
                FletManifestValue? value = ParseValue(depth + 1);
                if (value is null)
                    return null;
                return new FletManifestEntrySyntax(key, FletManifestEntryShape.Property, [], value, [], null, null,
                    TextSpan.FromBounds(key.Span.Start, value.Span.End));
            }

            List<FletManifestValue> arguments = [];
            TextSpan end = key.Span;
            while (!AtEntryEnd() || (Current.Kind == SyntaxKind.CommaToken && arguments.Count > 0))
            {
                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    Next();
                    continue;
                }
                if (Current.Kind == SyntaxKind.OpenBraceToken)
                    return ParseBlock(key, arguments, depth);
                if (Current.Kind == SyntaxKind.EqualsToken)
                {
                    Report(Current.Span,
                        $"'{key.Text}' already has words before '='; write 'key = value', or a block 'key {{ … }}'.");
                    return null;
                }
                FletManifestValue? argument = ParseArgument();
                if (argument is null)
                    return null;
                if (arguments.Count == MaxListItems)
                    ReportLimit(argument.Span, $"A statement has more than {MaxListItems} words.");
                else
                    arguments.Add(argument);
                end = argument.Span;
            }
            if (Current.Kind == SyntaxKind.OpenBraceToken)
                return ParseBlock(key, arguments, depth);
            return new FletManifestEntrySyntax(key, FletManifestEntryShape.Statement, arguments, null, [], null, null,
                TextSpan.FromBounds(key.Span.Start, end.End));
        }

        private FletManifestEntrySyntax? ParseBlock(FletManifestValue key, List<FletManifestValue> labels, int depth)
        {
            TextSpan open = Next().Span;
            if (depth + 1 > MaxDepth)
            {
                ReportLimit(open, $"Blocks and lists nest at most {MaxDepth} deep.");
                Recover();
                if (Current.Kind == SyntaxKind.CloseBraceToken)
                    Next();
                return null;
            }
            (List<FletManifestEntrySyntax> entries, TextSpan? close) = ParseEntries(depth + 1, open);
            return new FletManifestEntrySyntax(key, FletManifestEntryShape.Block, labels, null, entries, open, close,
                TextSpan.FromBounds(key.Span.Start, (close ?? open).End));
        }

        private FletManifestValue? ParseArgument()
        {
            switch (Current.Kind)
            {
                case SyntaxKind.StringToken:
                    return ParseString();
                case SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken or SyntaxKind.MinusToken:
                    return ParseNumber();
                case SyntaxKind.InterpolatedStringToken:
                    ReportInterpolation();
                    return null;
                default:
                    if (IsWord(Current))
                        return ParseName();
                    Report(Current.Span, $"Unexpected '{Current.Text}': a statement's words are names, strings or numbers.");
                    return null;
            }
        }

        private FletManifestValue? ParseValue(int depth)
        {
            switch (Current.Kind)
            {
                case SyntaxKind.StringToken:
                    return ParseString();
                case SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken or SyntaxKind.MinusToken:
                    return ParseNumber();
                case SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword:
                {
                    SyntaxToken token = Next();
                    return new FletManifestValue(FletManifestValueKind.Boolean, token.Text, token.Span);
                }
                case SyntaxKind.OpenBracketToken:
                    return ParseList(depth);
                case SyntaxKind.InterpolatedStringToken:
                    ReportInterpolation();
                    Next();
                    return null;
                case SyntaxKind.OpenBraceToken:
                    Report(Current.Span, "A block is written 'key { … }', without '='.");
                    return null;
                case SyntaxKind.NewLineToken or SyntaxKind.EndOfFileToken or SyntaxKind.CloseBraceToken:
                    Report(Current.Span.Length == 0 ? new TextSpan(Current.Position, 0) : Current.Span,
                        "Expected a value after '='.");
                    return null;
                default:
                    if (IsWord(Current))
                        return ParseName();
                    Report(Current.Span,
                        $"Unexpected '{Current.Text}': a value is a string, a number, true, false, a name or a list " +
                        "(the manifest holds data only).");
                    return null;
            }
        }

        private void ReportInterpolation() =>
            Report(Current.Span, "A manifest string cannot interpolate: the manifest holds data only. Write \\$ for a literal '$'.");

        private FletManifestValue? ParseList(int depth)
        {
            TextSpan open = Next().Span;
            if (depth > MaxDepth)
            {
                ReportLimit(open, $"Blocks and lists nest at most {MaxDepth} deep.");
                return null;
            }
            List<FletManifestValue> items = [];
            bool needSeparator = false;
            while (true)
            {
                bool separated = false;
                while (Current.Kind is SyntaxKind.NewLineToken or SyntaxKind.CommaToken)
                {
                    separated = true;
                    Next();
                }
                if (Current.Kind == SyntaxKind.CloseBracketToken)
                {
                    TextSpan close = Next().Span;
                    return new FletManifestValue(FletManifestValueKind.List, string.Empty,
                        TextSpan.FromBounds(open.Start, close.End), items);
                }
                if (Current.Kind is SyntaxKind.EndOfFileToken or SyntaxKind.CloseBraceToken)
                {
                    Report(open, "This '[' has no closing ']'.");
                    return null;
                }
                if (needSeparator && !separated)
                {
                    Report(Current.Span, "Separate the elements of a list with ','.");
                    return null;
                }
                FletManifestValue? item = ParseValue(depth + 1);
                if (item is null)
                    return null;
                if (items.Count == MaxListItems)
                    ReportLimit(item.Span, $"A list has more than {MaxListItems} elements.");
                else
                    items.Add(item);
                needSeparator = true;
            }
        }

        private FletManifestValue ParseString()
        {
            SyntaxToken token = Next();
            string text = token.Value as string ?? string.Empty;
            if (text.Length > MaxStringLength)
            {
                ReportLimit(token.Span, $"A string is longer than {MaxStringLength} characters.");
                text = text[..MaxStringLength];
            }
            return new FletManifestValue(FletManifestValueKind.String, text, token.Span);
        }

        private FletManifestValue? ParseNumber()
        {
            int start = Current.Position;
            bool negative = false;
            if (Current.Kind == SyntaxKind.MinusToken)
            {
                SyntaxToken minus = Next();
                if (Current.Kind is not (SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken) ||
                    Current.Position != minus.Span.End)
                {
                    Report(minus.Span, "Unexpected '-'.");
                    return null;
                }
                negative = true;
            }
            SyntaxToken number = Next();
            // 1.2.0 lexes as 1.2 then .0: a version or a path written without quotes.
            if (Current.Kind == SyntaxKind.DotToken && Current.Position == number.Span.End)
            {
                int end = number.Span.End;
                while ((Current.Kind is SyntaxKind.DotToken or SyntaxKind.NumberToken or SyntaxKind.MinusToken
                            or SyntaxKind.PlusToken ||
                        IsWord(Current)) && Current.Position == end)
                    end = Next().Span.End;
                TextSpan whole = TextSpan.FromBounds(start, end);
                string written = _source.GetText(whole);
                Report(whole, $"Write versions and paths as strings: \"{written}\".", ShapeCode);
                return new FletManifestValue(FletManifestValueKind.String, written, whole);
            }
            string text = (negative ? "-" : "") + number.Text;
            return new FletManifestValue(FletManifestValueKind.Number, text, TextSpan.FromBounds(start, number.Span.End));
        }

        /// <summary>Words joined by '-' or '.' with nothing in between: osx-arm64, core.ecs, _ipp._tcp.</summary>
        private FletManifestValue ParseName()
        {
            SyntaxToken first = Next();
            int end = first.Span.End;
            while (Current.Kind is SyntaxKind.MinusToken or SyntaxKind.DotToken &&
                   Current.Position == end &&
                   Peek(1).Position == Current.Span.End &&
                   (IsWord(Peek(1)) || Peek(1).Kind is SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken))
            {
                Next();
                end = Next().Span.End;
            }
            TextSpan span = TextSpan.FromBounds(first.Position, end);
            return new FletManifestValue(FletManifestValueKind.Name, _source.GetText(span), span);
        }

        /// <summary>An identifier or a keyword: any token spelled as a word.</summary>
        private static bool IsWord(SyntaxToken token) =>
            token.Text.Length > 0 && (char.IsLetter(token.Text[0]) || token.Text[0] == '_') &&
            token.Kind is not (SyntaxKind.StringToken or SyntaxKind.InterpolatedStringToken) &&
            token.Text.All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
