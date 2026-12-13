using System.Collections;
using Froglet.Text;

namespace Froglet.Diagnostics;

public sealed class DiagnosticBag : IReadOnlyCollection<Diagnostic>
{
    private readonly List<Diagnostic> _diagnostics = [];

    public int Count => _diagnostics.Count;

    public void Report(string code, string message, SourceText source, TextSpan span)
    {
        TextPosition position = source.GetPosition(Math.Clamp(span.Start, 0, source.Length));
        _diagnostics.Add(new Diagnostic(code, message, source.FilePath, span, position));
    }

    public void AddRange(IEnumerable<Diagnostic> diagnostics)
    {
        _diagnostics.AddRange(diagnostics);
    }

    /// <summary>Drops the diagnostics from <paramref name="start"/> on that repeat one reported before them.</summary>
    public void RemoveRepeatsFrom(int start)
    {
        HashSet<Diagnostic> seen = [.. _diagnostics.Take(start)];
        int kept = start;
        for (int at = start; at < _diagnostics.Count; at++)
        {
            if (seen.Add(_diagnostics[at]))
                _diagnostics[kept++] = _diagnostics[at];
        }
        _diagnostics.RemoveRange(kept, _diagnostics.Count - kept);
    }

    public IEnumerator<Diagnostic> GetEnumerator() => _diagnostics.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public Diagnostic[] ToArray() => _diagnostics.ToArray();
}
