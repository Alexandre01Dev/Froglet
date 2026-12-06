namespace Froglet.Lexing;

/// <summary>
/// What the lexer says of a token it wrote for a component's state (a <c>.fletx</c> file's <c>state</c> and
/// <c>derived</c>): the value of the <c>var</c> keyword that declares one, or of a name the parser must leave as it is.
/// </summary>
public enum FletStateMarker
{
    /// <summary>A name written by the lexer itself: read and assigned as a plain variable.</summary>
    Raw,

    /// <summary>The <c>var</c> of <c>state name = value;</c>.</summary>
    State,

    /// <summary>The <c>var</c> of <c>derived name = expression;</c>.</summary>
    Derived
}

/// <summary>Names shared by the lexer and the parser.</summary>
public static class FletStateMarkers
{
    /// <summary>What follows a state's name in the name of the variable that holds its number.</summary>
    public const string IdSuffix = "__s";
}
