using Froglet.Bytecode;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine
{
    /// <summary>The value of each payload-free variant, by enum then variant index, made at its first construction.</summary>
    private FletValue?[]?[]? _emptyEnumVariants;

    private FletRuntimeError? ExecuteMakeEnum(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Enums.Count)
            return Error("FLET9016", "Enum construction bytecode references an invalid enum.", instruction.Span);
        FletEnumDefinition definition = _module.Enums[instruction.Operand];
        if ((uint)instruction.Operand2 >= (uint)definition.Variants.Count)
            return Error("FLET9016", "Enum construction bytecode references an invalid variant.", instruction.Span);
        FletEnumVariantDefinition variant = definition.Variants[instruction.Operand2];
        if (_stackPointer < variant.PayloadTypes.Count)
            return Error("FLET9016", "Enum construction bytecode has an invalid stack shape.", instruction.Span);
        if (variant.PayloadTypes.Count == 0)
        {
            // One immutable value with no identity per payload-free variant, shared (as the fast path and the IL do).
            _emptyEnumVariants ??= new FletValue?[_module.Enums.Count][];
            FletValue?[] ofEnum = _emptyEnumVariants[instruction.Operand] ??= new FletValue?[definition.Variants.Count];
            Push(ofEnum[instruction.Operand2] ??= FletValue.FromEnumOwning(definition.Name, variant.Name, []));
            return null;
        }
        FletValue[] payload = new FletValue[variant.PayloadTypes.Count];
        for (int index = payload.Length - 1; index >= 0; index--)
            payload[index] = Pop();
        for (int index = 0; index < payload.Length; index++)
        {
            string expectedType = variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index];
            if (!IsRuntimeValueAssignableTo(payload[index], expectedType))
            {
                return Error("FLET2005",
                    $"Enum variant '{definition.Name}.{variant.Name}' expects '{variant.PayloadTypes[index]}', " +
                    $"found '{FletTypeFacts.GetTypeName(payload[index])}'.", instruction.Span);
            }
            payload[index] = StoreAs(payload[index], expectedType);
        }
        // `payload` was just built off the stack and is reachable from nowhere else.
        Push(FletValue.FromEnumOwning(definition.Name, variant.Name, payload));
        return null;
    }

    private FletRuntimeError? ExecuteIsEnumVariant(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Enums.Count ||
            (uint)instruction.Operand2 >= (uint)_module.Enums[instruction.Operand].Variants.Count)
        {
            return Error("FLET9016", "Enum match bytecode references an invalid variant.", instruction.Span);
        }
        FletEnumDefinition definition = _module.Enums[instruction.Operand];
        string variantName = definition.Variants[instruction.Operand2].Name;
        FletValue subject = Pop();
        bool matches = subject.Kind == FletValueKind.Enum &&
            string.Equals(subject.AsEnum().EnumName, definition.Name, StringComparison.Ordinal) &&
            string.Equals(subject.AsEnum().VariantName, variantName, StringComparison.Ordinal);
        Push(FletValue.FromBoolean(matches));
        return null;
    }

    private FletRuntimeError? ExecuteGetEnumPayload(Instruction instruction)
    {
        FletValue subject = Pop();
        if (subject.Kind != FletValueKind.Enum ||
            (uint)instruction.Operand >= (uint)subject.AsEnum().Payload.Count)
        {
            return Error("FLET2001", "Enum payload access does not match the selected variant.", instruction.Span);
        }
        Push(subject.AsEnum().Payload[instruction.Operand]);
        return null;
    }
}
