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
internal sealed class FletPackageMetadataBuilder
{
    public const int MaxNameLength = 64;

    public static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "name", "version", "froglet", "description", "license", "author", "repository", "keywords",
        "dependency", "native", "registry", "capabilities", "upstream"
    };

    private string? _name;
    private FletSemanticVersion? _version;
    private Version? _froglet;
    private string? _description;
    private string? _license;
    private readonly List<string> _authors = [];
    private string? _repository;
    private readonly List<string> _keywords = [];
    private readonly List<FletProjectDependency> _dependencies = [];
    private readonly List<FletNativeLibrary> _natives = [];
    private readonly List<string> _nativeNames = [];
    private readonly HashSet<string> _nativeAuthorizations = new(StringComparer.Ordinal);
    private string? _registry;
    private readonly List<string> _capabilities = [];
    private bool _declaresCapabilities;
    private readonly List<FletPackageUpstream> _upstreams = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public FletPackageMetadata Build() =>
        _name is null && _version is null && _froglet is null && _description is null && _license is null &&
        _authors.Count == 0 && _repository is null && _keywords.Count == 0 && _dependencies.Count == 0 &&
        _natives.Count == 0 && _nativeNames.Count == 0 && _registry is null && !_declaresCapabilities &&
        _upstreams.Count == 0
            ? FletPackageMetadata.Empty
            : new FletPackageMetadata(_name, _version, _froglet, _description, _license, _authors.ToArray(),
                _repository, _keywords.ToArray(), _dependencies.ToArray(), _natives.ToArray(), _registry,
                _nativeNames.ToArray(), FletCapabilities.Normalize(_capabilities), _upstreams.ToArray())
            {
                DeclaresCapabilities = _declaresCapabilities
            };

    /// <summary>Whether <paramref name="name"/> can name a package: a lowercase Froglet identifier.</summary>
    public static bool IsValidPackageName(string? name) =>
        name is { Length: > 0 and <= MaxNameLength } &&
        name[0] is >= 'a' and <= 'z' &&
        name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_') &&
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.IdentifierToken;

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

    public void ParseLine(
        string[] parts,
        string rest,
        int line,
        SourceText source,
        TextSpan span,
        DiagnosticBag diagnostics)
    {
        string keyword = parts[0];
        bool repeatable = keyword is "author" or "dependency" or "native" or "upstream";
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
                _ => "FLET1517"
            }, keyword == "capabilities"
                ? $"'capabilities' needs at least one of {string.Join(", ", FletCapabilities.All)}; a package that " +
                  "reaches nothing outside the program has no 'capabilities' line."
                : $"'{keyword}' needs a value.", source, span);
            return;
        }

        switch (keyword)
        {
            case "name":
                if (parts.Length != 2 || !IsValidPackageName(parts[1]))
                {
                    diagnostics.Report("FLET1513",
                        $"Invalid package name '{rest}': use lowercase letters, digits and '_', starting with a letter " +
                        $"(at most {MaxNameLength} characters), and not a Froglet keyword.", source, span);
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
            case "keywords":
                foreach (string word in parts.Skip(1))
                {
                    if (!_keywords.Contains(word, StringComparer.Ordinal))
                        _keywords.Add(word);
                }
                return;

            case "registry":
                if (parts.Length != 2)
                {
                    diagnostics.Report("FLET1518", "Expected 'registry <url-or-folder>'.", source, span);
                    return;
                }
                _registry = parts[1];
                return;

            case "dependency":
                ParseDependency(parts, line, source, span, diagnostics);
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
        }
    }

    /// <summary><c>capabilities net fs</c>: what the package's own code may reach (see <see cref="FletCapabilities"/>).</summary>
    private void ParseCapabilities(string[] parts, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        _declaresCapabilities = true;
        foreach (string capability in parts.Skip(1))
        {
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
        }
    }

    /// <summary><c>upstream &lt;source-url&gt; &lt;version&gt;</c>: where repackaged code comes from.</summary>
    private void ParseUpstream(string[] parts, int line, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length != 3 || !IsSourceUrl(parts[1]) || !IsUpstreamVersion(parts[2]))
        {
            diagnostics.Report("FLET1520",
                "Expected 'upstream <source-url> <version>', for example " +
                "'upstream https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0': an http(s) or git URL " +
                "and the upstream version, without spaces.", source, span);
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

    private void ParseDependency(string[] parts, int line, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length < 3)
        {
            diagnostics.Report("FLET1516", "Expected 'dependency <name> <version-range>', for example 'dependency json ^1.2.0'.",
                source, span);
            return;
        }
        string name = parts[1];
        if (!IsValidPackageName(name))
        {
            diagnostics.Report("FLET1516", $"Invalid dependency name '{name}'.", source, span);
            return;
        }
        if (_name is not null && string.Equals(_name, name, StringComparison.Ordinal))
        {
            diagnostics.Report("FLET1516", $"Package '{name}' cannot depend on itself.", source, span);
            return;
        }
        if (_dependencies.Any(existing => string.Equals(existing.Name, name, StringComparison.Ordinal)))
        {
            diagnostics.Report("FLET1516", $"Dependency '{name}' is already declared.", source, span);
            return;
        }
        string rangeText = string.Join(' ', parts.Skip(2));
        if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range, out string? error))
        {
            diagnostics.Report("FLET1516", $"Invalid version range for '{name}': {error}", source, span);
            return;
        }
        _dependencies.Add(new FletProjectDependency(name, range!, line));
    }

    /// <summary>
    /// <c>native &lt;library&gt;</c> authorizes a library for <c>extern</c> declarations (the C FFI form: a
    /// logical name or a quoted path); <c>native &lt;library&gt; &lt;platform&gt; &lt;path&gt;</c> also declares
    /// the file the package ships for that platform, and authorizes the library too.
    /// </summary>
    private void ParseNative(string[] parts, int line, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length == 2)
        {
            string authorized = parts[1].Length >= 2 && parts[1][0] == '"' && parts[1][^1] == '"' ? parts[1][1..^1] : parts[1];
            if (string.IsNullOrWhiteSpace(authorized))
            {
                diagnostics.Report("FLET1512", "Expected 'native <library>' in the Froglet project manifest, for example 'native m'.",
                    source, span);
                return;
            }
            if (!_nativeAuthorizations.Add(authorized))
            {
                diagnostics.Report("FLET1512", $"Native library '{authorized}' is already authorized by this project.",
                    source, span);
                return;
            }
            if (!_nativeNames.Contains(authorized, StringComparer.Ordinal))
                _nativeNames.Add(authorized);
            return;
        }

        if (parts.Length != 4)
        {
            diagnostics.Report("FLET1512",
                "Expected 'native <library>' or 'native <library> <platform> <relative-path>', for example " +
                "'native sqlite3 osx-arm64 native/osx-arm64/libsqlite3.dylib'.", source, span);
            return;
        }
        string library = parts[1];
        string platform = parts[2];
        string path = parts[3].Replace('\\', '/');
        if (library.Length == 0 || !library.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            diagnostics.Report("FLET1512", $"Invalid native library name '{library}'.", source, span);
            return;
        }
        if (!FletNativeLibrary.KnownPlatforms.Contains(platform, StringComparer.Ordinal))
        {
            diagnostics.Report("FLET1512",
                $"Unknown platform '{platform}'; expected one of {string.Join(", ", FletNativeLibrary.KnownPlatforms)}.",
                source, span);
            return;
        }
        if (path.StartsWith('/') || path.Contains(':') ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
        {
            diagnostics.Report("FLET1512",
                $"Native library path '{parts[3]}' must be relative to the package and stay inside it.", source, span);
            return;
        }
        if (_natives.Any(existing => existing.Name == library && existing.Platform == platform))
        {
            diagnostics.Report("FLET1512",
                $"Native library '{library}' is already declared for {platform}.", source, span);
            return;
        }
        _natives.Add(new FletNativeLibrary(library, platform, path, line));
        if (!_nativeNames.Contains(library, StringComparer.Ordinal))
            _nativeNames.Add(library);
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
