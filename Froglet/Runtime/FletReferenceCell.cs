namespace Froglet.Runtime;

/// <summary>Bridges a mutable C# value to a Froglet ref parameter.</summary>
public sealed class FletReferenceCell
{
    public FletReferenceCell(FletValue value)
    {
        Value = value;
    }

    /// <summary>Gets or sets the value observed by Froglet.</summary>
    public FletValue Value { get; set; }
}
