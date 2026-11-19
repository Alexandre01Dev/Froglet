namespace Froglet.Runtime;

/// <summary>One reentrant, per-thread budget for rendering a Froglet value graph.</summary>
internal sealed class FletValueDisplayContext
{
    public const int MaximumCharacters = 16_384;
    public const int MaximumElements = 4_096;
    public const int MaximumDepth = 256;

    private const string OutputLimitMarker = "<output-limit>";
    private const string CycleMarker = "<cycle>";

    private readonly HashSet<object> _activeValues = new(ReferenceEqualityComparer.Instance);
    private int _remainingCharacters = MaximumCharacters - OutputLimitMarker.Length;
    private int _remainingElements = MaximumElements;

    public bool IsLimited { get; private set; }

    public bool TryVisit(int depth)
    {
        if (IsLimited || depth >= MaximumDepth || _remainingElements == 0)
            return false;
        _remainingElements--;
        return true;
    }

    public bool EnterComposite(object value) => _activeValues.Add(value);

    public void LeaveComposite(object value) => _activeValues.Remove(value);

    public string Cycle() => Append(CycleMarker);

    public string Limit()
    {
        if (IsLimited)
            return string.Empty;
        IsLimited = true;
        _remainingCharacters = 0;
        return OutputLimitMarker;
    }

    public string Append(string text)
    {
        if (IsLimited || text.Length == 0)
            return string.Empty;
        if (text.Length <= _remainingCharacters)
        {
            _remainingCharacters -= text.Length;
            return text;
        }

        int prefixLength = _remainingCharacters;
        if (prefixLength > 0 && prefixLength < text.Length && char.IsHighSurrogate(text[prefixLength - 1]))
            prefixLength--;
        string prefix = prefixLength == 0 ? string.Empty : text[..prefixLength];
        IsLimited = true;
        _remainingCharacters = 0;
        return prefix + OutputLimitMarker;
    }
}
