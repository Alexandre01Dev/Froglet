namespace Froglet.Lexing;

/// <summary>Identifies the semantic dimension represented by a unit-bearing numeric literal.</summary>
public enum UnitLiteralDimension
{
    Length,
    Duration,
    Angle
}

/// <summary>
/// Carries both the source spelling and normalized value of a unit literal through the syntax tree.
/// Length values are not normalized because converting their units requires layout context.
/// </summary>
public sealed record UnitLiteralTokenValue(
    double OriginalValue,
    string Unit,
    double NormalizedValue,
    UnitLiteralDimension Dimension);
