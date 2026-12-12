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

    /// <summary>
    /// The value a field declared <paramref name="typeName"/> holds once it accepted <paramref name="value"/>. The
    /// virtual machine widens an Int under a floating-point type to its Float; a runtime whose typed fields
    /// convert on their own keeps the value.
    /// </summary>
    FletValue StoreAs(FletValue value, string typeName) => value;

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
