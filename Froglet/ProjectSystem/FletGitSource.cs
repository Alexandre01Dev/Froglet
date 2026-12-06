namespace Froglet.ProjectSystem;

/// <summary>
/// A Froglet package taken straight from a Git repository instead of a registry ("Git-first"):
/// <c>dependency gitlib git+https://host/user/repo@v1.2.0</c>, <c>git+https://…@&lt;40-hex commit&gt;</c>, or the
/// shorthand <c>github:user/repo@v1.2.0</c>. Always a tag or a commit — never a branch or a version range, so what a
/// lock pins cannot float. <c>frog</c> checks the tag out, packs the tree exactly as <c>frog publish</c> would, and
/// records the commit and the SHA-256 of that archive in <c>frog.lock</c>.
/// </summary>
/// <param name="Url">
/// The repository: <c>https://…</c>, <c>ssh://[login@]host[:port]/path</c> (keys and known hosts as ssh is set up,
/// never a password in the address), <c>file://…</c> (a local repository) or <c>http://</c> to localhost.
/// </param>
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
        else if (location.StartsWith("git+ssh://", StringComparison.Ordinal))
        {
            url = location["git+".Length..];
            if (CheckSsh(url) is { } sshError)
            {
                error = sshError;
                return false;
            }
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

    /// <summary>
    /// Why an <c>ssh://</c> repository address is refused, or null. Only what ssh and git cannot read as an option: an
    /// optional plain login (no password), a host name or address, a port in digits, and a path of letters, digits and
    /// <c>. _ ~ / -</c>, none of host, login or path segment starting with '-' (an address like
    /// <c>ssh://-oProxyCommand=…</c> would otherwise reach ssh's command line, CVE-2017-1000117). No percent escapes,
    /// which would hide such characters.
    /// </summary>
    private static string? CheckSsh(string url)
    {
        const string refused = "is not an ssh repository frog can fetch: use ssh://[login@]host[:port]/path, with no password, " +
                               "spaces, percent escapes or part starting with '-'.";
        string rest = url["ssh://".Length..];
        int slash = rest.IndexOf('/');
        if (slash <= 0 || slash == rest.Length - 1)
            return $"'{url}' names no repository path. Name a tag or a commit after it: git+ssh://host/path@v1.2.0.";
        string authority = rest[..slash];
        string path = rest[(slash + 1)..];
        if (url.Length > 400 || url.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)) ||
            url.IndexOfAny(['%', '\\', '"', '\'', '`', '$', ';', '&', '|', '?', '#', '[', ']']) >= 0)
            return $"'{url}' {refused}";
        int at = authority.LastIndexOf('@');
        string login = at < 0 ? "" : authority[..at];
        string hostPort = at < 0 ? authority : authority[(at + 1)..];
        if (at >= 0 && (login.Length == 0 || login.Contains(':') || login.Contains('@') || !IsSshWord(login)))
            return login.Contains(':') ? $"'{url}' carries a password: ssh takes keys, never a password in the address." : $"'{url}' {refused}";
        int colon = hostPort.LastIndexOf(':');
        string host = colon < 0 ? hostPort : hostPort[..colon];
        string port = colon < 0 ? "" : hostPort[(colon + 1)..];
        if (!IsSshWord(host) || (colon >= 0 && !(port.Length is > 0 and <= 5 && port.All(char.IsAsciiDigit) && int.Parse(port) is > 0 and < 65536)))
            return $"'{url}' {refused}";
        if (path.Split('/').Any(segment => segment.Length == 0 || segment[0] == '-' || segment is "." or "..") ||
            !path.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '~' or '/' or '-'))
            return $"'{url}' {refused}";
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != "ssh" || uri.Host.Length == 0)
            return $"'{url}' {refused}";
        return null;
    }

    private static bool IsSshWord(string word) =>
        word.Length is > 0 and <= 253 && word[0] != '-' && word[0] != '.' &&
        word.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static bool IsGitHubName(string name) =>
        name.Length is > 0 and <= 100 && name[0] != '.' && name[0] != '-' &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool IsReference(string reference) =>
        reference.Length <= 200 && reference[0] != '-' && reference[0] != '/' && reference[^1] != '/' &&
        !reference.Contains("..", StringComparison.Ordinal) && !reference.Contains("//", StringComparison.Ordinal) &&
        !reference.EndsWith(".lock", StringComparison.Ordinal) &&
        reference.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '+' or '-' or '/');
}
