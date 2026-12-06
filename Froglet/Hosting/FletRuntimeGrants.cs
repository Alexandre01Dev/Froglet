using Froglet.ProjectSystem;

namespace Froglet.Hosting;

/// <summary>
/// What a running program may reach of the network, the files and the environment, checked where the operation is
/// done (the host modules, on the VM and on IL alike): the run-time half of the capabilities, after the compile-time
/// half (<c>capabilities</c>, <c>forbid</c>) decided which code may reach a module at all.
/// </summary>
/// <remarks>
/// <para>
/// An application grants with the <c>capability</c> statements LilyFrame's hosts already read (FROGLET_SPEC.md
/// §15.4.8), relative folders taken from the manifest's folder:
/// </para>
/// <code>
/// project app {
///     capability net "localhost:8080", "api.example.com:443"  // endpoints: host:port, host (any port), *:port, *.domain
///     capability fs "saves"                                    // read and write, in that folder and below
///     capability fs-read "assets", "config"                    // read only
///     capability env HOME, "FROG_*"                            // these variables (a trailing * is a prefix)
/// }
/// </code>
/// <para>
/// A manifest still in the line format writes them as lines, unquoted (<c>capability net localhost:8080</c>).
/// </para>
/// <para>
/// <c>capability net</c> without words grants every endpoint, <c>capability fs</c> and <c>fs-read</c> without words the
/// manifest's folder, <c>capability env</c> without words every variable. A capability without a line is refused:
/// <see cref="FromManifest"/> grants nothing the manifest does not write. An embedder that builds a host without
/// grants gets <see cref="Unrestricted"/>: its own program, its own decision.
/// </para>
/// <para>
/// A folder is compared once every link and junction in both paths is resolved, so a link inside a granted folder
/// that points outside it is outside it. Device and network-share paths are never granted. What no check can see:
/// a hard link to a file outside the folder, and a link swapped between the check and the open.
/// </para>
/// </remarks>
public sealed class FletRuntimeGrants
{
    /// <summary>The capability names whose <c>capability</c> lines this class reads.</summary>
    public static IReadOnlyList<string> Names { get; } = [FletCapabilities.Net, FletCapabilities.Fs, FsRead, FletCapabilities.Env];

    /// <summary>The read-only folder capability, as LilyFrame names it.</summary>
    public const string FsRead = "fs-read";

    /// <summary>The failure code of an operation the grants refuse.</summary>
    public const string RefusedCode = "FLET3006";

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly bool _unrestricted;
    private readonly IReadOnlyList<FletNetGrant>? _net;
    private readonly IReadOnlyList<string> _writeFolders;
    private readonly IReadOnlyList<string> _readFolders;
    private readonly IReadOnlyList<string>? _env;

    private FletRuntimeGrants(bool unrestricted, IReadOnlyList<FletNetGrant>? net, IReadOnlyList<string> writeFolders,
        IReadOnlyList<string> readFolders, IReadOnlyList<string>? env, string? baseDirectory)
    {
        _unrestricted = unrestricted;
        _net = net;
        _writeFolders = writeFolders;
        _readFolders = readFolders;
        _env = env;
        BaseDirectory = baseDirectory;
    }

    /// <summary>Everything is allowed: a host its embedder built without grants.</summary>
    public static FletRuntimeGrants Unrestricted { get; } = new(true, null, [], [], null, null);

    /// <summary>Nothing is allowed: no network, no file, no variable.</summary>
    public static FletRuntimeGrants None { get; } = new(false, null, [], [], null, null);

    /// <summary>Whether nothing is checked.</summary>
    public bool IsUnrestricted => _unrestricted;

    /// <summary>The folder relative file paths of the program are taken from (the manifest's), or null for the process's.</summary>
    public string? BaseDirectory { get; }

    /// <summary>The endpoints granted, or null when the network is refused (empty: every endpoint).</summary>
    public IReadOnlyList<FletNetGrant>? Net => _unrestricted ? [] : _net;

    /// <summary>The folders granted to read and write, resolved.</summary>
    public IReadOnlyList<string> WriteFolders => _writeFolders;

    /// <summary>The folders granted to read only, resolved.</summary>
    public IReadOnlyList<string> ReadFolders => _readFolders;

    /// <summary>The variable names granted (a trailing <c>*</c> is a prefix), or null when none is (empty: every one).</summary>
    public IReadOnlyList<string>? Env => _unrestricted ? [] : _env;

    /// <summary>The manifest's file name, which the refusals tell to edit: <c>project.pad</c>, or the old name it still has.</summary>
    public string ManifestName { get; private init; } = FletProjectManifest.DefaultFileName;

    /// <summary>
    /// Who the grants belong to when no manifest of the person's says them: <c>the tool alice.fmt</c>. A refusal then says
    /// the grant is not in that tool's sandbox instead of telling to edit a manifest the person does not own.
    /// </summary>
    public string? Holder { get; private init; }

    private string Fix(string addition) => Holder is null ? addition : $"{Holder} does not ask for it in its sandbox.";

    /// <summary>
    /// The grants of a manifest's <c>capability net|fs|fs-read|env</c> statements (<c>capability net "localhost:8080"</c>
    /// in the project block, <c>capability net localhost:8080</c> in a line); a capability without one is refused.
    /// Errors (a malformed endpoint, a folder that is a device or a share) are given with their line.
    /// </summary>
    public static FletRuntimeGrants FromManifest(FletProjectManifest manifest, out IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string baseDirectory = Path.GetDirectoryName(Path.GetFullPath(manifest.FilePath))!;
        List<string> problems = [];
        List<FletNetGrant>? net = null;
        List<string> write = [];
        List<string> read = [];
        List<string>? env = null;
        foreach (FletCapabilityRequest request in manifest.Platforms.Capabilities)
        {
            string where = $"line {request.Line} of {Path.GetFileName(manifest.FilePath)}";
            IReadOnlyList<string> words = request.Words.Select(word => word.Text).ToArray();
            switch (request.Name)
            {
                case FletCapabilities.Net:
                    net = [];
                    foreach (string word in words)
                    {
                        if (FletNetGrant.TryParse(word, out FletNetGrant? grant, out string? error))
                            net.Add(grant!);
                        else
                            problems.Add($"{where}: {error}");
                    }
                    break;
                case FletCapabilities.Fs:
                case FsRead:
                    List<string> folders = request.Name == FsRead ? read : write;
                    foreach (string word in words.Count == 0 ? ["."] : words)
                    {
                        if (TryResolveFolder(word, baseDirectory, out string? folder, out string? error))
                            folders.Add(folder!);
                        else
                            problems.Add($"{where}: {error}");
                    }
                    break;
                case FletCapabilities.Env:
                    env = [];
                    foreach (string word in words)
                    {
                        if (IsVariablePattern(word))
                            env.Add(word);
                        else
                            problems.Add($"{where}: '{word}' is not an environment variable name (letters, digits, " +
                                "'_', and a trailing '*' for a prefix).");
                    }
                    break;
            }
        }
        errors = problems;
        return new FletRuntimeGrants(false, net, write, read, env, baseDirectory)
        {
            ManifestName = Path.GetFileName(manifest.FilePath) is { Length: > 0 } name && name[0] != '<'
                ? name
                : FletProjectManifest.DefaultFileName
        };
    }

    /// <summary>Grants built in code, for an embedder or a test: the same rules as <see cref="FromManifest"/>.</summary>
    public static FletRuntimeGrants Create(string baseDirectory, IEnumerable<string>? net = null,
        IEnumerable<string>? writeFolders = null, IEnumerable<string>? readFolders = null, IEnumerable<string>? env = null,
        string? holder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        baseDirectory = Path.GetFullPath(baseDirectory);
        List<FletNetGrant>? endpoints = net?.Select(word => FletNetGrant.TryParse(word, out FletNetGrant? grant, out string? error)
            ? grant! : throw new ArgumentException(error, nameof(net))).ToList();
        List<string> Folders(IEnumerable<string>? words, string name) => (words ?? []).Select(word =>
            TryResolveFolder(word, baseDirectory, out string? folder, out string? error)
                ? folder! : throw new ArgumentException(error, name)).ToList();
        List<string>? variables = env?.Select(word => IsVariablePattern(word)
            ? word : throw new ArgumentException($"'{word}' is not an environment variable name.", nameof(env))).ToList();
        return new FletRuntimeGrants(false, endpoints, Folders(writeFolders, nameof(writeFolders)),
            Folders(readFolders, nameof(readFolders)), variables, baseDirectory) { Holder = holder };
    }

    /// <summary>
    /// Null when the program may listen on (or connect to) <paramref name="host"/>:<paramref name="port"/>, else why
    /// not. A null <paramref name="port"/> is one the host imposed, which only the host part is checked against.
    /// </summary>
    public string? CheckNet(string host, int? port)
    {
        if (_unrestricted)
            return null;
        if (_net is null)
            return $"the network ({host}{(port is null ? "" : ":" + port)}) is not granted: " +
                Fix($"add 'capability net {Quote(host + (port is null ? "" : ":" + port))}' to {ManifestName}.");
        if (_net.Count == 0 || _net.Any(grant => grant.Matches(host, port)))
            return null;
        string endpoint = port is null ? host : $"{host}:{port}";
        return $"{endpoint} is not among the endpoints granted ({string.Join(", ", _net)}): " +
            Fix($"add it to the 'capability net' line of {ManifestName}.");
    }

    /// <summary>Null when the program may read <paramref name="path"/>, else why not.</summary>
    public string? CheckRead(string path) => CheckFile(path, write: false);

    /// <summary>Null when the program may create, change or delete <paramref name="path"/>, else why not.</summary>
    public string? CheckWrite(string path) => CheckFile(path, write: true);

    /// <summary>Null when the program may read the variable <paramref name="name"/>, else why not.</summary>
    public string? CheckEnv(string name)
    {
        if (_unrestricted)
            return null;
        if (_env is null)
            return $"the environment ({name}) is not granted: " + Fix($"add 'capability env {name}' to {ManifestName}.");
        if (_env.Count == 0 || _env.Any(pattern => pattern.EndsWith('*')
                ? name.StartsWith(pattern[..^1], StringComparison.Ordinal)
                : string.Equals(name, pattern, StringComparison.Ordinal)))
            return null;
        return $"the variable '{name}' is not among those granted ({string.Join(", ", _env)}): " +
            Fix($"add it to the 'capability env' line of {ManifestName}.");
    }

    /// <summary>
    /// A value as the manifest writes it: quoted in the project block of <c>project.pad</c>, bare in a line of the
    /// legacy <c>froglet.fletproj</c>.
    /// </summary>
    private string Quote(string value) =>
        FletProjectManifest.IsLegacyFileName(ManifestName) ? value : $"\"{value}\"";

    /// <summary>The program's path made absolute against <see cref="BaseDirectory"/>.</summary>
    public string FullPath(string path) =>
        BaseDirectory is null ? Path.GetFullPath(path) : Path.GetFullPath(path, BaseDirectory);

    private string? CheckFile(string path, bool write)
    {
        if (_unrestricted)
            return null;
        string verb = write ? "write" : "read";
        if (path.Contains('\0'))
            return $"'{path.Replace("\0", "\\0", StringComparison.Ordinal)}' is not a path: it holds a NUL character.";
        if (IsDeviceOrShare(path))
            return $"'{path}' is a device or a network share, which is never granted.";
        string resolved;
        try
        {
            resolved = Resolve(FullPath(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException)
        {
            return $"'{path}' cannot be resolved: {exception.Message}";
        }
        if (IsDeviceOrShare(resolved))
            return $"'{path}' leads to a device ('{resolved}'), which is never granted.";
        List<string> folders = write ? [.. _writeFolders] : [.. _writeFolders, .. _readFolders];
        if (folders.Any(folder => IsUnder(resolved, folder)))
            return null;
        string folder = Quote("<folder>");
        string line = write ? $"capability fs {folder}" : $"capability fs-read {folder} (or capability fs {folder})";
        if (write && _readFolders.Any(folder => IsUnder(resolved, folder)))
            return $"'{path}' may only be read: it is in a 'capability fs-read' folder; " + Fix($"add '{line}' to {ManifestName} to change it.");
        if (folders.Count == 0)
            return $"files are not granted: '{path}' cannot be {(write ? "written" : "read")}; " + Fix($"add '{line}' to {ManifestName}.");
        return $"'{path}' is outside the folders granted to {verb} ({string.Join(", ", folders)}); " + Fix($"add '{line}' to {ManifestName}.");
    }

    private static bool TryResolveFolder(string word, string baseDirectory, out string? folder, out string? error)
    {
        folder = null;
        if (word.Contains('\0'))
        {
            error = $"'{word.Replace("\0", "\\0", StringComparison.Ordinal)}' is not a folder: it holds a NUL character.";
            return false;
        }
        if (IsDeviceOrShare(word))
        {
            error = $"'{word}' is a device or a network share, which is never granted.";
            return false;
        }
        try
        {
            folder = Resolve(Path.GetFullPath(word, baseDirectory));
            if (IsDeviceOrShare(folder))
            {
                error = $"'{word}' leads to a device ('{folder}'), which is never granted.";
                folder = null;
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException)
        {
            error = $"the folder '{word}' cannot be resolved: {exception.Message}";
            return false;
        }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or below it, both resolved.</summary>
    internal static bool IsUnder(string path, string folder)
    {
        string root = Path.TrimEndingDirectorySeparator(folder);
        if (string.Equals(Path.TrimEndingDirectorySeparator(path), root, PathComparison))
            return true;
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, PathComparison);
    }

    /// <summary>
    /// A path that names a device or a share, never granted: <c>\\?\</c>, <c>\\.\</c>, <c>\\server\share</c>,
    /// <c>//server</c> and a reserved name (<c>NUL</c>, <c>COM1</c>…) on Windows; <c>/dev</c>, <c>/proc</c> and
    /// <c>/sys</c> elsewhere (<c>/proc/self/environ</c> would read the whole environment).
    /// </summary>
    internal static bool IsDeviceOrShare(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
                   path.StartsWith(@"\/", StringComparison.Ordinal) || path.StartsWith(@"/\", StringComparison.Ordinal) ||
                   path.Split('\\', '/').Any(part => IsReservedWindowsName(part.TrimEnd('.', ' ')));
        }
        string full = Path.GetFullPath(path, "/");
        return new[] { "/dev", "/proc", "/sys" }.Any(device => IsUnder(full, device));
    }

    private static bool IsReservedWindowsName(string part)
    {
        int dot = part.IndexOf('.');
        string upper = (dot >= 0 ? part[..dot] : part).TrimEnd(' ').ToUpperInvariant();
        return upper is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
               (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)) &&
                char.IsAsciiDigit(upper[3]) && upper[3] != '0');
    }

    /// <summary>
    /// The path with every link and junction among its existing parts replaced by its final target; the parts that do
    /// not exist yet (a file about to be written) are kept as written.
    /// </summary>
    internal static string Resolve(string fullPath)
    {
        int hops = 0;
        string path = fullPath;
        while (true)
        {
            string current = Path.GetPathRoot(path) ?? throw new ArgumentException($"'{path}' has no root.");
            string[] parts = path[current.Length..].Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            string? retargeted = null;
            for (int index = 0; index < parts.Length; index++)
            {
                string next = Path.Combine(current, parts[index]);
                // A link counts even when it leads nowhere yet: writing through a dangling link creates its target.
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if (info.LinkTarget is not null)
                {
                    if (++hops > 40)
                        throw new IOException($"too many links under '{fullPath}'.");
                    FileSystemInfo target = info.ResolveLinkTarget(returnFinalTarget: true) ??
                        throw new IOException($"the link '{next}' leads nowhere.");
                    // The target may itself sit under links: start again from it, with the rest of the path.
                    string rest = string.Join(Path.DirectorySeparatorChar, parts[(index + 1)..]);
                    string resolvedTarget = Path.GetFullPath(target.FullName);
                    retargeted = rest.Length == 0 ? resolvedTarget : Path.GetFullPath(Path.Combine(resolvedTarget, rest));
                    break;
                }
                current = next;
            }
            if (retargeted is null)
                return current;
            path = retargeted;
        }
    }

    internal static bool IsVariablePattern(string word)
    {
        string name = word.EndsWith('*') ? word[..^1] : word;
        return name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    }
}

/// <summary>One endpoint of a <c>capability net</c> line: a host (or <c>*</c>, or <c>*.domain</c>) and a port (or any).</summary>
public sealed record FletNetGrant(string Host, int? Port)
{
    /// <summary>
    /// Reads <c>host:port</c>, <c>host</c>, <c>*:port</c>, <c>*.domain[:port]</c>, <c>[::1]:port</c> and an origin
    /// (<c>https://api.example.com</c>, whose port is its scheme's when it gives none), as LilyFrame's lines write them.
    /// </summary>
    public static bool TryParse(string word, out FletNetGrant? grant, out string? error)
    {
        grant = null;
        error = null;
        string text = word.Trim();
        int? schemePort = null;
        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            schemePort = text[..scheme].ToLowerInvariant() switch
            {
                "http" or "ws" => 80,
                "https" or "wss" => 443,
                _ => null
            };
            if (schemePort is null)
            {
                error = $"'{word}': only http, https, ws and wss origins are endpoints.";
                return false;
            }
            text = text[(scheme + 3)..];
            int slash = text.IndexOf('/');
            if (slash >= 0)
                text = text[..slash];
        }
        string host;
        string? portText = null;
        if (text.StartsWith('['))
        {
            int close = text.IndexOf(']');
            if (close < 0)
            {
                error = $"'{word}': an IPv6 address ends with ']'.";
                return false;
            }
            host = text[1..close];
            if (close + 1 < text.Length)
            {
                if (text[close + 1] != ':')
                {
                    error = $"'{word}' is not host:port.";
                    return false;
                }
                portText = text[(close + 2)..];
            }
        }
        else
        {
            int colon = text.LastIndexOf(':');
            if (colon >= 0 && text.IndexOf(':') != colon)
            {
                error = $"'{word}': write an IPv6 address in brackets, as [::1]:8080.";
                return false;
            }
            host = colon >= 0 ? text[..colon] : text;
            portText = colon >= 0 ? text[(colon + 1)..] : null;
        }
        if (host.Length == 0 || !IsHostPattern(host))
        {
            error = $"'{word}' is not an endpoint: write host:port, host, *:port or *.domain.";
            return false;
        }
        int? port = schemePort;
        if (portText is not null && portText != "*")
        {
            if (!int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                    out int parsed) || parsed is < 1 or > 65535)
            {
                error = $"'{word}': the port must be a number from 1 to 65535, or *.";
                return false;
            }
            port = parsed;
        }
        else if (portText == "*")
        {
            port = null;
        }
        grant = new FletNetGrant(host.ToLowerInvariant(), port);
        return true;
    }

    /// <summary>Whether this grant covers <paramref name="host"/> on <paramref name="port"/> (null: a port the host chose).</summary>
    public bool Matches(string host, int? port)
    {
        if (Port is not null && port is not null && Port != port)
            return false;
        string wanted = host.Trim().TrimStart('[').TrimEnd(']').ToLowerInvariant();
        if (Host == "*")
            return true;
        if (Host.StartsWith("*.", StringComparison.Ordinal))
            return wanted.EndsWith(Host[1..], StringComparison.Ordinal) && wanted.Length > Host.Length - 1;
        return Host == wanted || (IsLoopback(Host) && IsLoopback(wanted));
    }

    public override string ToString() =>
        (Host.Contains(':') ? $"[{Host}]" : Host) + (Port is null ? "" : ":" + Port);

    private static bool IsLoopback(string host) => host is "localhost" or "127.0.0.1" or "::1";

    private static bool IsHostPattern(string host)
    {
        if (host == "*")
            return true;
        string rest = host.StartsWith("*.", StringComparison.Ordinal) ? host[2..] : host;
        return rest.Length > 0 && rest.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or ':' or '_');
    }
}
