namespace Froglet.Runtime;

/// <summary>Units supported by Froglet's context-preserving Length value.</summary>
public enum LengthUnit : byte
{
    Px,
    Em,
    Rem,
    Vw,
    Vh,
    Percent,
    Fr
}

/// <summary>A CSS-compatible length value whose unit is retained until a host resolves its context.</summary>
public readonly record struct Length(double Value, LengthUnit Unit)
{
    /// <summary>Gets the source/CSS spelling of this value's unit.</summary>
    public string UnitText => Unit switch
    {
        LengthUnit.Px => "px",
        LengthUnit.Em => "em",
        LengthUnit.Rem => "rem",
        LengthUnit.Vw => "vw",
        LengthUnit.Vh => "vh",
        LengthUnit.Percent => "%",
        LengthUnit.Fr => "fr",
        _ => throw new ArgumentOutOfRangeException(nameof(Unit), Unit, "Unknown length unit.")
    };
}
