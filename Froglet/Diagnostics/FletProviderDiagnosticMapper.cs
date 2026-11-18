using System.Text;
using Froglet.Text;

namespace Froglet.Diagnostics;

/// <summary>Maps provider diagnostics onto the file they describe, with real line/column positions.</summary>
internal static class FletProviderDiagnosticMapper
{
    /// <summary>
    /// Reports <paramref name="diagnostic"/> against <paramref name="defaultSource"/> unless it names another
    /// file, in which case the span is resolved against that file when it can be read.
    /// </summary>
    public static void Report(FletProviderDiagnostic diagnostic, SourceText defaultSource, DiagnosticBag diagnostics)
    {
        SourceText source = defaultSource;
        if (diagnostic.FilePath is not null &&
            !string.Equals(diagnostic.FilePath, defaultSource.FilePath, StringComparison.Ordinal))
        {
            source = TryRead(diagnostic.FilePath) ?? SourceText.From(string.Empty, diagnostic.FilePath);
        }

        diagnostics.Report(diagnostic.Code, diagnostic.Message, source, Clamp(diagnostic.Span, source.Length));
    }

    private static SourceText? TryRead(string filePath)
    {
        try
        {
            return File.Exists(filePath)
                ? SourceText.From(File.ReadAllText(filePath, Encoding.UTF8), filePath)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // The diagnostic is still reported, at the start of the named file.
            return null;
        }
    }

    private static TextSpan Clamp(TextSpan span, int length)
    {
        int start = Math.Clamp(span.Start, 0, length);
        int end = Math.Clamp(span.End, start, length);
        return TextSpan.FromBounds(start, end);
    }
}
