namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// File URI conversion for the tests, written independently of the server's own conversion so
/// that a bug on one side cannot be cancelled out by the same bug on the other.
/// </summary>
public static class DocumentUri
{
    /// <summary>
    /// Converts an absolute file system path to a <c>file://</c> URI, spelled as the protocol layer spells it on the
    /// way back: the long name of the path (no 8.3 segment) and, on Windows, a lower-case drive letter
    /// (<c>file:///c:/...</c>). Tests that compare URIs as strings then compare like with like.
    /// </summary>
    public static string FromPath(string path)
    {
        string full = TempPaths.Canonical(path);
        if (OperatingSystem.IsWindows() && full.Length > 1 && full[1] == ':')
            full = char.ToLowerInvariant(full[0]) + full[1..];
        return new Uri(full).AbsoluteUri;
    }

    /// <summary>Converts a <c>file://</c> URI back to a local path.</summary>
    public static string ToPath(string uri) => new Uri(uri).LocalPath;

    /// <summary>
    /// Whether two <c>file://</c> URIs name the same file. On Windows the protocol layer writes the drive letter in
    /// lower case (<c>file:///c:/...</c>) whatever the client sent, so the tests that are not about that spelling
    /// compare files, not strings.
    /// </summary>
    public static bool Same(string? left, string? right) =>
        left is not null && right is not null
        && string.Equals(ToPath(left), ToPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
