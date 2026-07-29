namespace Froglet.LanguageServer;

/// <summary>Identity the server reports to clients during the handshake.</summary>
public static class FrogletServerInfo
{
    /// <summary>Name reported in <c>initialize</c>'s <c>serverInfo</c>.</summary>
    public const string Name = "froglet-lsp";

    /// <summary>
    /// Version reported in <c>initialize</c>'s <c>serverInfo</c>.
    /// </summary>
    /// <remarks>
    /// Editor plugins compare this against the version they were built for, so it is bumped
    /// deliberately rather than derived from the assembly version.
    /// </remarks>
    public const string Version = "0.1.0";

    /// <summary>File extensions the server claims to understand.</summary>
    public static readonly string[] SourceExtensions = [".flet", ".fleti"];

    /// <summary>The LSP language identifier editors must use for Froglet documents.</summary>
    public const string LanguageId = "froglet";
}
