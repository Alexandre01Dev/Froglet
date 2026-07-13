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

    public IEnumerator<Diagnostic> GetEnumerator() => _diagnostics.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public Diagnostic[] ToArray() => _diagnostics.ToArray();
}
