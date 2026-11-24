namespace Froglet.Runtime;

public static partial class FletTypeFacts
{
    /// <summary>Reads <c>R</c> out of <c>Worker&lt;R&gt;</c>, the handle of a worker whose function returns R.</summary>
    public static bool TryGetWorkerResultType(string typeName, out string resultTypeName)
    {
        if (TryGetGenericArguments(typeName, Worker, 1, out string[] arguments))
        {
            resultTypeName = arguments[0];
            return true;
        }

        resultTypeName = Any;
        return false;
    }

    /// <summary>Reads <c>T</c> out of <c>WorkerChannel&lt;T&gt;</c>.</summary>
    public static bool TryGetWorkerChannelElementType(string typeName, out string elementTypeName)
    {
        if (TryGetGenericArguments(typeName, WorkerChannel, 1, out string[] arguments))
        {
            elementTypeName = arguments[0];
            return true;
        }

        elementTypeName = Any;
        return false;
    }

    /// <summary>Builds the written name of the handle of a worker whose function returns <paramref name="resultTypeName"/>.</summary>
    public static string MakeWorkerType(string resultTypeName) => $"{Worker}<{resultTypeName}>";

    /// <summary>Builds the written name of a channel between workers carrying <paramref name="elementTypeName"/>.</summary>
    public static string MakeWorkerChannelType(string elementTypeName) => $"{WorkerChannel}<{elementTypeName}>";

    /// <summary>Whether a non-nullable name is a worker handle, written bare or with its result type.</summary>
    public static bool IsWorkerTypeName(string typeName) =>
        typeName == Worker || TryGetWorkerResultType(typeName, out _);

    /// <summary>Whether a non-nullable name is a worker channel, written bare or with its element type.</summary>
    public static bool IsWorkerChannelTypeName(string typeName) =>
        typeName == WorkerChannel || TryGetWorkerChannelElementType(typeName, out _);

    /// <summary>Whether a non-nullable name is one of the two shared types of std.workers.</summary>
    public static bool IsSharedWorkerTypeName(string typeName) =>
        IsWorkerTypeName(typeName) || IsWorkerChannelTypeName(typeName);

    /// <summary>
    /// A worker handle is covariant in its result, as a Future is: nothing is written into it from outside. A
    /// channel both sends and receives, so it is invariant, as a List is. Bare names accept, and are accepted by,
    /// any instance.
    /// </summary>
    private static bool TryGetWorkerAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        if (IsWorkerTypeName(sourceTypeName) || IsWorkerTypeName(targetTypeName))
        {
            if (!IsWorkerTypeName(sourceTypeName) || !IsWorkerTypeName(targetTypeName))
            {
                assignable = false;
                return true;
            }
            if (sourceTypeName == Worker || targetTypeName == Worker)
            {
                assignable = true;
                return true;
            }
            TryGetWorkerResultType(sourceTypeName, out string sourceResult);
            TryGetWorkerResultType(targetTypeName, out string targetResult);
            assignable = IsTypeAssignableTo(sourceResult, targetResult);
            return true;
        }

        if (IsWorkerChannelTypeName(sourceTypeName) || IsWorkerChannelTypeName(targetTypeName))
        {
            if (!IsWorkerChannelTypeName(sourceTypeName) || !IsWorkerChannelTypeName(targetTypeName))
            {
                assignable = false;
                return true;
            }
            if (sourceTypeName == WorkerChannel || targetTypeName == WorkerChannel)
            {
                assignable = true;
                return true;
            }
            TryGetWorkerChannelElementType(sourceTypeName, out string sourceElement);
            TryGetWorkerChannelElementType(targetTypeName, out string targetElement);
            assignable = sourceElement == targetElement;
            return true;
        }

        assignable = false;
        return false;
    }
}
