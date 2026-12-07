using System.Text.RegularExpressions;

namespace Froglet.Packages;

/// <summary>
/// The Git commit and tag a version was published from, as <c>frog publish</c> read them in the publisher's work tree
/// (<see cref="FrogSources"/>). Stated by the publisher: no registry fetches the repository to check it, and pages show
/// it as such, beside the manifest's <c>repository</c>.
/// </summary>
public sealed record FrogPublishedSource(string? Commit = null, string? Tag = null);

/// <summary>
/// The <see cref="Header"/> a publish carries the source in, as <see cref="FrogSignatures.Header"/> carries the
/// signature: <c>Frog-Source: commit=&lt;hex&gt;, tag=&lt;name&gt;</c>, either part optional. A registry that
/// predates it ignores the header; frogpkg checks it and keeps it in the version's index entry (<c>source</c>).
/// </summary>
public static partial class FrogSources
{
    public const string Header = "Frog-Source";

    /// <summary>The longest tag kept.</summary>
    public const int MaxTag = 100;

    /// <summary>A full commit hash, as git writes it: 40 (SHA-1) or 64 (SHA-256) lowercase hexadecimal digits.</summary>
    public static bool IsCommit(string? text) =>
        text is { Length: 40 or 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// A tag name a page may show and put in an address: git's rules for a ref name, narrowed to letters, digits and
    /// <c>. _ / + -</c>, at most <see cref="MaxTag"/> characters, not starting with <c>-</c> or <c>.</c>, without
    /// <c>..</c>, <c>//</c>, <c>/.</c>, a trailing <c>/</c> or <c>.lock</c>.
    /// </summary>
    public static bool IsTag(string? text) =>
        text is { Length: > 0 and <= MaxTag } && TagShape().IsMatch(text) &&
        !text.Contains("..", StringComparison.Ordinal) && !text.Contains("//", StringComparison.Ordinal) &&
        !text.Contains("/.", StringComparison.Ordinal) && !text.EndsWith('/') && !text.EndsWith(".lock", StringComparison.Ordinal);

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9._/+-]*$")]
    private static partial Regex TagShape();

    /// <summary>The header value carrying <paramref name="source"/>.</summary>
    public static string ToHeader(FrogPublishedSource source) =>
        string.Join(", ", new[] { source.Commit is null ? null : "commit=" + source.Commit, source.Tag is null ? null : "tag=" + source.Tag }
            .OfType<string>());

    /// <summary>Reads a <see cref="Header"/> value; null when it is malformed or says nothing (the publish is then refused).</summary>
    public static FrogPublishedSource? FromHeader(string? header)
    {
        if (string.IsNullOrWhiteSpace(header) || header.Length > 256)
            return null;
        string? commit = null, tag = null;
        foreach (string part in header.Split(','))
        {
            int equals = part.IndexOf('=');
            if (equals <= 0)
                return null;
            string key = part[..equals].Trim();
            string text = part[(equals + 1)..].Trim();
            switch (key)
            {
                case "commit" when commit is null && IsCommit(text): commit = text; break;
                case "tag" when tag is null && IsTag(text): tag = text; break;
                default: return null;
            }
        }
        return commit is null && tag is null ? null : new FrogPublishedSource(commit, tag);
    }
}
