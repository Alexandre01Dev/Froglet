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
    public const string Version = "0.2.0";

    /// <summary>
    /// The LSP language identifier of Froglet documents, the root of the registry's Froglet variants. Which files the
    /// server claims, and as what, is the language registry's (Editors/Languages, <c>froglet/languages</c>), not a
    /// list here.
    /// </summary>
    public const string LanguageId = "froglet";
}
