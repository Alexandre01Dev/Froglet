using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// The guard of a checked cast, <c>value as T</c> (<see cref="OpCode.CastType"/>): the value stays where it is, and
/// the program fails with FLET2012 when it is not a <c>T</c>. The <c>CheckType</c> the compiler puts after the guard
/// is emitted by the shared cases, exactly as for a typed declaration, and can no longer fail.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    private bool TryEmitCastGuard(Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expected = module.Constants[instruction.Operand].AsString();
        IlValueType source = Effective(state, depth - 1);
        // Only a dynamic value can fail the test: the compiler refuses a cast whose static types already settle
        // it, so a value held as a C scalar, an enum or a record by value never reaches a guard.
        if (!IsDynamicValue(source))
        {
            reason = FletCFallbackReason.UnsupportedType(expected, $"cast from a native '{source.DisplayName}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (CObjectModel.TryResolveClass(module, expected) is { IsStruct: true } structDef)
        {
            if (objects is null || !CObjectModel.IsBoxedValue(module, structDef.Name))
            {
                reason = ObjectsUnsupported($"a cast to the struct '{expected}'");
                return false;
            }
            objects.UseBoxedStruct(structDef.Id);
            string isStruct = $"froglet_is_object_of({value}, &{CObjectModel.ClassDefinitionName(structDef.Id)})";
            string structAccepts = expected.EndsWith('?') ? $"({value}.kind == FROGLET_NULL || {isStruct})" : isStruct;
            _body.Append("    if (!").Append(structAccepts).AppendLine(") {");
            _body.Append("        froglet_fail(status, FROGLET_CAST_FAILED, \"Cannot cast this value to '")
                .Append(module.GetDisplayTypeName(expected).Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("\"", "\\\"", StringComparison.Ordinal))
                .AppendLine("'.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
            return true;
        }
        if (!TryRenderCastTest(expected, value!, out string? accepts, out reason))
            return false;
        // Every Int is a Float at run time (FletNumericType.Contains), which the native Float contract does not
        // accept; the cast's own test must, or the native program would fail where the virtual machine goes on.
        if (FletTypeFacts.TryGetNumericType(FletTypeFacts.GetNonNullableTypeName(module.GetDisplayTypeName(expected)),
                out FletNumericType? numeric) && numeric!.IsFloatingPoint)
            accepts = $"({value}.kind == FROGLET_INTEGER || {accepts})";
        // The message is a literal, as every native message is (froglet-rt.h, FrogletStatus): it names the target,
        // and the virtual machine's names the value's run-time type as well.
        _body.Append("    if (!").Append(accepts).AppendLine(") {");
        _body.Append("        froglet_fail(status, FROGLET_CAST_FAILED, \"Cannot cast this value to '")
            .Append(module.GetDisplayTypeName(expected).Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal))
            .AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }

    /// <summary>
    /// The C test of a dynamic value against the cast's target, as FletTypeFacts.IsValueAssignableTo answers it: an
    /// enum through its variant table, a record by its identity, anything else through its check table.
    /// </summary>
    private bool TryRenderCastTest(string expected, string value, out string? test, out FletCFallbackReason? reason)
    {
        reason = null;
        if (IsEnumContract(expected))
            return TryRenderEnumTest(value, expected, out test, out reason);

        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(expected);
        int record = resolved.Shape is FletRuntimeTypeCheck.Kind.Record
            ? CValueModel.IndexOfRecord(module, resolved.Record!)
            : CValueModel.TryResolveRecordByDisplayName(module, expected.TrimEnd('?'), out int named) ? named : -1;
        if (record >= 0)
        {
            test = null;
            if (!TryGetRecord(record, out _, out reason))
                return false;
            string isRecord = $"froglet_is_record_of({value}, &{CValueModel.RecordDefinitionName(record)})";
            test = expected.EndsWith('?') ? $"({value}.kind == FROGLET_NULL || {isRecord})" : isRecord;
            return true;
        }

        if (checkTable(expected) is not { } table)
        {
            test = null;
            reason = FletCFallbackReason.UnsupportedType(expected, "cast");
            return false;
        }
        test = objects is not null
            ? objects.AcceptsExpression(expected, table, value)
            : $"froglet_check_accepts(&{table}, {value})";
        return true;
    }
}
