using System.Text;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.ProjectSystem;

internal static class FletProjectManifestLoader
{
    public static FletProjectManifestResult Discover(
        string sourceFilePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers = null)
    {
        string fullSourcePath = Path.GetFullPath(sourceFilePath);
        string? directoryPath = Path.GetDirectoryName(fullSourcePath);
        while (directoryPath is not null)
        {
            string manifestPath = Path.Combine(directoryPath, FletProjectManifest.DefaultFileName);
            if (File.Exists(manifestPath))
                return Read(manifestPath, providers);

            DirectoryInfo? parent = Directory.GetParent(directoryPath);
            directoryPath = parent?.FullName;
        }

        return new FletProjectManifestResult(null, Array.Empty<Diagnostic>());
    }

    public static FletProjectManifestResult Parse(
        string text,
        string filePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers = null) =>
        Parse(text, filePath, providers, tolerateUnknownDirectives: false);

    /// <summary>
    /// Parses the manifest of an installed dependency: lines a host directive provider would have
    /// claimed in the package's own project are skipped instead of reported, since the consuming
    /// host need not know them.
    /// </summary>
    public static FletProjectManifestResult ParseDependencyManifest(string text, string filePath) =>
        Parse(text, filePath, providers: null, tolerateUnknownDirectives: true);

    private static FletProjectManifestResult Parse(
        string text,
        string filePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers,
        bool tolerateUnknownDirectives)
    {
        SourceText source = SourceText.From(text, filePath);
        Dictionary<string, IFletManifestDirectiveProvider> providersByKeyword = IndexProviders(providers);
        Dictionary<string, List<FletManifestDirective>> claimed = new(StringComparer.Ordinal);
        FletEdition? edition = null;
        FletBlackboxSetting? blackbox = null;
        DiagnosticBag diagnostics = new();
        List<Diagnostic> warnings = [];
        List<FletAutoInclude> includes = [];
        HashSet<string> includedModules = new(StringComparer.Ordinal);
        List<FletProjectFeatureAuthorization> features = [];
        HashSet<string> authorizedFeatures = new(StringComparer.Ordinal);
        List<string> packageReferences = [];
        FletProjectStartup? startup = null;
        FletPackageMetadataBuilder package = new();
        FletProjectPlatformsReader platforms = new(source);
        List<FletForbid> forbids = [];
        int lineStart = 0;

        while (lineStart <= text.Length)
        {
            int lineEnd = text.IndexOfAny(['\r', '\n'], lineStart);
            if (lineEnd < 0)
                lineEnd = text.Length;

            ParseLine(
                source,
                lineStart,
                lineEnd,
                includes,
                includedModules,
                features,
                authorizedFeatures,
                packageReferences,
                ref startup,
                ref edition,
                ref blackbox,
                warnings,
                package,
                platforms,
                forbids,
                tolerateUnknownDirectives,
                providersByKeyword,
                claimed,
                diagnostics);
            if (lineEnd == text.Length)
                break;

            lineStart = lineEnd + 1;
            if (text[lineEnd] == '\r' && lineStart < text.Length && text[lineStart] == '\n')
                lineStart++;
        }

        FletProjectPlatforms platformSettings = platforms.Finish(diagnostics);
        Dictionary<string, object?> directives = RunDirectiveProviders(
            source,
            providersByKeyword,
            claimed,
            diagnostics);

        FletPackageMetadata packageMetadata = package.Build();
        FletProjectForbidsReader.CheckContradictions(forbids, packageMetadata, includes, source, diagnostics,
            platformSettings.Capabilities);
        if (diagnostics.Count > 0)
            return new FletProjectManifestResult(null, [.. diagnostics, .. warnings]);

        FletProjectManifest manifest = new(
            filePath,
            includes,
            features,
            startup,
            packageReferences,
            edition ?? FletEdition.Gradual,
            directives,
            packageMetadata,
            blackbox,
            platformSettings)
        {
            Forbids = forbids.Count == 0 ? FletProjectForbids.None : new FletProjectForbids(forbids)
        };
        return new FletProjectManifestResult(manifest, warnings.Count == 0 ? Array.Empty<Diagnostic>() : warnings.ToArray());
    }

    private static Dictionary<string, IFletManifestDirectiveProvider> IndexProviders(
        IReadOnlyList<IFletManifestDirectiveProvider>? providers)
    {
        Dictionary<string, IFletManifestDirectiveProvider> byKeyword = new(StringComparer.Ordinal);
        if (providers is null)
            return byKeyword;

        foreach (IFletManifestDirectiveProvider provider in providers)
        {
            if (!byKeyword.TryAdd(provider.Keyword, provider))
            {
                throw new InvalidOperationException(
                    $"Manifest directive '{provider.Keyword}' is claimed by more than one provider.");
            }
        }
        return byKeyword;
    }

    /// <summary>Whether a host may claim a manifest first word.</summary>
    internal static bool IsClaimableKeyword(string keyword) =>
        IsIdentifier(keyword) && !BuiltInKeywords.Contains(keyword);

    private static readonly HashSet<string> BuiltInKeywords = new(StringComparer.Ordinal)
    {
        "include", "feature", "package", "startup", "edition", "blackbox",
        "name", "version", "froglet", "description", "license", "author", "repository", "keywords",
        "dependency", "native", "registry", "capabilities", "upstream", "forbid",
        // FROGLET_SPEC.md §15.4: the platforms, the application's capabilities and its settings.
        "platforms", "capability", "app", "windows", "macos", "linux", "android", "ios"
    };

    private static Dictionary<string, object?> RunDirectiveProviders(
        SourceText source,
        Dictionary<string, IFletManifestDirectiveProvider> providersByKeyword,
        Dictionary<string, List<FletManifestDirective>> claimed,
        DiagnosticBag diagnostics)
    {
        Dictionary<string, object?> values = new(StringComparer.Ordinal);
        string? projectDirectory = IsMemoryPath(source.FilePath)
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(source.FilePath));
        FletManifestDirectiveContext context = new(source.FilePath, projectDirectory);
        foreach ((string keyword, IFletManifestDirectiveProvider provider) in providersByKeyword
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            IReadOnlyList<FletManifestDirective> lines = claimed.TryGetValue(keyword, out List<FletManifestDirective>? found)
                ? found
                : Array.Empty<FletManifestDirective>();
            TextSpan anchor = lines.Count > 0 ? lines[0].Span : new TextSpan(0, 0);
            FletManifestDirectiveResult result;
            try
            {
                result = provider.Parse(context, lines);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Report(
                    "FLET1511",
                    $"Manifest directive provider '{keyword}' failed: {exception.Message}",
                    source,
                    anchor);
                continue;
            }

            foreach (FletProviderDiagnostic diagnostic in result.Diagnostics)
                ReportProviderDiagnostic(diagnostic, source, diagnostics);
            values[keyword] = result.Value;
        }
        return values;
    }

    private static void ReportProviderDiagnostic(
        FletProviderDiagnostic diagnostic,
        SourceText source,
        DiagnosticBag diagnostics)
    {
        TextSpan span = ClampSpan(diagnostic.Span, source.Length);
        if (diagnostic.FilePath is null ||
            string.Equals(diagnostic.FilePath, source.FilePath, StringComparison.Ordinal))
        {
            diagnostics.Report(diagnostic.Code, diagnostic.Message, source, span);
            return;
        }

        diagnostics.AddRange([new Diagnostic(
            diagnostic.Code,
            diagnostic.Message,
            diagnostic.FilePath,
            diagnostic.Span,
            new TextPosition(1, 1))]);
    }

    private static TextSpan ClampSpan(TextSpan span, int length)
    {
        int start = Math.Clamp(span.Start, 0, length);
        int end = Math.Clamp(span.End, start, length);
        return TextSpan.FromBounds(start, end);
    }

    private static bool IsMemoryPath(string path) =>
        path.Length >= 2 && path[0] == '<' && path[^1] == '>';

    private static FletProjectManifestResult Read(
        string manifestPath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers)
    {
        try
        {
            string text = File.ReadAllText(manifestPath, Encoding.UTF8);
            return Parse(text, manifestPath, providers);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SourceText source = SourceText.From(string.Empty, manifestPath);
            DiagnosticBag diagnostics = new();
            diagnostics.Report(
                "FLET1503",
                $"Unable to read Froglet project manifest: {exception.Message}",
                source,
                new TextSpan(0, 0));
            return new FletProjectManifestResult(null, diagnostics.ToArray());
        }
    }

    private static void ParseLine(
        SourceText source,
        int lineStart,
        int lineEnd,
        List<FletAutoInclude> includes,
        HashSet<string> includedModules,
        List<FletProjectFeatureAuthorization> features,
        HashSet<string> authorizedFeatures,
        List<string> packageReferences,
        ref FletProjectStartup? startup,
        ref FletEdition? edition,
        ref FletBlackboxSetting? blackbox,
        List<Diagnostic> warnings,
        FletPackageMetadataBuilder package,
        FletProjectPlatformsReader platforms,
        List<FletForbid> forbids,
        bool tolerateUnknownDirectives,
        Dictionary<string, IFletManifestDirectiveProvider> providersByKeyword,
        Dictionary<string, List<FletManifestDirective>> claimed,
        DiagnosticBag diagnostics)
    {
        string line = source.GetText(TextSpan.FromBounds(lineStart, lineEnd));
        // The platform lines carry quoted words, which may hold '#': their own reader splits them (§15.4).
        string firstWord = FirstWord(line);
        if (FletProjectPlatformsReader.Keywords.Contains(firstWord))
        {
            platforms.AddLine(lineStart, lineEnd, diagnostics);
            return;
        }

        int commentIndex = line.IndexOf('#');
        if (commentIndex >= 0)
            line = line[..commentIndex];

        string declaration = line.Trim();
        if (declaration.EndsWith(';'))
            declaration = declaration[..^1].TrimEnd();
        if (declaration.Length == 0)
            return;

        string[] parts = declaration.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        TextSpan span = new(lineStart, Math.Max(1, lineEnd - lineStart));
        if (string.Equals(parts[0], "startup", StringComparison.Ordinal))
        {
            ParseStartup(parts, source, span, ref startup, diagnostics);
            return;
        }

        if (string.Equals(parts[0], "feature", StringComparison.Ordinal))
        {
            ParseFeature(parts, source, span, features, authorizedFeatures, diagnostics);
            return;
        }

        if (string.Equals(parts[0], "edition", StringComparison.Ordinal))
        {
            ParseEdition(parts, source, span, ref edition, diagnostics);
            return;
        }

        if (string.Equals(parts[0], "blackbox", StringComparison.Ordinal))
        {
            if (TryParseBlackbox(parts) is { } setting)
            {
                blackbox = setting;
                return;
            }
            TextPosition position = source.GetPosition(lineStart);
            warnings.Add(new Diagnostic(
                "FLET1521",
                $"Line {position.Line} is ignored: expected 'blackbox on' or 'blackbox off', optionally followed by " +
                "'hitch <ms>' with a number of milliseconds from 1 to 600000.",
                source.FilePath,
                span,
                position)
            {
                Severity = FletDiagnosticSeverity.Warning
            });
            return;
        }

        if (string.Equals(parts[0], FletProjectForbidsReader.Keyword, StringComparison.Ordinal))
        {
            FletProjectForbidsReader.ParseLine(parts, source.GetPosition(lineStart).Line, source, span,
                forbids, diagnostics);
            return;
        }

        if (FletPackageMetadataBuilder.Keywords.Contains(parts[0]))
        {
            int lineNumber = source.GetPosition(lineStart).Line;
            string rest = declaration[parts[0].Length..].Trim();
            package.ParseLine(parts, rest, lineNumber, source, span, diagnostics);
            return;
        }

        if (providersByKeyword.ContainsKey(parts[0]))
        {
            if (!claimed.TryGetValue(parts[0], out List<FletManifestDirective>? lines))
            {
                lines = [];
                claimed.Add(parts[0], lines);
            }
            lines.Add(new FletManifestDirective(
                parts[0],
                source.GetPosition(lineStart).Line,
                Tokenize(line, lineStart),
                span));
            return;
        }

        if (string.Equals(parts[0], "package", StringComparison.Ordinal))
        {
            if (parts.Length != 2)
            {
                diagnostics.Report(
                    "FLET1706",
                    "Expected 'package <relative-path>' in the Froglet project manifest.",
                    source,
                    span);
                return;
            }
            if (packageReferences.Contains(parts[1], StringComparer.Ordinal))
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package '{parts[1]}' is already installed by this project.",
                    source,
                    span);
                return;
            }
            packageReferences.Add(parts[1]);
            return;
        }

        if (parts.Length != 2 || !string.Equals(parts[0], "include", StringComparison.Ordinal))
        {
            if (tolerateUnknownDirectives && !string.Equals(parts[0], "include", StringComparison.Ordinal))
                return;
            diagnostics.Report(
                "FLET1501",
                "Expected an 'include', 'feature', 'package', 'startup', 'edition', 'name', 'version', " +
                "'froglet', 'dependency' or 'native' declaration in the Froglet project manifest.",
                source,
                span);
            return;
        }

        string moduleName = parts[1];
        if (!IsQualifiedName(moduleName))
        {
            diagnostics.Report("FLET1501", $"Invalid module name '{moduleName}'.", source, span);
            return;
        }

        if (!includedModules.Add(moduleName))
        {
            diagnostics.Report(
                "FLET1502",
                $"Module '{moduleName}' is already auto-included.",
                source,
                span);
            return;
        }

        int moduleOffset = line.IndexOf(moduleName, StringComparison.Ordinal);
        includes.Add(new FletAutoInclude(
            moduleName,
            source,
            new TextSpan(lineStart + Math.Max(0, moduleOffset), moduleName.Length)));
    }

    private static string FirstWord(string line)
    {
        int start = 0;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
            start++;
        int end = start;
        while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not '#' and not ';')
            end++;
        return line[start..end];
    }

    private static IReadOnlyList<FletManifestToken> Tokenize(string line, int lineStart)
    {
        string content = line.TrimEnd();
        if (content.EndsWith(';'))
            content = content[..^1];

        List<FletManifestToken> tokens = [];
        int index = 0;
        while (index < content.Length)
        {
            while (index < content.Length && char.IsWhiteSpace(content[index]))
                index++;
            int start = index;
            while (index < content.Length && !char.IsWhiteSpace(content[index]))
                index++;
            if (index > start)
                tokens.Add(new FletManifestToken(content[start..index], new TextSpan(lineStart + start, index - start)));
        }
        return tokens;
    }

    /// <summary>
    /// <c>blackbox on|off [hitch &lt;ms&gt;]</c>, word for word as LilyFrame's host reads it
    /// (native/lilyframe-host/src/project.rs, blackbox()): the number is a decimal, optionally followed by
    /// <c>ms</c>, finite and from 1 to 600000. Null when the line is not that.
    /// </summary>
    internal static FletBlackboxSetting? TryParseBlackbox(IReadOnlyList<string> parts)
    {
        if (parts.Count is not (2 or 4))
            return null;
        bool? enabled = parts[1] switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        if (enabled is null)
            return null;
        if (parts.Count == 2)
            return new FletBlackboxSetting(enabled.Value, null);
        if (!string.Equals(parts[2], "hitch", StringComparison.Ordinal))
            return null;
        string number = parts[3].EndsWith("ms", StringComparison.Ordinal) ? parts[3][..^2] : parts[3];
        if (!IsDecimal(number) ||
            !double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out double hitch) ||
            !double.IsFinite(hitch) ||
            hitch < FletBlackboxSetting.MinimumHitchMs ||
            hitch > FletBlackboxSetting.MaximumHitchMs)
        {
            return null;
        }
        return new FletBlackboxSetting(enabled.Value, hitch);
    }

    /// <summary>
    /// <c>[+-]? (digits [. digits?] | . digits) ([eE] [+-]? digits)?</c>: the finite part of what Rust's
    /// <c>f64::from_str</c> takes, so that a line the C# side reads is one the Rust host reads too.
    /// </summary>
    private static bool IsDecimal(string text)
    {
        int index = 0;
        if (index < text.Length && text[index] is '+' or '-')
            index++;
        int integerDigits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
            integerDigits++;
        }
        int fractionDigits = 0;
        if (index < text.Length && text[index] == '.')
        {
            index++;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
                fractionDigits++;
            }
        }
        if (integerDigits + fractionDigits == 0)
            return false;
        if (index < text.Length && text[index] is 'e' or 'E')
        {
            index++;
            if (index < text.Length && text[index] is '+' or '-')
                index++;
            int exponentDigits = 0;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
                exponentDigits++;
            }
            if (exponentDigits == 0)
                return false;
        }
        return index == text.Length;
    }

    private static void ParseEdition(
        IReadOnlyList<string> parts,
        SourceText source,
        TextSpan span,
        ref FletEdition? edition,
        DiagnosticBag diagnostics)
    {
        if (edition is not null)
        {
            diagnostics.Report("FLET1510", "The project already declares an edition.", source, span);
            return;
        }

        FletEdition? parsed = parts.Count == 2
            ? parts[1] switch
            {
                "gradual" => FletEdition.Gradual,
                "strict" => FletEdition.Strict,
                _ => null
            }
            : null;
        if (parsed is null)
        {
            diagnostics.Report("FLET1509", "Expected 'edition gradual' or 'edition strict'.", source, span);
            return;
        }
        edition = parsed;
    }

    private static void ParseFeature(
        IReadOnlyList<string> parts,
        SourceText source,
        TextSpan span,
        List<FletProjectFeatureAuthorization> features,
        HashSet<string> authorizedFeatures,
        DiagnosticBag diagnostics)
    {
        if (parts.Count < 2 || !IsQualifiedName(parts[1]))
        {
            ReportInvalidFeature(source, span, diagnostics);
            return;
        }

        string featureName = parts[1];
        if (!authorizedFeatures.Add(featureName))
        {
            diagnostics.Report(
                "FLET1508",
                $"Feature '{featureName}' is already authorized by this project.",
                source,
                span);
            return;
        }

        FletFeaturePermission permissions = FletFeaturePermission.Declarative;
        for (int index = 2; index < parts.Count; index++)
        {
            if (!FletFeaturePermissionFacts.TryParse(parts[index], out FletFeaturePermission permission))
            {
                ReportInvalidFeature(source, span, diagnostics);
                return;
            }
            permissions |= permission;
        }

        int featureOffset = source.GetText(span).IndexOf(featureName, StringComparison.Ordinal);
        features.Add(new FletProjectFeatureAuthorization(
            featureName,
            permissions,
            source,
            new TextSpan(span.Start + Math.Max(0, featureOffset), featureName.Length)));
    }

    private static void ReportInvalidFeature(SourceText source, TextSpan span, DiagnosticBag diagnostics) =>
        diagnostics.Report(
            "FLET1507",
            "Expected 'feature <qualified-name> [declarative] [runtime] [compiler] [native]'.",
            source,
            span);

    private static void ParseStartup(
        IReadOnlyList<string> parts,
        SourceText source,
        TextSpan span,
        ref FletProjectStartup? startup,
        DiagnosticBag diagnostics)
    {
        if (startup is not null)
        {
            diagnostics.Report("FLET1506", "The project already declares a startup entry.", source, span);
            return;
        }

        if (parts.Count < 3 || parts.Count > 4)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }

        FletProjectStartupKind? parsedKind = parts[2] switch
        {
            "root" => FletProjectStartupKind.Root,
            "function" => FletProjectStartupKind.Function,
            "event" => FletProjectStartupKind.Event,
            _ => null
        };
        if (parsedKind is null)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }
        FletProjectStartupKind kind = parsedKind.Value;

        string filePath = parts[1];
        if (!IsSafeRelativeFletPath(filePath))
        {
            diagnostics.Report(
                "FLET1505",
                $"Startup file '{filePath}' must be a relative .flet path inside the project.",
                source,
                span);
            return;
        }

        string? target = parts.Count == 4 ? parts[3] : null;
        bool validTarget = kind switch
        {
            FletProjectStartupKind.Root => target is null,
            FletProjectStartupKind.Function => target is not null && IsIdentifier(target),
            FletProjectStartupKind.Event => target is not null && IsQualifiedName(target),
            _ => false
        };
        if (!validTarget)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }

        startup = new FletProjectStartup(filePath, kind, target);
    }

    private static void ReportInvalidStartup(SourceText source, TextSpan span, DiagnosticBag diagnostics) =>
        diagnostics.Report(
            "FLET1505",
            "Expected 'startup <file.flet> root', 'startup <file.flet> function <name>', " +
            "or 'startup <file.flet> event <qualified-name>'.",
            source,
            span);

    private static bool IsSafeRelativeFletPath(string value)
    {
        if (value.Length == 0 || value.Contains(':') || Path.IsPathRooted(value) ||
            !string.Equals(Path.GetExtension(value), ".flet", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = value.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 &&
            segments.All(segment => segment is not "." and not ".." &&
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static bool IsQualifiedName(string value)
    {
        string[] segments = value.Split('.');
        return segments.Length > 0 && segments.All(IsIdentifier);
    }

    private static bool IsIdentifier(string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_'))
            return false;

        return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
