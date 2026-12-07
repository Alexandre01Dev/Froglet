using Froglet.Packages;

namespace Froglet.Packages.Native;

/// <summary>What <see cref="FrogGitSourceProbe"/> found: the source to record, or why none is.</summary>
/// <param name="Source">The commit and tag to send with the publish, or null.</param>
/// <param name="Note">Why nothing is recorded, when the folder is a Git work tree but its state does not allow it.</param>
public sealed record FrogGitSourceProbeResult(FrogPublishedSource? Source, string? Note);

/// <summary>
/// The commit and tag <c>frog publish</c> records for a version (<see cref="FrogSources"/>), read with the installed
/// <c>git</c> in the package's folder: <c>HEAD</c>'s full hash, and the tag on it that names the version
/// (<c>v1.2.0</c>, <c>1.2.0</c>, then any tag ending with the version, then the first other). Nothing is recorded
/// outside a work tree, without git, or when the package's folder has changes git sees (tracked or not): the archive
/// would not be that commit's tree. Read-only commands only, with the file system monitor off and no prompt.
/// </summary>
public static class FrogGitSourceProbe
{
    public static async Task<FrogGitSourceProbeResult> ReadAsync(string directory, string version, string? git = null,
        CancellationToken cancellationToken = default)
    {
        if (FrogNativeTools.ResolveExecutable(git ?? "git") is not { } tool)
            return new(null, null);
        Dictionary<string, string> environment = new() { ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_OPTIONAL_LOCKS"] = "0" };
        async Task<FrogProcessResult> Git(params string[] arguments) =>
            await FrogProcess.RunAsync(tool, ["-c", "core.fsmonitor=false", .. arguments], directory, TimeSpan.FromSeconds(20),
                environment, cancellationToken).ConfigureAwait(false);

        FrogProcessResult inside = await Git("rev-parse", "--is-inside-work-tree").ConfigureAwait(false);
        if (inside.ExitCode != 0 || inside.Output.Trim() != "true")
            return new(null, null);
        FrogProcessResult status = await Git("status", "--porcelain", "--", ".").ConfigureAwait(false);
        if (status.ExitCode != 0)
            return new(null, null);
        if (status.Output.Trim().Length > 0)
            return new(null, "the folder has changes Git has not committed: the version's commit is not recorded");
        FrogProcessResult head = await Git("rev-parse", "HEAD").ConfigureAwait(false);
        string commit = head.Output.Trim();
        if (head.ExitCode != 0 || !FrogSources.IsCommit(commit))
            return new(null, null);
        FrogProcessResult tags = await Git("tag", "--points-at", "HEAD").ConfigureAwait(false);
        string? tag = tags.ExitCode == 0 ? TagFor(tags.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), version) : null;
        return new(new FrogPublishedSource(commit, tag), null);
    }

    /// <summary>The tag of <paramref name="tags"/> that names <paramref name="version"/> best, or null.</summary>
    public static string? TagFor(IEnumerable<string> tags, string version)
    {
        string[] valid = tags.Where(FrogSources.IsTag).ToArray();
        return valid.FirstOrDefault(tag => tag == "v" + version) ??
               valid.FirstOrDefault(tag => tag == version) ??
               valid.FirstOrDefault(tag => tag.EndsWith(version, StringComparison.Ordinal)) ??
               valid.OrderBy(tag => tag, StringComparer.Ordinal).FirstOrDefault();
    }
}
