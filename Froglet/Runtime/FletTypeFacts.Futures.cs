namespace Froglet.Runtime;

public static partial class FletTypeFacts
{
    /// <summary>
    /// Reads the awaited type out of a <c>Future&lt;T&gt;</c> name. Like <c>Result&lt;T, E&gt;</c>, a future
    /// is a reserved name parsed from the written type rather than a user-declared generic, so the same
    /// argument reader serves both.
    /// </summary>
    public static bool TryGetFutureType(string typeName, out string awaitedTypeName)
    {
        if (TryGetGenericArguments(typeName, Future, 1, out string[] arguments))
        {
            awaitedTypeName = arguments[0];
            return true;
        }

        awaitedTypeName = Any;
        return false;
    }

    /// <summary>Builds the written name of a future over <paramref name="awaitedTypeName"/>.</summary>
    public static string MakeFutureType(string awaitedTypeName) =>
        $"{Future}<{awaitedTypeName ?? throw new ArgumentNullException(nameof(awaitedTypeName))}>";
}
