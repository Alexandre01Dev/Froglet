using System.Collections.Concurrent;

namespace Froglet.LanguageServer.Analysis;

/// <summary>What one document's analyses have cost so far.</summary>
public sealed record AnalysisTiming(int Runs, double LastMilliseconds, double MaxMilliseconds, double TotalMilliseconds)
{
    public double AverageMilliseconds => Runs == 0 ? 0 : TotalMilliseconds / Runs;
}

/// <summary>
/// Timings of completed analyses, per document.
/// </summary>
/// <remarks>
/// The prompt sets a target of under 50 ms per keystroke and, more importantly, says to
/// measure before optimising. This is the measurement — reported by the server itself rather
/// than inferred from the outside, so the number is the one the user actually waits for.
/// </remarks>
public sealed class AnalysisStatistics
{
    private readonly ConcurrentDictionary<string, AnalysisTiming> _byUri = new(StringComparer.Ordinal);

    public void Record(string uri, TimeSpan duration)
    {
        double milliseconds = duration.TotalMilliseconds;

        _byUri.AddOrUpdate(
            uri,
            _ => new AnalysisTiming(1, milliseconds, milliseconds, milliseconds),
            (_, existing) => new AnalysisTiming(
                existing.Runs + 1,
                milliseconds,
                Math.Max(existing.MaxMilliseconds, milliseconds),
                existing.TotalMilliseconds + milliseconds));
    }

    public AnalysisTiming? TryGet(string uri) =>
        _byUri.TryGetValue(uri, out AnalysisTiming? timing) ? timing : null;

    public void Forget(string uri) => _byUri.TryRemove(uri, out _);
}
