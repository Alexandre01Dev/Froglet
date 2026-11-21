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

    /// <summary>Whether a non-nullable name is a future, written bare or with its awaited type.</summary>
    public static bool IsFutureTypeName(string typeName) =>
        typeName == Future || TryGetFutureType(typeName, out _);

    /// <summary>
    /// A future is covariant in what it carries, as <c>Result</c> is: a <c>Future&lt;Int&gt;</c> is a
    /// <c>Future&lt;Number&gt;</c>, since nothing can be written into a future from outside except through the
    /// completer that made it. The bare name accepts any future and is accepted where any future is.
    /// </summary>
    private static bool TryGetFutureAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        bool sourceIsFuture = IsFutureTypeName(sourceTypeName);
        bool targetIsFuture = IsFutureTypeName(targetTypeName);
        if (!sourceIsFuture && !targetIsFuture)
        {
            assignable = false;
            return false;
        }

        if (!sourceIsFuture || !targetIsFuture)
        {
            assignable = false;
            return true;
        }

        if (sourceTypeName == Future || targetTypeName == Future)
        {
            assignable = true;
            return true;
        }

        TryGetFutureType(sourceTypeName, out string sourceAwaited);
        TryGetFutureType(targetTypeName, out string targetAwaited);
        assignable = IsTypeAssignableTo(sourceAwaited, targetAwaited);
        return true;
    }
}
