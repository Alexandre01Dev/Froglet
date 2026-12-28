using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Native;

/// <summary>
/// Checks Git sources out with the installed <c>git</c>, for <see cref="FrogGitSources"/>: a shallow fetch of exactly
/// the tag (<c>refs/tags/&lt;tag&gt;</c>, never a branch) or the commit, a detached checkout, and the <c>.git</c> folder
/// removed so only the tree is packed. No prompt (<c>GIT_TERMINAL_PROMPT=0</c>), no LFS download, no line-ending
/// conversion, no submodules — and nothing in the repository runs: a fetch and a checkout execute no hook of it.
/// Checkouts live in a temporary folder until the fetcher is disposed; the same source is checked out once.
/// </summary>
/// <param name="git">Path to the Git executable. Defaults to the one on PATH.</param>
/// <param name="timeout">Time limit per Git command. Defaults to five minutes.</param>
/// <param name="root">Where the checkouts go (tests); a new temporary folder by default.</param>
public sealed class FrogGitFetcher(string? git = null, TimeSpan? timeout = null, string? root = null) : IFrogGitFetcher, IDisposable
{
    private readonly string _root = root ?? Path.Combine(Path.GetTempPath(), "frog-git-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, FrogGitCheckout> _checkouts = new(StringComparer.Ordinal);
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(5);
    private FrogTool? _git;

    public async Task<FrogGitCheckout> CheckoutAsync(FletGitSource source, string? commit, CancellationToken cancellationToken)
    {
        string key = source.Spec + "#" + commit;
        if (_checkouts.TryGetValue(key, out FrogGitCheckout? known))
            return known;

        FrogTool tool = _git ??= (git is null ? FrogNativeTools.ResolveExecutable("git") : FrogNativeTools.ResolveExecutable(git)) is { } path
            ? new FrogTool(path, git is null ? "PATH" : "--git")
            : throw new FrogPackageException(
                $"{source.Spec} is a Git source, and git was not found{(git is null ? " on PATH" : $" at '{git}'")}.",
                OperatingSystem.IsMacOS() ? "Install it with: xcode-select --install" : "Install git with your package manager.");

        string directory = Path.Combine(_root, _checkouts.Count.ToString("D3"));
        Directory.CreateDirectory(directory);
        await Git(tool, directory, source, cancellationToken, "init", "-q").ConfigureAwait(false);

        string wanted = commit ?? (source.IsCommit ? source.Ref : "refs/tags/" + source.Ref);
        string target = "FETCH_HEAD^{commit}";
        FrogProcessResult fetched = await Run(tool, directory, source, cancellationToken,
            "fetch", "-q", "--depth", "1", "--no-tags", source.Url, wanted).ConfigureAwait(false);
        if (fetched.ExitCode != 0 && (commit is not null || source.IsCommit))
        {
            // Some servers do not give out an unadvertised commit: take the tags and look for it among them.
            fetched = await Run(tool, directory, source, cancellationToken, "fetch", "-q", "--no-tags", source.Url,
                "+refs/tags/*:refs/tags/*").ConfigureAwait(false);
            target = wanted;
        }
        if (fetched.ExitCode != 0)
        {
            string error = fetched.Error.Trim();
            if (commit is null && !source.IsCommit && error.Contains("couldn't find remote ref", StringComparison.OrdinalIgnoreCase))
            {
                throw new FrogPackageException(
                    $"'{source.Ref}' is not a tag of {source.Url}. A Git source takes a tag or a commit — never a branch, " +
                    "which would make the lock float.",
                    "Tag a release (git tag v1.0.0 && git push --tags), or name a full commit hash.");
            }
            throw new FrogPackageException($"git could not fetch {source.Spec}{(commit is null ? "" : $" at {commit[..12]}")}:\n  {error}");
        }

        await Git(tool, directory, source, cancellationToken, "-c", "advice.detachedHead=false", "checkout", "-q", "--detach",
            target).ConfigureAwait(false);
        string resolved = (await Run(tool, directory, source, cancellationToken, "rev-parse", "HEAD").ConfigureAwait(false)).Output.Trim();
        if (commit is not null && resolved != commit)
            throw new FrogPackageException($"git checked out {resolved} for {source.Spec}, not the locked commit {commit}.");
        DeleteTree(Path.Combine(directory, ".git"));

        FrogGitCheckout checkout = new(directory, resolved);
        _checkouts[key] = checkout;
        return checkout;
    }

    private async Task Git(FrogTool tool, string directory, FletGitSource source, CancellationToken cancellationToken,
        params string[] arguments)
    {
        FrogProcessResult result = await Run(tool, directory, source, cancellationToken, arguments).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new FrogPackageException($"git {arguments.Last()} failed for {source.Spec}:\n  {result.Error.Trim()}");
    }

    private async Task<FrogProcessResult> Run(FrogTool tool, string directory, FletGitSource source,
        CancellationToken cancellationToken, params string[] arguments)
    {
        string scheme = Scheme(source);
        Dictionary<string, string> environment = FetchEnvironment(scheme);
        // git never looks above the checkout for a repository (before `init`, a foreign .git in a parent folder, such as
        // /tmp/.git, would otherwise lend it its config: core.sshCommand, hooks, fsmonitor).
        environment["GIT_CEILING_DIRECTORIES"] = CeilingOf(directory);
        if (scheme == "ssh" && await SshCommandAsync(tool, directory, cancellationToken).ConfigureAwait(false) is { } ssh)
            environment["GIT_SSH_COMMAND"] = ssh;
        string hooks = Path.Combine(_root, ".no-hooks");
        Directory.CreateDirectory(hooks);
        return await FrogProcess.RunAsync(tool.Path, [.. Options(scheme, hooks), .. arguments],
            directory, _timeout, environment, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The environment of every git frog runs for a fetch over <paramref name="scheme"/>.</summary>
    public static Dictionary<string, string> FetchEnvironment(string scheme) => new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_LFS_SKIP_SMUDGE"] = "1",
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        // Only the source's own transport: no ext::, fd:: or a redirect to another scheme.
        ["GIT_ALLOW_PROTOCOL"] = scheme
    };

    /// <summary>
    /// The options before every git command of a fetch over <paramref name="scheme"/>: no submodules, no hooks (an
    /// empty folder of frog's), no transport but the source's own.
    /// </summary>
    public static string[] Options(string scheme, string hooks) =>
    [
        "-c", "core.autocrlf=false", "-c", "core.symlinks=false", "-c", "submodule.recurse=false",
        "-c", "fetch.recurseSubmodules=false", "-c", "core.hooksPath=" + hooks,
        "-c", "protocol.allow=never", "-c", $"protocol.{scheme}.allow=always"
    ];

    /// <summary>The one transport a fetch of <paramref name="source"/> may use.</summary>
    public static string Scheme(FletGitSource source) =>
        source.Url.StartsWith("ssh://", StringComparison.Ordinal) ? "ssh" :
        source.Url.StartsWith("file://", StringComparison.Ordinal) ? "file" :
        source.Url.StartsWith("http://", StringComparison.Ordinal) ? "http" : "https";

    private string? _sshCommand;
    private bool _sshCommandRead;

    /// <summary>
    /// The ssh command for an <c>ssh://</c> source: the user's own (<c>GIT_SSH_COMMAND</c>, else git's
    /// <c>core.sshCommand</c>, else <c>ssh</c>) with <c>-o BatchMode=yes</c> added, so that a missing key or an unknown
    /// host fails instead of asking. Host keys are checked as the user's ssh is set up: frog never relaxes
    /// <c>StrictHostKeyChecking</c>. Null when <c>GIT_SSH</c> names another program (PuTTY's plink…), left as it is.
    /// </summary>
    private async Task<string?> SshCommandAsync(FrogTool tool, string directory, CancellationToken cancellationToken)
    {
        if (_sshCommandRead)
            return _sshCommand;
        _sshCommandRead = true;
        string? command = Environment.GetEnvironmentVariable("GIT_SSH_COMMAND");
        if (string.IsNullOrWhiteSpace(command))
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GIT_SSH")))
                return null;
            // The user's own setting only (--global: ~/.gitconfig and its XDG twin), never a repository's: this runs
            // before the checkout is a repository, where git would otherwise look for one in the parent folders.
            FrogProcessResult configured = await FrogProcess.RunAsync(tool.Path, ["config", "--global", "--get", "core.sshCommand"],
                directory, _timeout, new Dictionary<string, string>
                {
                    ["GIT_CONFIG_NOSYSTEM"] = "1",
                    ["GIT_CEILING_DIRECTORIES"] = CeilingOf(directory)
                }, cancellationToken).ConfigureAwait(false);
            command = configured.ExitCode == 0 && configured.Output.Trim().Length > 0 ? configured.Output.Trim() : "ssh";
        }
        return _sshCommand = WithBatchMode(command);
    }

    /// <summary>
    /// The <c>GIT_CEILING_DIRECTORIES</c> for a git run in <paramref name="directory"/>: its parent, so git looks for a
    /// repository in the checkout itself and nowhere above it.
    /// </summary>
    public static string CeilingOf(string directory) =>
        Path.GetDirectoryName(Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        ?? Path.GetFullPath(directory);

    /// <summary>The ssh command with <c>-o BatchMode=yes</c> after it (ssh takes the first value an option is given).</summary>
    public static string WithBatchMode(string command) => command.Trim() + " -o BatchMode=yes";

    /// <summary>Deletes a folder git wrote, whose object files it marks read-only (which Windows refuses to delete).</summary>
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
            return;
        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(path, recursive: true);
    }

    public void Dispose()
    {
        try
        {
            DeleteTree(_root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
