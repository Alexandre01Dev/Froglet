namespace Froglet.Text;

/// <summary>
/// One piece of generated Froglet and the source text it comes from (Docs/DESIGN-LANG-WORKBENCH.md §4).
/// </summary>
/// <param name="Generated">The span in the generated Froglet.</param>
/// <param name="Source">The span in the source file.</param>
/// <param name="Verbatim">
/// True when the generated text is the source text itself (a Froglet hole, a name spliced as written): offsets map
/// one to one. False for glue, text a template added: every offset in it maps to <paramref name="Source"/>, the span
/// of the node the template lowered.
/// </param>
public readonly record struct FletSourceMapSegment(TextSpan Generated, TextSpan Source, bool Verbatim);

/// <summary>
/// Where each part of a generated Froglet module comes from, so that a diagnostic, a hover or a definition found in
/// the generated text is reported in the file the user wrote (a <c>.dlg</c> file lowered by a language workbench).
/// </summary>
/// <example>
/// <code>
/// // tavern.dlg:   Barkeep: "Hi {name}"
/// // generated:    __dlg.say("Barkeep", "Hi " + str(name))
/// // "name" in the generated text is verbatim: it maps back to the 'name' the user typed; "__dlg.say(" is glue and
/// // maps to the whole line.
/// FletSourceMap map = new(generatedPath, sourceText, segments);
/// map.TryMapToSource(new TextSpan(29, 4), out TextSpan inSource);
/// </code>
/// </example>
public sealed class FletSourceMap
{
    private readonly FletSourceMapSegment[] _segments;

    /// <summary>Creates a map; <paramref name="segments"/> must not overlap in the generated text.</summary>
    public FletSourceMap(string generatedPath, SourceText source, IEnumerable<FletSourceMapSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(generatedPath);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(segments);
        GeneratedPath = generatedPath;
        Source = source;
        _segments = segments.OrderBy(segment => segment.Generated.Start).ToArray();
    }

    /// <summary>The file path the generated module is compiled under.</summary>
    public string GeneratedPath { get; }

    /// <summary>The file the user wrote.</summary>
    public SourceText Source { get; }

    /// <summary>The segments, ordered by their generated start.</summary>
    public IReadOnlyList<FletSourceMapSegment> Segments => _segments;

    /// <summary>The source span a generated span stands for; false when no segment covers its start.</summary>
    public bool TryMapToSource(TextSpan generated, out TextSpan source)
    {
        source = default;
        if (!TryMapOffset(generated.Start, out TextSpan first))
            return false;
        int lastOffset = generated.Length == 0 ? generated.Start : generated.End - 1;
        if (!TryMapOffset(lastOffset, out TextSpan last))
            last = first;
        int start = Math.Min(first.Start, last.Start);
        int end = Math.Max(first.End, last.End);
        source = TextSpan.FromBounds(start, Math.Max(start, end));
        return true;
    }

    /// <summary>
    /// The generated offset of a source offset inside verbatim text (a Froglet hole); false elsewhere, where the
    /// source has no Froglet of its own.
    /// </summary>
    public bool TryMapToGenerated(int sourceOffset, out int generatedOffset)
    {
        // The start of a hole, the common question (once per hole when colouring a file): a lookup, not a scan.
        Dictionary<int, int> starts = _generatedStartBySourceStart ??= VerbatimStarts();
        if (starts.TryGetValue(sourceOffset, out generatedOffset))
            return true;
        if (VerbatimAt(sourceOffset) is { } segment)
        {
            generatedOffset = segment.Generated.Start + (sourceOffset - segment.Source.Start);
            return true;
        }
        generatedOffset = 0;
        return false;
    }

    /// <summary>
    /// The verbatim segment that holds <paramref name="sourceOffset"/>, if any: one whose span contains it, else one
    /// that ends there (the cursor after the last character of a hole). Two segments side by side are not confused.
    /// </summary>
    public FletSourceMapSegment? VerbatimAt(int sourceOffset)
    {
        FletSourceMapSegment? endingHere = null;
        foreach (FletSourceMapSegment segment in _segments)
        {
            if (!segment.Verbatim)
                continue;
            if (sourceOffset >= segment.Source.Start && sourceOffset < segment.Source.End)
                return segment;
            if (endingHere is null && sourceOffset == segment.Source.End)
                endingHere = segment;
        }
        return endingHere;
    }

    private Dictionary<int, int>? _generatedStartBySourceStart;

    /// <summary>For each source offset where verbatim text starts, the first generated text it starts.</summary>
    private Dictionary<int, int> VerbatimStarts()
    {
        Dictionary<int, int> starts = [];
        foreach (FletSourceMapSegment segment in _segments)
        {
            if (segment.Verbatim)
                starts.TryAdd(segment.Source.Start, segment.Generated.Start);
        }
        return starts;
    }

    /// <summary>
    /// A diagnostic in the generated module, moved to the source file; any other diagnostic is returned unchanged.
    /// </summary>
    public Diagnostics.Diagnostic Remap(Diagnostics.Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (!string.Equals(diagnostic.FilePath, GeneratedPath, StringComparison.Ordinal))
            return diagnostic;
        TextSpan span = TryMapToSource(diagnostic.Span, out TextSpan mapped) ? mapped : new TextSpan(0, 0);
        return diagnostic with
        {
            FilePath = Source.FilePath,
            Span = span,
            Position = Source.GetPosition(Math.Clamp(span.Start, 0, Source.Length)),
        };
    }

    /// <summary>Every diagnostic of <paramref name="diagnostics"/> moved through the map its file has, if any.</summary>
    public static IReadOnlyList<Diagnostics.Diagnostic> RemapAll(
        IReadOnlyList<Diagnostics.Diagnostic> diagnostics, IReadOnlyDictionary<string, FletSourceMap> maps)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(maps);
        if (maps.Count == 0)
            return diagnostics;
        return diagnostics
            .Select(diagnostic => maps.TryGetValue(diagnostic.FilePath, out FletSourceMap? map) ? map.Remap(diagnostic) : diagnostic)
            .ToArray();
    }

    private bool TryMapOffset(int offset, out TextSpan source)
    {
        int low = 0;
        int high = _segments.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            FletSourceMapSegment segment = _segments[middle];
            if (offset < segment.Generated.Start)
            {
                high = middle - 1;
            }
            else if (offset >= segment.Generated.End && !(segment.Generated.Length == 0 && offset == segment.Generated.Start))
            {
                low = middle + 1;
            }
            else
            {
                source = segment.Verbatim
                    ? new TextSpan(segment.Source.Start + (offset - segment.Generated.Start), 1)
                    : segment.Source;
                return true;
            }
        }
        source = default;
        return false;
    }
}
