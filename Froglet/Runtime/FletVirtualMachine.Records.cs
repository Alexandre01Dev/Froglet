using Froglet.Bytecode;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine
{
    internal bool IsRuntimeValueAssignableTo(FletValue value, string expectedTypeName) =>
        IsRuntimeValueAssignableTo(_module, value, expectedTypeName);

    /// <summary>
    /// The value a place declared <paramref name="typeName"/> holds once it accepted <paramref name="value"/>: the
    /// value itself, except an Int under a floating-point type, which becomes its Float
    /// (<see cref="FletRuntimeTypeCheck.Store"/>). Every typed store goes through it: a local or global after its
    /// CheckType, a parameter, a return, a field, a record field and an enum payload.
    /// </summary>
    internal static FletValue StoreAs(BytecodeModule module, FletValue value, string typeName) =>
        value.Kind == FletValueKind.Integer ? module.GetRuntimeTypeCheck(typeName).Store(value) : value;

    internal FletValue StoreAs(FletValue value, string typeName) => StoreAs(_module, value, typeName);

    internal static bool IsRuntimeValueAssignableTo(
        BytecodeModule module, FletValue value, string expectedTypeName)
    {
        // Contracts whose answer reduces to a kind test are resolved once per name and answered here. The
        // rest fall through to the full check below, unchanged, so this can only make an existing answer
        // cheaper and never a new one.
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(expectedTypeName);
        if (resolved.Shape != FletRuntimeTypeCheck.Kind.Unresolved)
            return resolved.Accepts(value);
        return IsUnresolvedRuntimeValueAssignableTo(module, value, expectedTypeName);
    }

    /// <summary>
    /// The full check, for a name whose resolved contract is <see cref="FletRuntimeTypeCheck.Kind.Unresolved"/>.
    /// Callers that cached the contract come here directly instead of looking the name up again.
    /// </summary>
    internal static bool IsUnresolvedRuntimeValueAssignableTo(
        BytecodeModule module, FletValue value, string expectedTypeName)
    {
        while (true)
        {
            if (FletTypeFacts.IsNullableType(expectedTypeName))
            {
                if (value.Kind == FletValueKind.Null)
                    return true;
                expectedTypeName = FletTypeFacts.GetNonNullableTypeName(expectedTypeName);
                continue;
            }
            if (!FletTypeFacts.TryGetResultTypes(expectedTypeName, out string successType, out string errorType))
                break;
            if (value.Kind != FletValueKind.Enum || value.AsEnum().EnumName != FletTypeFacts.Result ||
                value.AsEnum().Payload.Count != 1)
            {
                return false;
            }
            expectedTypeName = value.AsEnum().VariantName switch
            {
                "Ok" => successType,
                "Err" => errorType,
                _ => string.Empty
            };
            if (expectedTypeName.Length == 0)
                return false;
            value = value.AsEnum().Payload[0];
        }
        if (module.TryGetRecordDefinition(expectedTypeName, out FletRecordDefinition? recordDefinition))
        {
            return value.Kind == FletValueKind.Record &&
                ReferenceEquals(value.AsRecord().Definition, recordDefinition);
        }
        if (value.Kind == FletValueKind.Record)
            return expectedTypeName == FletTypeFacts.Any;
        // std.dom's Element, Text and DocumentFragment are Nodes (their native types' supertype, which the compiler
        // knows from the host): a server page's natives hand them out (StandardLibrary.Dom.Server).
        if (value.Kind == FletValueKind.NativeObject && expectedTypeName == "Node" &&
            StandardLibrary.Dom.DomApi.NodeTypes.Contains(value.NativeTypeName))
            return true;
        if (value.Kind == FletValueKind.Function && FletTypeFacts.IsFunctionType(expectedTypeName))
        {
            // A function value only satisfies a function contract of the module that declares it. A closure
            // built by a virtual machine carries that machine; one built by typed IL carries no owner, so it
            // is checked through the function it points at instead.
            FletClosure closure = value.AsClosure();
            bool belongsToModule = closure.Owner is { } owner
                ? ReferenceEquals(owner._module, module)
                : (uint)closure.FunctionId < (uint)module.Functions.Count &&
                  ReferenceEquals(module.Functions[closure.FunctionId], closure.Function);
            if (!belongsToModule)
                return false;
        }
        return FletTypeFacts.IsValueAssignableTo(value, expectedTypeName);
    }

    private FletRuntimeError? ExecuteMakeRecord(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Records.Count)
            return Error("FLET9016", "Record bytecode contains an invalid record id.", instruction.Span);
        FletRecordDefinition definition = _module.Records[instruction.Operand];
        int count = instruction.Operand2;
        if (count != definition.Fields.Count || count < 0 || count > _stackPointer)
            return Error("FLET9016", "Record bytecode contains an invalid field count.", instruction.Span);

        int start = _stackPointer - count;
        ReadOnlySpan<FletValue> fields = _stack.AsSpan(start, count);
        for (int index = 0; index < count; index++)
        {
            if (!IsRuntimeValueAssignableTo(
                    fields[index], definition.Fields[index].RuntimeTypeName ?? definition.Fields[index].TypeName))
            {
                return Error("FLET2005", $"Record field '{definition.Name}.{definition.Fields[index].Name}' " +
                    $"expects '{definition.Fields[index].TypeName}', but found " +
                    $"'{FletTypeFacts.GetTypeName(fields[index])}'.",
                    instruction.Span);
            }
            if (fields[index].Kind == FletValueKind.Integer)
            {
                _stack[start + index] = StoreAs(
                    fields[index], definition.Fields[index].RuntimeTypeName ?? definition.Fields[index].TypeName);
            }
        }
        // Copied off the stack once: into the record itself up to four fields, into its one array beyond.
        FletRecordValue record = FletInlineRecordValue.Create(definition, fields);
        Array.Clear(_stack, start, count);
        _stackPointer = start;
        Push(FletValue.FromRecordValue(record));
        return null;
    }

    private FletRuntimeError? ExecuteCopyRecord(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Records.Count)
            return Error("FLET9016", "Record copy bytecode contains an invalid record id.", instruction.Span);
        FletRecordDefinition definition = _module.Records[instruction.Operand];
        FletValue receiver = Pop();
        if (receiver.Kind != FletValueKind.Record ||
            !ReferenceEquals(receiver.AsRecord().Definition, definition))
            return Error("FLET2005", $"Expected record '{definition.Name}'.", instruction.Span);
        Push(FletValue.FromRecordValue(receiver.AsRecord().Duplicate()));
        return null;
    }

    private FletRuntimeError? ExecuteGetRecordField(Instruction instruction)
    {
        if (!TryGetRecordDefinition(instruction, out FletRecordDefinition? definition, out int fieldIndex))
            return Error("FLET9016", "Record field bytecode contains invalid metadata.", instruction.Span);
        FletValue receiver = Pop();
        if (receiver.Kind != FletValueKind.Record ||
            !ReferenceEquals(receiver.AsRecord().Definition, definition))
            return Error("FLET2005", $"Expected record '{definition!.Name}'.", instruction.Span);
        Push(CopyValue(receiver.AsRecord().GetField(fieldIndex)));
        return null;
    }

    private FletRuntimeError? ExecuteUpdateRecordField(Instruction instruction)
    {
        if (!TryGetRecordDefinition(instruction, out FletRecordDefinition? definition, out int fieldIndex))
            return Error("FLET9016", "Record update bytecode contains invalid metadata.", instruction.Span);
        FletValue value = Pop();
        FletValue receiver = Pop();
        if (receiver.Kind != FletValueKind.Record ||
            !ReferenceEquals(receiver.AsRecord().Definition, definition))
            return Error("FLET2005", $"Expected record '{definition!.Name}'.", instruction.Span);
        FletRecordFieldDefinition field = definition.Fields[fieldIndex];
        if (!IsRuntimeValueAssignableTo(value, field.RuntimeTypeName ?? field.TypeName))
        {
            return Error("FLET2005", $"Record field '{definition.Name}.{field.Name}' expects '{field.TypeName}', " +
                $"found '{FletTypeFacts.GetTypeName(value)}'.", instruction.Span);
        }
        value = StoreAs(value, field.RuntimeTypeName ?? field.TypeName);
        // WithField already cloned the fields; rebuilding from them would have made a third copy.
        Push(FletValue.FromRecordValue(receiver.AsRecord().WithField(fieldIndex, value)));
        return null;
    }

    private bool TryGetRecordDefinition(Instruction instruction, out FletRecordDefinition? definition,
        out int fieldIndex)
    {
        definition = null;
        fieldIndex = instruction.Operand;
        if ((uint)instruction.Operand2 >= (uint)_module.Records.Count)
            return false;
        definition = _module.Records[instruction.Operand2];
        return (uint)fieldIndex < (uint)definition.Fields.Count;
    }
}
