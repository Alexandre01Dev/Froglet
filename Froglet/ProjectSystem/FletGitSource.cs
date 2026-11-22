namespace Froglet.ProjectSystem;

/// <summary>
/// A Froglet package taken straight from a Git repository instead of a registry ("Git-first"):
/// <c>dependency gitlib git+https://host/user/repo@v1.2.0</c>, <c>git+https://…@&lt;40-hex commit&gt;</c>, or the
/// shorthand <c>github:user/repo@v1.2.0</c>. Always a tag or a commit — never a branch or a version range, so what a
/// lock pins cannot float. <c>frog</c> checks the tag out, packs the tree exactly as <c>frog publish</c> would, and
/// records the commit and the SHA-256 of that archive in <c>frog.lock</c>.
/// </summary>
/// <param name="Url">The repository: <c>https://…</c>, <c>file://…</c> (a local repository) or <c>http://</c> to localhost.</param>
/// <param name="Ref">The tag, or a full 40-hex commit hash.</param>
public sealed record FletGitSource(string Url, string Ref)
{
    /// <summary>The canonical spelling written to manifests and locks: <c>git+&lt;url&gt;@&lt;ref&gt;</c>.</summary>
    public string Spec => "git+" + Url + "@" + Ref;

    /// <summary>Whether <see cref="Ref"/> is a commit hash rather than a tag.</summary>
    public bool IsCommit => Ref.Length == 40 && Ref.All(Uri.IsHexDigit);

    /// <summary>Whether a requirement text is a Git source (<c>git+…</c> or <c>github:…</c>), valid or not.</summary>
    public static bool LooksLikeGit(string text) =>
        text.StartsWith("git+", StringComparison.Ordinal) || text.StartsWith("github:", StringComparison.Ordinal);

    /// <summary>Parses <c>git+&lt;url&gt;@&lt;tag-or-commit&gt;</c> or <c>github:&lt;user&gt;/&lt;repo&gt;@&lt;tag-or-commit&gt;</c>.</summary>
    public static bool TryParse(string text, out FletGitSource? source, out string? error)
    {
        source = null;
        error = null;
        int at = text.LastIndexOf('@');
        string location = at < 0 ? text : text[..at];
        string reference = at < 0 ? "" : text[(at + 1)..];

        string url;
        if (location.StartsWith("github:", StringComparison.Ordinal))
        {
            string path = location["github:".Length..];
            string[] parts = path.Split('/');
            if (parts.Length != 2 || !parts.All(IsGitHubName))
            {
                error = $"'{location}' is not 'github:<user>/<repository>'.";
                return false;
            }
            url = $"https://github.com/{parts[0]}/{parts[1]}";
        }
        else if (location.StartsWith("git+", StringComparison.Ordinal))
        {
            url = location["git+".Length..];
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 ||
                uri.Fragment.Length > 0 ||
                !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeFile ||
                  (uri.Scheme == Uri.UriSchemeHttp && FletNativeFiles.IsLoopback(uri))))
            {
                error = $"'{url}' is not a repository frog can fetch: use https (or file:// for a repository on this " +
                        "machine), without credentials, a query or a fragment.";
                return false;
            }
        }
        else
        {
            error = "A Git source starts with 'git+' or 'github:'.";
            return false;
        }

        if (at < 0 || reference.Length == 0)
        {
            error = $"Name a tag or a commit: '{location}@v1.2.0'. A Git source never follows a branch.";
            return false;
        }
        if (reference.IndexOfAny(['^', '~', '*', '>', '<', '=', ' ', '|']) == 0 || reference.Contains(' ') ||
            reference.Contains("||", StringComparison.Ordinal) || reference.Contains('*'))
        {
            error = $"'{reference}' is a version range: a Git source takes a tag or a commit, never a range, so the " +
                    "lock cannot float.";
            return false;
        }
        if (!IsReference(reference))
        {
            error = $"'{reference}' is not a tag or commit name frog accepts (letters, digits and . _ + - /).";
            return false;
        }
        source = new FletGitSource(url, reference);
        return true;
    }

    private static bool IsGitHubName(string name) =>
        name.Length is > 0 and <= 100 && name[0] != '.' && name[0] != '-' &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool IsReference(string reference) =>
        reference.Length <= 200 && reference[0] != '-' && reference[0] != '/' && reference[^1] != '/' &&
        !reference.Contains("..", StringComparison.Ordinal) && !reference.Contains("//", StringComparison.Ordinal) &&
        !reference.EndsWith(".lock", StringComparison.Ordinal) &&
        reference.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '+' or '-' or '/');
}
