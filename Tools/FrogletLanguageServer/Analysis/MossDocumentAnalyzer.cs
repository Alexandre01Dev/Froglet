using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.Text;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;
#if FROGLET_LSP_MOSS
using System.Text;
using LilyFrame.Model.Diagnostics;
using LilyFrame.Style.Moss;
using LilyFrame.Style.Moss.Semantics;
using LilyFrame.Style.Moss.Syntax;
using LilyFrame.Style.Properties;
using LfSourceText = LilyFrame.Model.Diagnostics.SourceText;
using TextSpan = Froglet.Text.TextSpan;
#endif

namespace Froglet.LanguageServer.Analysis;

/// <summary>
/// MOSS, LilyFrame's typed style language, in the editor: the diagnostics of LilyFrame's own MOSS compiler
/// (LF1001–LF1205, <c>src/LilyFrame.Style/Moss</c>), hover on tokens, styles and properties, completion of properties,
/// states, breakpoints, platforms, tokens and styles, and semantic tokens.
/// </summary>
/// <remarks>
/// The compiler is LilyFrame's C# one, referenced from the LilyFrame tree as LilyFrame.FrogEngine does
/// (<c>LILYFRAME_ROOT</c>, else the checkout beside this repository). A build without that tree compiles the server
/// without MOSS (<c>FROGLET_LSP_MOSS</c> undefined): <c>.moss</c> files then get one information saying so, and their
/// grammar still colours them.
/// </remarks>
public sealed class MossDocumentAnalyzer : IDocumentLanguageAnalyzer
{
    public string Id => "moss";

    /// <summary>Whether this build of the server has LilyFrame's MOSS compiler.</summary>
#if FROGLET_LSP_MOSS
    public static bool IsAvailable => true;
#else
    public static bool IsAvailable => false;
#endif

    /// <summary>The information a build without MOSS gives a <c>.moss</c> file.</summary>
    public const string UnavailableCode = "FROG2102";

#if !FROGLET_LSP_MOSS
    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken) =>
    [
        new FrogletDiagnostic(UnavailableCode,
            "This build of froglet-lsp has no MOSS compiler (it was built without the LilyFrame tree, LILYFRAME_ROOT): " +
            "the file is coloured by its grammar only.",
            document.FilePath, new TextSpan(0, Math.Min(1, document.Content.Length)), document.Text.GetPosition(0))
        {
            Severity = FletDiagnosticSeverity.Information,
        },
    ];

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language) => [];

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset) => null;

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset) => [];
#else
    private static readonly string[] TopLevelWords = ["tokens", "breakpoints", "style", "extends"];

    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken)
    {
        MossCompilation compilation = MossCompiler.Compile(document.Content, document.FilePath);
        cancellationToken.ThrowIfCancellationRequested();
        return compilation.Diagnostics.IsDefaultOrEmpty
            ? []
            : compilation.Diagnostics.Select(diagnostic => Translate(diagnostic, document)).ToArray();
    }

    private static FrogletDiagnostic Translate(LfDiagnostic diagnostic, TextDocumentState document)
    {
        int start = Math.Clamp(diagnostic.Location.Span.Start, 0, document.Content.Length);
        int length = Math.Clamp(diagnostic.Location.Span.Length, 0, document.Content.Length - start);
        List<string> notes = [];
        if (!string.IsNullOrWhiteSpace(diagnostic.Why))
            notes.Add(diagnostic.Why);
        return new FrogletDiagnostic(diagnostic.Code, diagnostic.Message, document.FilePath, new TextSpan(start, length),
            document.Text.GetPosition(start))
        {
            Severity = diagnostic.Severity switch
            {
                LfSeverity.Warning => FletDiagnosticSeverity.Warning,
                LfSeverity.Info => FletDiagnosticSeverity.Information,
                _ => FletDiagnosticSeverity.Error,
            },
            Help = diagnostic.Help,
            Notes = notes,
        };
    }

    private static IReadOnlyList<MossToken> Lex(string text) =>
        MossLexer.Lex(new LfSourceText(text), new LilyFrame.Style.Moss.DiagnosticBag(new LfSourceText(text)));

    /// <summary>The tokens that carry meaning: no newlines, no comments.</summary>
    private static List<MossToken> Significant(IReadOnlyList<MossToken> tokens) =>
        tokens.Where(token => token.Kind is not (MossTokenKind.Newline or MossTokenKind.Comment or MossTokenKind.EndOfFile))
            .ToList();

    /// <summary>The kind of block each significant token is in: null at top level, else the item's keyword.</summary>
    private static string?[] Contexts(List<MossToken> tokens)
    {
        string?[] contexts = new string?[tokens.Count];
        Stack<string> blocks = new();
        string? pending = null;
        for (int index = 0; index < tokens.Count; index++)
        {
            MossToken token = tokens[index];
            contexts[index] = blocks.Count == 0 ? null : blocks.Peek();
            if (blocks.Count == 0 && token.Kind == MossTokenKind.Identifier && token.Text is "tokens" or "breakpoints" or "style")
                pending = token.Text;
            else if (blocks.Count == 0 && token.Kind == MossTokenKind.AtKeyword && token.Text == "@keyframes")
                pending = "keyframes";

            if (token.Kind == MossTokenKind.LBrace)
            {
                blocks.Push(blocks.Count == 0 ? pending ?? "unknown" : blocks.Peek());
                pending = null;
            }
            else if (token.Kind == MossTokenKind.RBrace && blocks.Count > 0)
            {
                blocks.Pop();
            }
        }
        return contexts;
    }

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language)
    {
        IReadOnlyList<MossToken> all = Lex(document.Content);
        List<MossToken> tokens = Significant(all);
        string?[] contexts = Contexts(tokens);
        Dictionary<int, LanguageToken> byStart = [];

        for (int index = 0; index < tokens.Count; index++)
        {
            MossToken token = tokens[index];
            MossToken? previous = index > 0 ? tokens[index - 1] : null;
            MossToken? next = index + 1 < tokens.Count ? tokens[index + 1] : null;
            TextSpan span = new(token.Span.Start, token.Span.Length);
            string? context = contexts[index];
            bool memberStart = previous is null || previous.Kind is MossTokenKind.LBrace or MossTokenKind.RBrace or
                MossTokenKind.Semicolon || OnNewLine(all, token);

            (string Type, bool Declaration)? classification = token.Kind switch
            {
                MossTokenKind.Number or MossTokenKind.Dimension or MossTokenKind.HexColor => ("number", false),
                MossTokenKind.String => ("string", false),
                MossTokenKind.AtKeyword => ("keyword", false),
                MossTokenKind.Plus or MossTokenKind.Minus or MossTokenKind.Star or MossTokenKind.Slash => ("operator", false),
                MossTokenKind.Identifier when context is null && TopLevelWords.Contains(token.Text) => ("keyword", false),
                MossTokenKind.Identifier when context is null && previous?.Text == "style" => ("styleName", true),
                MossTokenKind.Identifier when context is null && previous?.Text == "extends" => ("styleName", false),
                MossTokenKind.Identifier when context is null && previous?.Text == "@keyframes" => ("function", true),
                MossTokenKind.Identifier when previous?.Kind == MossTokenKind.Colon && index > 1 &&
                    tokens[index - 2].Kind is MossTokenKind.LBrace or MossTokenKind.RBrace or MossTokenKind.Semicolon
                    && next?.Kind == MossTokenKind.LBrace => ("keyword", false),
                MossTokenKind.Identifier when memberStart && next?.Kind == MossTokenKind.Colon && context == "tokens" =>
                    ("designToken", true),
                MossTokenKind.Identifier when memberStart && next?.Kind == MossTokenKind.Colon => ("property", false),
                MossTokenKind.Identifier when token.Text.Contains('.') => ("designToken", false),
                _ => null,
            };

            if (classification is { } found)
                byStart[span.Start] = new LanguageToken(span, found.Type, found.Declaration);
        }

        List<LanguageToken> result = [.. byStart.Values];
        foreach (MossToken comment in all.Where(token => token.Kind == MossTokenKind.Comment))
        {
            DeclarativeDocumentAnalyzer.AddByLine(result, document.Content, comment.Span.Start,
                comment.Span.Start + comment.Span.Length, "comment");
        }
        result.Sort((left, right) => left.Span.Start.CompareTo(right.Span.Start));
        return result;
    }

    /// <summary>Whether a newline token comes right before <paramref name="token"/> in the full stream.</summary>
    private static bool OnNewLine(IReadOnlyList<MossToken> all, MossToken token)
    {
        int index = -1;
        for (int i = 0; i < all.Count; i++)
        {
            if (ReferenceEquals(all[i], token))
            {
                index = i;
                break;
            }
        }
        for (int i = index - 1; i >= 0; i--)
        {
            if (all[i].Kind == MossTokenKind.Comment)
                continue;
            return all[i].Kind == MossTokenKind.Newline;
        }
        return true;
    }

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        List<MossToken> tokens = Significant(Lex(document.Content));
        int index = tokens.FindIndex(token => token.Kind == MossTokenKind.Identifier &&
                                              offset >= token.Span.Start && offset <= token.Span.Start + token.Span.Length);
        if (index < 0)
            return null;

        MossToken token = tokens[index];
        TextSpan span = new(token.Span.Start, token.Span.Length);
        MossCompilation compilation = MossCompiler.Compile(document.Content, document.FilePath);
        ResolvedStyleSheet sheet = compilation.Styles;

        if (sheet.FindToken(token.Text) is { } designToken)
        {
            return new LanguageHover(span,
                $"```moss\n{designToken.Name}: {designToken.Text}\n```\n\nToken, `var({designToken.CustomPropertyName})` in CSS.");
        }

        if (sheet.FindStyle(token.Text) is { } style)
        {
            StringBuilder markdown = new();
            markdown.Append("```moss\nstyle ").Append(style.Name);
            if (style.Extends is not null)
                markdown.Append(" extends ").Append(style.Extends);
            markdown.Append(" {\n");
            foreach (ResolvedDeclaration declaration in style.Base.Declarations)
                markdown.Append("    ").Append(declaration).Append(";\n");
            int conditional = style.Blocks.Count(block => !block.Condition.IsBase);
            markdown.Append("}\n```");
            if (conditional > 0)
                markdown.Append("\n\n").Append(conditional).Append(" conditional block(s): ")
                    .Append(string.Join(", ", style.Blocks.Where(block => !block.Condition.IsBase).Select(block => block.Condition.Key)));
            return new LanguageHover(span, markdown.ToString());
        }

        if (PropertyRegistry.FindByMossName(token.Text) is { } property)
        {
            string keywords = property.Keywords.IsDefaultOrEmpty ? "" : $"\n\nValues: {string.Join(", ", property.Keywords.Select(word => $"`{word}`"))}.";
            return new LanguageHover(span,
                $"```moss\n{property.MossName}\n```\n\n{property.Description}\n\nCSS `{property.Name}`, " +
                $"{(property.Inherited ? "inherited" : "not inherited")}, {property.ValueKind}" +
                $"{(property.NativeSupported ? "" : ", web only")}.{keywords}");
        }

        return null;
    }

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        string text = document.Content;
        List<MossToken> tokens = Significant(Lex(text));
        string?[] contexts = Contexts(tokens);
        int before = tokens.FindLastIndex(token => token.Span.Start + token.Span.Length < offset ||
                                                   (token.Span.Start + token.Span.Length == offset &&
                                                    token.Kind != MossTokenKind.Identifier &&
                                                    token.Kind != MossTokenKind.AtKeyword));
        MossToken? previous = before >= 0 ? tokens[before] : null;
        string? context = previous is null ? null
            : previous.Kind == MossTokenKind.LBrace ? (before > 0 ? ContextOpenedBy(tokens, contexts, before) : null)
            : contexts[before];
        if (previous?.Kind == MossTokenKind.RBrace)
            context = before + 1 < contexts.Length ? contexts[before + 1] : contexts[before] is null ? null : contexts[before];

        MossCompilation compilation = MossCompiler.Compile(text, document.FilePath);
        ResolvedStyleSheet sheet = compilation.Styles;
        List<LanguageCompletion> items = [];

        if (previous?.Text == "extends")
        {
            items.AddRange(sheet.Styles.Select(style => new LanguageCompletion(style.Name, CompletionEntryKind.Class, "style")));
            return items;
        }

        bool inValue = previous is not null && previous.Kind is not (MossTokenKind.LBrace or MossTokenKind.RBrace or
            MossTokenKind.Semicolon) && LineHasColonBefore(text, offset);
        if (inValue)
        {
            items.AddRange(sheet.Tokens.Select(token =>
                new LanguageCompletion(token.Name, CompletionEntryKind.Constant, token.Text)));
            string? property = PropertyOfLine(text, offset);
            if (property is not null && PropertyRegistry.FindByMossName(property) is { } definition &&
                !definition.Keywords.IsDefaultOrEmpty)
            {
                items.AddRange(definition.Keywords.Select(word => new LanguageCompletion(word, CompletionEntryKind.EnumMember)));
            }
            return items;
        }

        if (context is null)
        {
            items.AddRange(new[] { "tokens", "breakpoints", "style" }.Select(word =>
                new LanguageCompletion(word, CompletionEntryKind.Keyword)));
            items.Add(new LanguageCompletion("@keyframes", CompletionEntryKind.Keyword));
            return items;
        }

        if (context == "style")
        {
            items.AddRange(PropertyRegistry.All.Select(property =>
                new LanguageCompletion(property.MossName, CompletionEntryKind.Property, property.Name, property.Description,
                    property.MossName + ": ")));
            items.AddRange(StyleStates.InOrder.Select(state =>
                new LanguageCompletion(":" + state.MossName(), CompletionEntryKind.Keyword, "state")));
            items.AddRange(sheet.Breakpoints.Select(breakpoint =>
                new LanguageCompletion("@" + breakpoint.Name, CompletionEntryKind.Keyword, breakpoint.MediaQuery)));
            items.AddRange(MossPlatforms.Names.Select(platform =>
                new LanguageCompletion("@" + platform, CompletionEntryKind.Keyword, "platform")));
        }

        return items;
    }

    private static string? ContextOpenedBy(List<MossToken> tokens, string?[] contexts, int brace)
    {
        if (contexts[brace] is { } inner)
            return inner;
        for (int index = brace - 1; index >= 0; index--)
        {
            if (tokens[index].Kind is MossTokenKind.RBrace or MossTokenKind.LBrace)
                break;
            if (tokens[index].Kind == MossTokenKind.Identifier && tokens[index].Text is "tokens" or "breakpoints" or "style")
                return tokens[index].Text;
            if (tokens[index].Text == "@keyframes")
                return "keyframes";
        }
        return "unknown";
    }

    private static bool LineHasColonBefore(string text, int offset)
    {
        int lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        string line = text[lineStart..Math.Min(offset, text.Length)];
        int colon = line.IndexOf(':');
        return colon > 0 && line[..colon].Trim().Length > 0 && line.LastIndexOf(';') < colon;
    }

    private static string? PropertyOfLine(string text, int offset)
    {
        int lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        string line = text[lineStart..Math.Min(offset, text.Length)];
        int colon = line.IndexOf(':');
        return colon > 0 ? line[..colon].Trim().TrimStart('{').Trim() : null;
    }
#endif
}
