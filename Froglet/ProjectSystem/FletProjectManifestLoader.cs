using System.Text;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

internal static class FletProjectManifestLoader
{
    public static FletProjectManifestResult Discover(string sourceFilePath)
    {
        string fullSourcePath = Path.GetFullPath(sourceFilePath);
        string? directoryPath = Path.GetDirectoryName(fullSourcePath);
        while (directoryPath is not null)
        {
            string manifestPath = Path.Combine(directoryPath, FletProjectManifest.DefaultFileName);
            if (File.Exists(manifestPath))
                return Read(manifestPath);

            DirectoryInfo? parent = Directory.GetParent(directoryPath);
            directoryPath = parent?.FullName;
        }

        return new FletProjectManifestResult(null, Array.Empty<Diagnostic>());
    }

    public static FletProjectManifestResult Parse(string text, string filePath)
    {
        SourceText source = SourceText.From(text, filePath);
        DiagnosticBag diagnostics = new();
        List<FletAutoInclude> includes = [];
        HashSet<string> includedModules = new(StringComparer.Ordinal);
        FletProjectStartup? startup = null;
        int lineStart = 0;

        while (lineStart <= text.Length)
        {
            int lineEnd = text.IndexOfAny(['\r', '\n'], lineStart);
            if (lineEnd < 0)
                lineEnd = text.Length;

            ParseLine(source, lineStart, lineEnd, includes, includedModules, ref startup, diagnostics);
            if (lineEnd == text.Length)
                break;

            lineStart = lineEnd + 1;
            if (text[lineEnd] == '\r' && lineStart < text.Length && text[lineStart] == '\n')
                lineStart++;
        }

        if (diagnostics.Count > 0)
            return new FletProjectManifestResult(null, diagnostics.ToArray());

        FletProjectManifest manifest = new(filePath, includes, startup);
        return new FletProjectManifestResult(manifest, Array.Empty<Diagnostic>());
    }

    private static FletProjectManifestResult Read(string manifestPath)
    {
        try
        {
            string text = File.ReadAllText(manifestPath, Encoding.UTF8);
            return Parse(text, manifestPath);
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
        ref FletProjectStartup? startup,
        DiagnosticBag diagnostics)
    {
        string line = source.GetText(TextSpan.FromBounds(lineStart, lineEnd));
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

        if (parts.Length != 2 || !string.Equals(parts[0], "include", StringComparison.Ordinal))
        {
            diagnostics.Report(
                "FLET1501",
                "Expected 'include <module>' or a 'startup' declaration in the Froglet project manifest.",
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
