namespace Froglet.LanguageServer.Language;

/// <summary>The language's keywords, with a short gloss for the completion list.</summary>
/// <remarks>
/// The list mirrors <c>SyntaxFacts.GetKeywordKind</c>, which is the compiler's own answer to
/// "is this word a keyword". The glosses are written here because the compiler has nowhere to
/// put them: it needs to recognise <c>defer</c>, not to explain it.
/// </remarks>
public static class FrogletKeywords
{
    public static IReadOnlyList<(string Word, string Description)> All { get; } =
    [
        ("var", "Declares a variable"),
        ("const", "Declares a constant"),
        ("ref", "Passes or declares a reference"),
        ("if", "Runs when a condition holds"),
        ("else", "The alternative branch of an `if`"),
        ("while", "Repeats while the condition holds"),
        ("for", "Iterates over a range or a collection"),
        ("in", "The source a `for` iterates over"),
        ("is", "Tests the type of a value"),
        ("break", "Leaves the loop"),
        ("continue", "Skips to the next iteration"),
        ("defer", "Runs a statement when the scope exits"),
        ("using", "A scope whose resource is disposed on exit"),
        ("try", "Opens a guarded block"),
        ("catch", "Handles an error thrown in the `try` block"),
        ("finally", "Runs whatever happens"),
        ("throw", "Throws an error"),
        ("fun", "Declares a function"),
        ("return", "Returns a value and leaves the function"),
        ("on", "Declares an event handler"),
        ("event", "Declares an event contract"),
        ("emit", "Emits an event"),
        ("import", "Imports a module"),
        ("include", "Brings a module into the current scope"),
        ("use", "Enables a syntax extension"),
        ("as", "Renames an imported item"),
        ("exclude", "Removes an item from the scope"),
        ("export", "Makes an item visible outside the module"),
        ("abstract", "A type or member without an implementation"),
        ("static", "A member of the type, not of an instance"),
        ("override", "Redefines an inherited member"),
        ("class", "Declares a class"),
        ("struct", "Declares a struct"),
        ("interface", "Declares an interface"),
        ("extends", "Names the base type"),
        ("init", "Declares a constructor"),
        ("private", "A member visible only to its declaring type"),
        ("readonly", "A member assignable only once"),
        ("this", "The current instance"),
        ("super", "The base type"),
        ("true", "The Boolean true"),
        ("false", "The Boolean false"),
        ("null", "The absence of a value"),
    ];
}
