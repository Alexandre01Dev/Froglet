using Froglet.LanguageServer.Engine;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Froglet.LanguageServer.Handlers;

/// <summary>Request payload for <c>froglet/contractAccess</c>: the documents an editor is about to show.</summary>
public sealed class ContractAccessParams
{
    public List<string> Uris { get; set; } = [];
}

/// <summary>How an editor must open one document.</summary>
public sealed class ContractAccessEntry
{
    public string Uri { get; set; } = string.Empty;

    /// <summary>True for a contract the user does not own: open it read-only.</summary>
    public bool ReadOnly { get; set; }

    /// <summary><c>user</c>, <c>bundled</c>, <c>generated</c>, <c>rendered</c> or <c>package</c>.</summary>
    public string Owner { get; set; } = "user";

    /// <summary>Why, in words an editor may show the user.</summary>
    public string Reason { get; set; } = string.Empty;
}

/// <summary>Reply payload for <c>froglet/contractAccess</c>, one entry per requested URI, in order.</summary>
public sealed class ContractAccessResult
{
    public List<ContractAccessEntry> Contracts { get; set; } = [];
}

/// <summary>
/// Answers <c>froglet/contractAccess</c>: which documents an editor must open read-only.
/// </summary>
/// <remarks>
/// The rule is <see cref="ContractAccess"/>, kept in the server so VS Code, Neovim and JetBrains apply one decision
/// instead of three readings of a path. Announced as <c>experimental.frogletContractAccess</c> in the
/// <c>initialize</c> result, so a client never asks a server that would not answer.
/// </remarks>
public static class ContractAccessEndpoint
{
    public const string Method = "froglet/contractAccess";

    /// <summary>The experimental capability that announces the request.</summary>
    public const string Capability = "frogletContractAccess";

    public static ContractAccessResult Describe(ContractAccessParams request) => new()
    {
        Contracts = request.Uris.Select(uri =>
        {
            string path;
            try
            {
                path = DocumentUri.Parse(uri).GetFileSystemPath();
            }
            catch (Exception exception) when (exception is UriFormatException or ArgumentException or InvalidOperationException)
            {
                return new ContractAccessEntry { Uri = uri, Reason = "Not a file." };
            }

            ContractAccessInfo access = ContractAccess.Classify(path);
            return new ContractAccessEntry
            {
                Uri = uri,
                ReadOnly = access.IsReadOnly,
                Owner = access.Owner.ToString().ToLowerInvariant(),
                Reason = access.Reason,
            };
        }).ToList(),
    };
}
