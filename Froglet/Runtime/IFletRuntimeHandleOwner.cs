using Froglet.Bytecode;

namespace Froglet.Runtime;

internal interface IFletRuntimeHandleOwner
{
    long HandleGeneration { get; }

    bool IsHandleValid(long generation);

    void EnsureHandleAccess(long generation);

    FletObjectHandle CreateObjectHandle(FletObject value);

    FletValue CopyBoundaryValue(FletValue value);

    bool IsRuntimeValueAssignableTo(FletValue value, string typeName);

    FletValue GetStaticFieldValue(FletStaticField field);

    void SetStaticFieldValue(FletStaticField field, FletValue value);

    FletExecutionResult InvokeObjectMethod(
        FletObjectHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options);

    FletExecutionResult InvokeStaticMethod(
        FletTypeHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options);
}
