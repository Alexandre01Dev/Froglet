using System.Globalization;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// Collects and validates the library-package lines of a manifest. Diagnostics:
/// FLET1513 name, FLET1514 version, FLET1515 Froglet version, FLET1516 dependency, FLET1512 native
/// library, FLET1517 repeated or malformed metadata line, FLET1518 registry, FLET1519 capabilities,
/// FLET1520 upstream.
/// </summary>
internal sealed partial class FletPackageMetadataBuilder
{
    public const int MaxNameLength = 64;

    public static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "name", "version", "froglet", "description", "license", "author", "repository", "homepage", "keywords",
        "dependency", "native", "registry", "capabilities", "upstream", "command", "sandbox", "tool", "json-errors"
    };

    private string? _name;
    private FletSemanticVersion? _version;
    private Version? _froglet;
    private string? _description;
    private string? _license;
    private readonly List<string> _authors = [];
    private string? _repository;
    private string? _homepage;
    private readonly List<string> _keywords = [];
    private readonly List<FletProjectDependency> _dependencies = [];
    private readonly List<FletNativeLibrary> _natives = [];
    private readonly List<string> _nativeNames = [];
    private readonly HashSet<string> _nativeAuthorizations = new(StringComparer.Ordinal);
    private string? _registry;
    private bool _registrySeen;
    private readonly Dictionary<string, string> _registries = new(StringComparer.Ordinal);
    private readonly List<(FletProjectDependency Dependency, TextSpan Span)> _namedRegistryUses = [];
    private readonly List<string> _capabilities = [];
    private readonly List<string> _optionalCapabilities = [];
    private bool _declaresCapabilities;
    private readonly List<FletPackageUpstream> _upstreams = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private bool _isPack;

    /// <summary>The manifest is a pack's (its block starts with <c>pack</c>): its dependencies are its members.</summary>
    public void MarkPack() => _isPack = true;

    public FletPackageMetadata Build() =>
        _name is null && _version is null && _froglet is null && _description is null && _license is null &&
        _authors.Count == 0 && _repository is null && _homepage is null && _keywords.Count == 0 && _dependencies.Count == 0 &&
        _natives.Count == 0 && _nativeNames.Count == 0 && _registry is null && !_declaresCapabilities &&
        _upstreams.Count == 0 && _downloads.Count == 0 && _sources.Count == 0 && _registries.Count == 0 &&
        _commands.Count == 0 && _sandbox.Count == 0 && _tools.Count == 0 && !_isPack
            ? FletPackageMetadata.Empty
            : new FletPackageMetadata(_name, _version, _froglet, _description, _license, _authors.ToArray(),
                _repository, _keywords.ToArray(), _dependencies.ToArray(), _natives.ToArray(), _registry,
                _nativeNames.ToArray(), FletCapabilities.Normalize(_capabilities), _upstreams.ToArray())
            {
                DeclaresCapabilities = _declaresCapabilities,
                Homepage = _homepage,
                OptionalCapabilities = FletCapabilities.Normalize(_optionalCapabilities),
                IsPack = _isPack,
                NativeDownloads = _downloads.ToArray(),
                NativeSources = _sources.ToArray(),
                Registries = new Dictionary<string, string>(_registries, StringComparer.Ordinal),
                Commands = _commands.ToArray(),
                Sandbox = BuildSandbox(),
                JsonErrors = _jsonErrors.ToArray(),
                Tools = _tools.ToArray()
            };

    /// <summary>
    /// The checks that need the whole manifest: every <c>registry = name</c> of a dependency names an entry of
    /// <c>registries { }</c>, wherever in the file it is declared.
    /// </summary>
    public void Finish(SourceText source, DiagnosticBag diagnostics)
    {
        foreach ((FletProjectDependency dependency, TextSpan span) in _namedRegistryUses)
        {
            if (!_registries.ContainsKey(dependency.Registry!))
            {
                diagnostics.Report("FLET1516",
                    $"'{dependency.Name}' comes from the registry '{dependency.Registry}', which registries {{ }} does not declare" +
                    (_registries.Count == 0 ? "." : $" (it declares {string.Join(", ", _registries.Keys.Order(StringComparer.Ordinal))})."),
                    source, span);
            }
        }
    }

    /// <summary>
    /// <c>registry &lt;url-or-folder&gt;</c>, the default registry, or <c>registry &lt;name&gt; &lt;url-or-folder&gt;</c>, one
    /// entry of <c>registries { }</c>. An HTTP address with credentials, a query or a fragment is refused.
    /// </summary>
    private void ParseRegistry(string[] parts, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length == 2)
        {
            if (_registrySeen)
            {
                diagnostics.Report("FLET1517", "The manifest already declares 'registry'.", source, span);
                return;
            }
            _registrySeen = true;
            if (CheckLocation(parts[1], "registry", source, span, diagnostics))
                _registry = parts[1];
            return;
        }
        if (parts.Length != 3)
        {
            diagnostics.Report("FLET1518",
                "Expected registry = \"<url-or-folder>\", or a named registry: registries { work = \"https://…\" }.", source, span);
            return;
        }
        string name = parts[1];
        if (!FletRegistryAddress.IsValidName(name))
        {
            diagnostics.Report("FLET1518",
                $"'{name}' cannot name a registry: use lowercase letters, digits, '_' and '-', starting with a letter " +
                "(path, git and default are reserved).", source, span);
            return;
        }
        if (_registries.ContainsKey(name))
        {
            diagnostics.Report("FLET1518", $"The registry '{name}' is declared twice.", source, span);
            return;
        }
        if (!CheckLocation(parts[2], $"the registry '{name}'", source, span, diagnostics))
            return;
        string address = FletDependencyLock.RegistryAddress(parts[2]);
        if (_registries.FirstOrDefault(pair => FletDependencyLock.RegistryAddress(pair.Value) == address).Key is { } other)
        {
            // One address, one name: a lock and a token are kept per address, and a package names its registry by address.
            diagnostics.Report("FLET1518", $"The registries '{other}' and '{name}' have the same address.", source, span);
            return;
        }
        _registries[name] = parts[2];
    }

    private static bool CheckLocation(string location, string what, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (FletRegistryAddress.IsHttp(location))
        {
            if (FletRegistryAddress.Normalize(location, out string? error) is null)
            {
                diagnostics.Report("FLET1518", $"Invalid address for {what}: {error}.", source, span);
                return false;
            }
            return true;
        }
        if (location.Contains("://", StringComparison.Ordinal) && !location.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Report("FLET1518",
                $"Invalid address for {what}: '{FletRegistryAddress.Redact(location)}' is neither http(s) nor a folder.", source, span);
            return false;
        }
        return true;
    }

    /// <summary>
    /// Whether <paramref name="name"/> can name a package: <c>owner.name</c>, or a legacy single segment
    /// (<see cref="FletPackageNaming"/>).
    /// </summary>
    public static bool IsValidPackageName(string? name) => FletPackageNaming.IsValid(name);

    /// <summary>Parses a <c>froglet</c> line value: <c>major.minor</c>.</summary>
    public static bool TryParseLanguageVersion(string text, out Version version)
    {
        version = new Version(0, 0);
        string[] parts = text.Split('.');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
            return false;
        version = new Version(major, minor);
        return true;
    }

    /// <summary>
    /// Checks one setting and records it. A diagnostic about the setting goes on <c>span</c> (the line, or the block's
    /// value); one about a dependency's name on <c>nameSpan</c> when given (<c>Json</c> in
    /// <c>dependencies { Json = "^1.0.0" }</c>), so the name is underlined and not the range.
    /// </summary>
    public void ParseLine(
        string[] parts,
        string rest,
        int line,
        SourceText source,
        TextSpan span,
        DiagnosticBag diagnostics,
        TextSpan? nameSpan = null,
        IReadOnlyList<FletManifestWord>? words = null)
    {
        string keyword = parts[0];
        bool repeatable = keyword is "author" or "dependency" or "native" or "upstream" or "registry" or "command" or "sandbox" or "tool" or
            "json-errors";
        if (!repeatable && !_seen.Add(keyword))
        {
            diagnostics.Report("FLET1517", $"The manifest already declares '{keyword}'.", source, span);
            return;
        }

        if (rest.Length == 0)
        {
            diagnostics.Report(keyword switch
            {
                "name" => "FLET1513",
                "version" => "FLET1514",
                "froglet" => "FLET1515",
                "dependency" => "FLET1516",
                "native" => "FLET1512",
                "registry" => "FLET1518",
                "capabilities" => "FLET1519",
                "upstream" => "FLET1520",
                "command" => CommandCode,
                "sandbox" => SandboxCode,
                "tool" => ToolCode,
                "json-errors" => CommandCode,
                _ => "FLET1517"
            }, keyword == "capabilities"
                ? $"'capabilities' needs at least one of {string.Join(", ", FletCapabilities.All)}; a package that " +
                  "reaches nothing outside the program declares no capabilities."
                : $"'{keyword}' needs a value.", source, span);
            return;
        }

        switch (keyword)
        {
            case "name":
                if (parts.Length != 2 || !IsValidPackageName(parts[1]))
                {
                    diagnostics.Report("FLET1513",
                        $"Invalid package name '{rest}': " + (parts.Length == 2
                            ? FletPackageNaming.Refusal(parts[1])
                            : "a name is one word, written owner.name (for example 'frogengine.paged_map')."),
                        source, span);
                    return;
                }
                _name = parts[1];
                return;

            case "version":
                if (parts.Length != 2 || !IsFullSemanticVersion(parts[1], out FletSemanticVersion version))
                {
                    diagnostics.Report("FLET1514",
                        $"Invalid package version '{rest}': expected a full SemVer version such as 1.0.0.", source, span);
                    return;
                }
                _version = version;
                return;

            case "froglet":
                if (parts.Length != 2 || !TryParseLanguageVersion(parts[1], out Version language))
                {
                    diagnostics.Report("FLET1515",
                        $"Invalid Froglet version '{rest}': expected major.minor, such as 0.1.", source, span);
                    return;
                }
                if (!FletLanguageVersion.Supports(language))
                {
                    diagnostics.Report("FLET1515",
                        $"This project requires Froglet {language.ToString(2)}, but this compiler implements " +
                        $"Froglet {FletLanguageVersion.Current.ToString(2)}.", source, span);
                    return;
                }
                _froglet = language;
                return;

            case "description":
                _description = rest;
                return;
            case "license":
                _license = rest;
                return;
            case "author":
                _authors.Add(rest);
                return;
            case "repository":
                _repository = rest;
                return;
            case "homepage":
                _homepage = rest;
                return;
            case "keywords":
                foreach (string word in parts.Skip(1))
                {
                    if (!_keywords.Contains(word, StringComparer.Ordinal))
                        _keywords.Add(word);
                }
                return;

            case "registry":
                ParseRegistry(parts, source, span, diagnostics);
                return;

            case "dependency":
                ParseDependency(parts, line, source, span, nameSpan ?? span, diagnostics);
                return;

            case "native":
                ParseNative(parts, line, source, span, diagnostics);
                return;

            case "capabilities":
                ParseCapabilities(parts, source, span, diagnostics);
                return;

            case "upstream":
                ParseUpstream(parts, line, source, span, diagnostics);
                return;

            case "command":
                ParseCommand(words ?? Plain(parts, span), line, source, span, diagnostics);
                return;

            case "sandbox":
                ParseSandbox(words ?? Plain(parts, span), source, span, diagnostics);
                return;

            case "tool":
                ParseTool(parts, line, source, span, nameSpan ?? span, diagnostics);
                return;

            case "json-errors":
                ParseJsonError(words ?? Plain(parts, span), source, span, diagnostics);
                return;
        }
    }

    /// <summary><c>capabilities net fs</c>: what the package's own code may reach (see <see cref="FletCapabilities"/>).</summary>
    private void ParseCapabilities(string[] parts, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        _declaresCapabilities = true;
        foreach (string word in parts.Skip(1))
        {
            // 'net?': optional, the package works without it (its users may refuse or forbid it).
            bool optional = word.Length > 1 && word.EndsWith('?');
            string capability = optional ? word[..^1] : word;
            if (!FletCapabilities.IsKnown(capability))
            {
                diagnostics.Report("FLET1519",
                    $"Unknown capability '{capability}'; expected one of {string.Join(", ", FletCapabilities.All)}.",
                    source, span);
                continue;
            }
            if (_capabilities.Contains(capability, StringComparer.Ordinal))
            {
                diagnostics.Report("FLET1519", $"Capability '{capability}' is listed twice.", source, span);
                continue;
            }
            _capabilities.Add(capability);
            if (optional)
                _optionalCapabilities.Add(capability);
        }
    }

    /// <summary><c>upstream &lt;source-url&gt; &lt;version&gt;</c>: where repackaged code comes from.</summary>
    private void ParseUpstream(string[] parts, int line, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length != 3 || !IsSourceUrl(parts[1]) || !IsUpstreamVersion(parts[2]))
        {
            diagnostics.Report("FLET1520",
                "Expected an upstream source URL and version, for example " +
                "upstream { url = \"https://sqlite.org/2024/sqlite-amalgamation-3460000.zip\", version = \"3.46.0\" } " +
                "(line format: 'upstream <source-url> <version>'): an http(s) or git URL and the upstream version, " +
                "without spaces.", source, span);
            return;
        }
        if (_upstreams.Any(existing => string.Equals(existing.Url, parts[1], StringComparison.Ordinal)))
        {
            diagnostics.Report("FLET1520", $"Upstream '{parts[1]}' is already declared.", source, span);
            return;
        }
        _upstreams.Add(new FletPackageUpstream(parts[1], parts[2], line));
    }

    private static bool IsSourceUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme is "https" or "http" or "git" or "ssh" &&
        uri.Host.Length > 0;

    private static bool IsUpstreamVersion(string text) =>
        text.Length is > 0 and <= 64 &&
        char.IsAsciiLetterOrDigit(text[0]) &&
        text.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_' or '+');

    private void ParseDependency(string[] parts, int line, SourceText source, TextSpan span, TextSpan nameSpan, DiagnosticBag diagnostics)
    {
        if (parts.Length < 3)
        {
            diagnostics.Report("FLET1516", "Expected a dependency name and version range, for example dependencies { json = \"^1.2.0\" } (line format: 'dependency json ^1.2.0').",
                source, span);
            return;
        }
        string name = parts[1];
        if (!IsValidPackageName(name))
        {
            diagnostics.Report("FLET1516", $"Invalid dependency name '{name}': {FletPackageNaming.Refusal(name)}", source, nameSpan);
            return;
        }
        if (_name is not null && string.Equals(_name, name, StringComparison.Ordinal))
        {
            diagnostics.Report("FLET1516", $"Package '{name}' cannot depend on itself.", source, nameSpan);
            return;
        }
        if (_dependencies.Any(existing => string.Equals(existing.Name, name, StringComparison.Ordinal)))
        {
            diagnostics.Report("FLET1516", $"Dependency '{name}' is already declared.", source, nameSpan);
            return;
        }
        // dependency mylib path ../mylib: a folder, for local development.
        if (parts.Length >= 4 && parts[2] == "path")
        {
            string folder = string.Join(' ', parts.Skip(3));
            if (CheckDependencyPath(folder) is { } pathError)
            {
                diagnostics.Report("FLET1516", $"Invalid path for '{name}': {pathError}", source, span);
                return;
            }
            _dependencies.Add(new FletProjectDependency(name, FletVersionRange.Parse("*"), line) { Path = folder.Replace('\\', '/') });
            return;
        }
        // dependency acme.tools ^1.2 registry work: from that registry only.
        string? registry = null;
        if (parts.Length >= 5 && parts[^2] == "registry")
        {
            registry = parts[^1];
            parts = parts[..^2];
            if (!FletRegistryAddress.IsValidName(registry))
            {
                diagnostics.Report("FLET1516", $"Invalid registry name '{registry}' for '{name}'.", source, span);
                return;
            }
        }
        string rangeText = string.Join(' ', parts.Skip(2));
        if (registry is not null)
        {
            if (FletGitSource.LooksLikeGit(rangeText))
            {
                diagnostics.Report("FLET1516", $"Invalid version range for '{name}': a Git source comes from no registry.", source, span);
                return;
            }
            if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? named, out string? namedError))
            {
                diagnostics.Report("FLET1516", $"Invalid version range for '{name}': {namedError}", source, span);
                return;
            }
            FletProjectDependency dependency = new(name, named!, line) { Registry = registry };
            _dependencies.Add(dependency);
            _namedRegistryUses.Add((dependency, span));
            return;
        }
        if (FletGitSource.LooksLikeGit(rangeText))
        {
            if (!FletGitSource.TryParse(rangeText, out FletGitSource? git, out string? gitError))
            {
                diagnostics.Report("FLET1516", $"Invalid Git source for '{name}': {gitError}", source, span);
                return;
            }
            _dependencies.Add(new FletProjectDependency(name, FletVersionRange.Parse("*"), line) { Git = git });
            return;
        }
        if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range, out string? error))
        {
            diagnostics.Report("FLET1516", $"Invalid version range for '{name}': {error}", source, span);
            return;
        }
        _dependencies.Add(new FletProjectDependency(name, range!, line));
    }

    /// <summary>
    /// Why <paramref name="folder"/> cannot be a path dependency's folder, or null: a folder on this machine, relative to
    /// the manifest or absolute, without a URL scheme or control characters.
    /// </summary>
    public static string? CheckDependencyPath(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Length > 1024)
            return "give the folder of the package, for example path = \"../mylib\".";
        if (folder.Any(char.IsControl))
            return "a folder name has no control characters.";
        if (folder.Contains("://", StringComparison.Ordinal) || folder.StartsWith("git+", StringComparison.Ordinal))
            return "a path dependency is a folder on this machine; a repository is written \"git+https://…@v1.0.0\".";
        return null;
    }

    /// <summary>Whether <paramref name="text"/> is a complete <c>major.minor.patch</c> SemVer version.</summary>
    public static bool IsFullSemanticVersion(string text, out FletSemanticVersion version)
    {
        version = null!;
        int core = text.IndexOfAny(['-', '+']);
        string numbers = core < 0 ? text : text[..core];
        return numbers.Split('.').Length == 3 && FletSemanticVersion.TryParse(text, out version);
    }
}
