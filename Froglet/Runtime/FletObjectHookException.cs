namespace Froglet.Runtime;

internal sealed class FletObjectHookException(FletRuntimeError error) : Exception(error.Message)
{
    public FletRuntimeError Error { get; } = error;
}
