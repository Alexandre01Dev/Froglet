using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;

namespace Froglet.LanguageServer.Handlers;

/// <summary>Request payload for <c>froglet/introspect/document</c>.</summary>
public sealed class IntrospectDocumentParams
{
    /// <summary>URI of the document to inspect.</summary>
    public string Uri { get; set; } = string.Empty;

    /// <summary>Optional position to round-trip through the coordinate conversion.</summary>
    public int? Line { get; set; }

    public int? Character { get; set; }
}

/// <summary>Reply payload for <c>froglet/introspect/document</c>.</summary>
public sealed class IntrospectDocumentResult
{
    /// <summary>Whether the server currently holds a buffer for this URI.</summary>
    public bool Open { get; set; }

    /// <summary>Last version the client sent.</summary>
    public int Version { get; set; }

    /// <summary>Buffer length in UTF-16 code units.</summary>
    public int Length { get; set; }

    /// <summary>Number of lines in the buffer.</summary>
    public int LineCount { get; set; }

    /// <summary>The position encoding in force, on the wire.</summary>
    public string Encoding { get; set; } = PositionEncodingNames.Utf16;

    /// <summary>The buffer contents the server believes in.</summary>
    public string? Content { get; set; }

    /// <summary>Absolute offset the requested position maps to.</summary>
    public int? Offset { get; set; }

    /// <summary>The position that offset maps back to — must equal the request on valid input.</summary>
    public int? RoundTripLine { get; set; }

    public int? RoundTripCharacter { get; set; }

    /// <summary>The single code point at the requested position, or null at end of buffer.</summary>
    public string? CharacterAtOffset { get; set; }
}

/// <summary>
/// Read-only introspection of the server's own state.
/// </summary>
/// <remarks>
/// <para>
/// This is not a test back door. It answers the question every plugin maintainer eventually
/// asks — <i>does the server actually see what my editor thinks it sent?</i> — which is
/// otherwise answerable only by reading logs. It reports state; it never changes any.
/// </para>
/// <para>
/// It is also what lets increment 2 be proved over the real wire: full-text synchronisation
/// and position conversion have no user-visible effect of their own until diagnostics exist,
/// so without this endpoint they could only be tested in process.
/// </para>
/// </remarks>
public sealed class IntrospectionEndpoints
{
    public const string DocumentMethod = "froglet/introspect/document";
    public const string AnalysisMethod = "froglet/introspect/analysis";

    private readonly DocumentStore _documents;
    private readonly AnalysisStatistics _statistics;

    public IntrospectionEndpoints(DocumentStore documents, AnalysisStatistics statistics)
    {
        _documents = documents;
        _statistics = statistics;
    }

    /// <summary>Reports how long analysing a document has been taking.</summary>
    public IntrospectAnalysisResult DescribeAnalysis(IntrospectAnalysisParams request)
    {
        AnalysisTiming? timing = _statistics.TryGet(request.Uri);

        return timing is null
            ? new IntrospectAnalysisResult()
            : new IntrospectAnalysisResult
            {
                Runs = timing.Runs,
                LastMilliseconds = timing.LastMilliseconds,
                MaxMilliseconds = timing.MaxMilliseconds,
                AverageMilliseconds = timing.AverageMilliseconds,
            };
    }

    public IntrospectDocumentResult Describe(IntrospectDocumentParams request)
    {
        TextDocumentState? state = _documents.TryGet(request.Uri);
        if (state is null)
        {
            return new IntrospectDocumentResult
            {
                Open = false,
                Encoding = PositionEncodingNames.ToWire(_documents.Encoding),
            };
        }

        IntrospectDocumentResult result = new()
        {
            Open = true,
            Version = state.Version,
            Length = state.Text.Length,
            LineCount = state.Text.LineCount,
            Encoding = PositionEncodingNames.ToWire(state.Coordinates.Encoding),
            Content = state.Content,
        };

        if (request.Line is { } line && request.Character is { } character)
        {
            int offset = state.Coordinates.ToOffset(line, character);
            (int roundTripLine, int roundTripCharacter) = state.Coordinates.ToPosition(offset);

            result.Offset = offset;
            result.RoundTripLine = roundTripLine;
            result.RoundTripCharacter = roundTripCharacter;
            result.CharacterAtOffset = offset < state.Text.Length
                ? char.ConvertFromUtf32(char.ConvertToUtf32(state.Content, offset))
                : null;
        }

        return result;
    }
}

/// <summary>Request payload for <c>froglet/introspect/analysis</c>.</summary>
public sealed class IntrospectAnalysisParams
{
    /// <summary>URI of the document whose analysis timings are wanted.</summary>
    public string Uri { get; set; } = string.Empty;
}

/// <summary>Reply payload for <c>froglet/introspect/analysis</c>.</summary>
public sealed class IntrospectAnalysisResult
{
    /// <summary>How many analyses of this document have completed.</summary>
    public int Runs { get; set; }

    /// <summary>Duration of the most recent analysis, in milliseconds.</summary>
    public double LastMilliseconds { get; set; }

    /// <summary>Slowest analysis of this document so far.</summary>
    public double MaxMilliseconds { get; set; }

    /// <summary>Mean over every completed analysis.</summary>
    public double AverageMilliseconds { get; set; }
}
