using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// One name of a project's <c>syntax</c> or <c>syntax.deny</c> list (FROGLET_SPEC.md §15.1, "Library syntax"): a
/// package id, a feature name, a library (module) name or a syntax keyword, with the manifest line that wrote it.
/// </summary>
/// <param name="Name">The name as written: <c>acme.units</c>, <c>pool</c>.</param>
/// <param name="Deny">Whether it comes from <c>syntax.deny</c>.</param>
/// <param name="Line">The 1-based line of the manifest.</param>
/// <param name="Text">The line as written, comment removed (<c>syntax.deny = [acme.units]</c>).</param>
/// <param name="Span">The name's span in the manifest.</param>
public sealed record FletSyntaxSetting(string Name, bool Deny, int Line, string Text, TextSpan Span)
{
    /// <summary>The manifest's file name, for messages.</summary>
    public string FileName { get; init; } = FletProjectManifest.DefaultFileName;

    /// <summary>Where it comes from, for messages: <c>line 4 of project.pad ('syntax.deny = [acme.units]')</c>.</summary>
    public string Origin => $"line {Line} of {FileName} ('{Text}')";
}

/// <summary>
/// The project's say on library syntax: <c>syntax = [pool, acme.units]</c> turns syntaxes on for every file of the
/// project, <c>syntax.deny = [acme.units]</c> blocks them everywhere and always wins, over a library's
/// <c>required</c> level, over <c>import x with syntax</c> and over <c>use</c>.
/// </summary>
/// <example>
/// <code>
/// project game {
///     syntax      = [pool, acme.units]
///     syntax.deny = [legacy.macros]
/// }
/// </code>
/// </example>
public sealed class FletSyntaxSettings
{
    /// <summary>The settings of a project that says nothing about syntax.</summary>
    public static FletSyntaxSettings None { get; } = new([], null);

    internal FletSyntaxSettings(IReadOnlyList<FletSyntaxSetting> entries, SourceText? source)
    {
        Entries = entries;
        Source = source;
    }

    /// <summary>Every name, enabled and denied, in manifest order.</summary>
    public IReadOnlyList<FletSyntaxSetting> Entries { get; }

    /// <summary>The names of <c>syntax</c>.</summary>
    public IEnumerable<FletSyntaxSetting> Enabled => Entries.Where(entry => !entry.Deny);

    /// <summary>The names of <c>syntax.deny</c>.</summary>
    public IEnumerable<FletSyntaxSetting> Denied => Entries.Where(entry => entry.Deny);

    /// <summary>The manifest's text, to anchor a diagnostic at a name; null without a manifest.</summary>
    internal SourceText? Source { get; }

    public bool IsEmpty => Entries.Count == 0;

    /// <summary>The manifest keys.</summary>
    public const string EnableKey = "syntax";

    /// <summary>The manifest key of the deny list.</summary>
    public const string DenyKey = "syntax.deny";

    /// <summary>The code of a malformed <c>syntax</c> or <c>syntax.deny</c> entry.</summary>
    internal const string MalformedCode = "FLET1756";

    /// <summary>
    /// A name of the lists: dot-separated words of ASCII letters, digits, <c>_</c> and <c>-</c>, each starting with a
    /// letter or <c>_</c> (<c>pool</c>, <c>acme.units</c>, <c>left-pad</c>).
    /// </summary>
    internal static bool IsValidName(string name) =>
        name.Length is > 0 and <= 128 &&
        name.Split('.').All(segment =>
            segment.Length > 0 &&
            (char.IsAsciiLetter(segment[0]) || segment[0] == '_') &&
            segment.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'));

    /// <summary>Reads one <c>syntax a b</c> or <c>syntax.deny a</c> entry (the block's lists, lowered) into <paramref name="entries"/>.</summary>
    internal static void Read(
        IReadOnlyList<FletManifestWord> words,
        int line,
        SourceText source,
        List<FletSyntaxSetting> entries,
        DiagnosticBag diagnostics)
    {
        bool deny = words[0].Text == DenyKey;
        string text = LineText(source, line);
        for (int index = 1; index < words.Count; index++)
        {
            FletManifestWord word = words[index];
            if (word.Quoted || !IsValidName(word.Text))
            {
                diagnostics.Report(
                    MalformedCode,
                    $"'{word.Text}' is not a syntax name: write a package, feature, library or keyword name, bare " +
                    $"({words[0].Text} = [acme.units]).",
                    source,
                    word.Span);
                continue;
            }
            if (entries.FirstOrDefault(entry => entry.Deny == deny && entry.Name == word.Text) is { } earlier)
            {
                diagnostics.Report(
                    MalformedCode,
                    $"'{word.Text}' is already in {(deny ? DenyKey : EnableKey)}, at line {earlier.Line}.",
                    source,
                    word.Span);
                continue;
            }
            entries.Add(new FletSyntaxSetting(word.Text, deny, line, text, word.Span)
            {
                FileName = Path.GetFileName(source.FilePath) is { Length: > 0 } file ? file : FletProjectManifest.DefaultFileName
            });
        }
    }

    private static string LineText(SourceText source, int line)
    {
        if (line < 1 || line > source.LineCount)
            return string.Empty;
        string text = source.GetText(TextSpan.FromBounds(source.GetLineStart(line - 1), source.GetLineEnd(line - 1)));
        int comment = text.IndexOf("//", StringComparison.Ordinal);
        return (comment >= 0 ? text[..comment] : text).Trim();
    }
}
