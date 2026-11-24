using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// How an emitted function is called from C written around it: what <c>frog build --lib</c> needs to wrap an
/// exported function in the library's public ABI (FletCLibrary.cs).
/// </summary>
/// <param name="ReturnCType">The C return type: <c>void</c>, a scalar, <c>FrogletValue</c> or a sum struct.</param>
/// <param name="ReturnRecord">The record returned by value as its value struct, or -1.</param>
/// <param name="ParameterCTypes">Each parameter's C type, in order; a by-value record's is its value struct.</param>
/// <param name="ParameterRecords">Each parameter's record passed by value, or -1.</param>
internal sealed record CFunctionSignature(
    string ReturnCType, int ReturnRecord, string[] ParameterCTypes, int[] ParameterRecords);

internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// Whether the unit is a library's (frog build --lib): its entry point, the module's top-level code, is then
    /// static like every other function, and only the generated wrappers are exported.
    /// </summary>
    internal bool PrivateLinkage { get; init; }

    /// <summary>
    /// The signature <see cref="TryEmitSignature"/> writes, as data, or null for a function C outside the unit
    /// cannot call directly: a struct method, or a function value's body, whose first parameters are not the
    /// Froglet ones.
    /// </summary>
    internal CFunctionSignature? DescribeSignature()
    {
        if (StructReceiver >= 0 || CaptureParameters().Length > 0)
            return null;
        string? returnType = typed.ReturnType.IsVoid
            ? "void"
            : CValueModel.TryGetCType(module, typed.ReturnType, IsEntryPoint);
        int returnRecord = ByValueReturn;
        if (returnRecord >= 0)
            returnType = CValueModel.RecordValueName(returnRecord);
        if (returnType is null)
            return null;

        string[] parameters = new string[typed.ParameterTypes.Length];
        int[] records = new int[typed.ParameterTypes.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            records[index] = ByValueParameter(index);
            if (records[index] >= 0)
            {
                parameters[index] = CValueModel.RecordValueName(records[index]);
                continue;
            }
            if (CValueModel.TryGetCType(module, typed.ParameterTypes[index], IsEntryPoint) is not { } cType)
                return null;
            parameters[index] = cType;
        }

        return new CFunctionSignature(returnType, returnRecord, parameters, records);
    }
}
