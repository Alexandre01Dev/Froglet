namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// File URI conversion for the tests, written independently of the server's own conversion so
/// that a bug on one side cannot be cancelled out by the same bug on the other.
/// </summary>
public static class DocumentUri
{
    /// <summary>Converts an absolute file system path to a <c>file://</c> URI.</summary>
    public static string FromPath(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    /// <summary>Converts a <c>file://</c> URI back to a local path.</summary>
    public static string ToPath(string uri) => new Uri(uri).LocalPath;
}
