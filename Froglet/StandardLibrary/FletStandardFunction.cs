namespace Froglet.StandardLibrary;

/// <summary>
/// The standard-library globals the compiler types and typed IL lowers specially (FROGLET_SPEC.md §13).
/// <c>print</c> and <c>str</c> are ordinary natives and are not listed.
/// </summary>
internal enum FletStandardFunction : byte
{
    None,
    Int,
    Float,
    String,
    TypeOf,
    Length,
    Range,
    Min,
    Max,
    Clamp,
    Panic,
    Assert
}
