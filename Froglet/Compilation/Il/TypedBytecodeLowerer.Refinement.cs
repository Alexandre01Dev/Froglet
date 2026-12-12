using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// The refined lowering of the IL tier: what changes when the lowerer is given the generated types. Nothing here
/// runs for the C backend.
/// </summary>
/// <remarks>
/// <para>
/// A nominal IL type is introduced only where the value is proven to be of that type: built here, read out of a
/// field whose contract the construction checked, or converted at a point where the virtual machine itself
/// checks the contract — a parameter on entry, a return, a <c>CheckType</c>. A store into a local is not such a
/// point, so a local that receives both a proven and an unproven value is kept uniform, and the attempt that
/// found it is repeated with that local pinned.
/// </para>
/// <para>
/// Most opcodes know nothing of nominal values. Rather than teach each one, the lowerer widens any nominal
/// operand of such an opcode to the dynamic value it boxes to, and the emitter boxes it in place before
/// emitting the opcode as it always has. Only the opcodes listed in <c>IsNominalAware</c> see a nominal
/// value as it is.
/// </para>
/// </remarks>
internal sealed partial class TypedBytecodeLowerer
{
    /// <summary>Maps a written type name, to a nominal type first when refined.</summary>
    private bool MapRefinedType(string? typeName, out IlValueType type) =>
        (types is not null &&
         (types.TryResolve(typeName, out type) || IlNullableScalarType.TryResolve(typeName, out type))) ||
        TryMapType(typeName, out type);

    /// <summary>
    /// A parameter's IL type. A ref parameter keeps the unrefined element type: a reference to a nominal slot
    /// would need every reference path to learn the generated types, and none of the measured code needs it.
    /// </summary>
    /// <remarks>
    /// A function with any ref parameter keeps all its parameters unrefined: the call site that passes a ref
    /// has its own write-back sequence, which the checked call of nominal arguments does not repeat.
    /// </remarks>
    private bool MapParameterType(FletFunction function, FletParameterInfo parameter, string typeName, out IlValueType type)
    {
        if (function.Parameters.Any(candidate => candidate.IsReference))
            return TryMapType(typeName, out type);
        if (!MapRefinedType(typeName, out type))
            return false;
        // A struct method receives the struct it is called on by address, so what it does to `this` is done
        // to the caller's struct.
        if (type.IsNominal && type.Nominal is IlStructLayout &&
            function.Parameters.Count > 0 && ReferenceEquals(function.Parameters[0], parameter) &&
            parameter.Name == "this")
        {
            type = IlValueType.FromReference(type);
        }
        return true;
    }

    /// <summary>Whether an opcode handles a nominal operand itself rather than having it boxed first.</summary>
    private bool IsNominalAware(Instruction instruction) =>
        IsNominalAware(_module, types, instruction);

    internal static bool IsNominalAware(BytecodeModule module, IlGeneratedTypes? types, Instruction instruction) =>
        instruction.OpCode switch
        {
            OpCode.LoadLocal or OpCode.StoreLocal or OpCode.Duplicate or OpCode.Pop or OpCode.Return or
                OpCode.Jump or OpCode.CallFlet or OpCode.CopyValue or OpCode.MakeRecord or OpCode.CopyRecord or
                OpCode.GetRecordField or OpCode.UpdateRecordField or OpCode.CreateObject or
                OpCode.GetObjectField or OpCode.SetObjectField or OpCode.InitializeObjectField or
                OpCode.CreateObjectFieldReference or OpCode.CallObjectMethod or OpCode.LoadReference or
                OpCode.StoreReference or OpCode.StoreReferenceDiscard => true,
            // A non-aware opcode boxes a nominal operand first; a struct's address is boxed by its value.
            // A type check is nominal-aware only when it checks for a nominal type; any other check sees the
            // boxed value, exactly as it would without refinement.
            OpCode.CheckType => types is not null &&
                (uint)instruction.Operand < (uint)module.Constants.Count &&
                module.Constants[instruction.Operand].Kind == FletValueKind.String &&
                (types.TryResolve(module.Constants[instruction.Operand].AsString(), out _) ||
                 IlNullableScalarType.TryResolve(module.Constants[instruction.Operand].AsString(), out _)),
            _ => false
        };

    /// <summary>
    /// Whether an opcode takes a nullable scalar operand as it is, which depends on its operands: a comparison
    /// with the null literal is a presence test, and a type check against the scalar itself — the narrowing
    /// after such a test, <c>x ?? 0</c> — reads the value. Any other use boxes it.
    /// </summary>
    internal static bool IsNullableScalarAware(BytecodeModule module, Instruction instruction, List<IlValueType> stack)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Equal or OpCode.NotEqual when stack.Count >= 2:
                return (IlNullableScalarType.Is(stack[^1], out _) && stack[^2].IsNull) ||
                    (stack[^1].IsNull && IlNullableScalarType.Is(stack[^2], out _));
            case OpCode.CheckType when stack.Count >= 1 &&
                                       IlNullableScalarType.Is(stack[^1], out IlNullableScalarType? nullable):
                return (uint)instruction.Operand < (uint)module.Constants.Count &&
                    module.Constants[instruction.Operand].Kind == FletValueKind.String &&
                    TryMapType(module.Constants[instruction.Operand].AsString(), out IlValueType expected) &&
                    expected == nullable.Underlying;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether an opcode takes an enum value held as its enum object as it is: a variant test, a payload read.
    /// Any other use boxes it.
    /// </summary>
    internal static bool IsEnumAware(Instruction instruction, List<IlValueType> stack) =>
        instruction.OpCode is OpCode.IsEnumVariant or OpCode.GetEnumPayload &&
        stack.Count >= 1 && IsEnumValue(stack[^1]);

    internal static bool IsEnumValue(IlValueType type) => type.IsNominal && type.Nominal is IlEnumType;

    /// <summary>An enum value read as its whole enum: every contract of an enum implies the enum's own name.</summary>
    internal static bool IsEnumWidening(IlValueType source, IlValueType target) =>
        IsSameEnum(source, target) && ((IlEnumType)target.Nominal!).IsWholeEnum;

    /// <summary>Two contracts of one enum: one converts into the other where the virtual machine checks it.</summary>
    internal static bool IsSameEnum(IlValueType source, IlValueType target) =>
        IsEnumValue(source) && IsEnumValue(target) &&
        ReferenceEquals(((IlEnumType)source.Nominal!).Layout, ((IlEnumType)target.Nominal!).Layout);

    /// <summary>
    /// Whether a variant's one payload takes any value, as Ok and Err do: a payload of a scalar IL type is then
    /// built into the variant's specialized class, which holds it as that scalar.
    /// </summary>
    private bool IsAnyPayload(FletEnumVariantDefinition variant) =>
        _module.GetRuntimeTypeCheck(variant.RuntimePayloadTypes?[0] ?? variant.PayloadTypes[0])
            is { Shape: FletRuntimeTypeCheck.Kind.Any, Nullable: true };

    /// <summary>
    /// The scalar a payload read is checked against by the very next instruction, the binding of a pattern such as
    /// <c>Ok(value)</c>: the read then yields that scalar, and the emitter performs the check itself on any value
    /// that does not hold the payload as that scalar already. Only for a check nothing jumps to, so that the read
    /// is the only way in.
    /// </summary>
    private bool TryGetCheckedPayloadType(FletFunction function, int instructionIndex, int endPoint, out IlValueType type)
    {
        type = default;
        int next = instructionIndex + 1;
        if (next >= endPoint || next >= _module.Instructions.Count ||
            _module.Instructions[next] is not { OpCode: OpCode.CheckType } check ||
            (uint)check.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[check.Operand].Kind != FletValueKind.String ||
            !TryMapType(_module.Constants[check.Operand].AsString(), out IlValueType expected) ||
            !IlEnumLayout.TryGetSpecializedPayload(expected, out IlValueType held) || held != expected ||
            JumpTargets(function, endPoint).Contains(next))
        {
            return false;
        }
        type = expected;
        return true;
    }

    private FletFunction? _jumpTargetsOf;
    private HashSet<int> _jumpTargets = [];

    /// <summary>The instructions of a function some jump, branch or handler lands on.</summary>
    private HashSet<int> JumpTargets(FletFunction function, int endPoint)
    {
        if (ReferenceEquals(_jumpTargetsOf, function))
            return _jumpTargets;
        HashSet<int> targets = [];
        for (int index = Math.Max(0, function.EntryPoint); index < endPoint && index < _module.Instructions.Count; index++)
        {
            if (_module.Instructions[index].OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.EnterTry)
                targets.Add(_module.Instructions[index].Operand);
        }
        _jumpTargetsOf = function;
        _jumpTargets = targets;
        return targets;
    }

    /// <summary>The subject of a variant test or a payload read: a dynamic value, or an enum object.</summary>
    private bool TryPopEnumSubject(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        if (state.Stack.Count > 0 && IsEnumValue(state.Stack[^1]))
        {
            state.Stack.RemoveAt(state.Stack.Count - 1);
            failureReason = null;
            return true;
        }
        return TryPopDynamic(function, instruction, state, out _, out failureReason);
    }

    /// <summary>
    /// How many values an opcode takes off the stack (or reads in place, for the ones that peek). Only used to
    /// box nominal operands, so an opcode that takes none needs no entry.
    /// </summary>
    internal static int GetOperandCount(BytecodeModule module, Instruction instruction) => instruction.OpCode switch
    {
        OpCode.StoreGlobal or OpCode.StoreLocal or OpCode.CreateObjectFieldReference or
            OpCode.CreateNativePropertyReference or OpCode.LoadReference or OpCode.CheckType or OpCode.TypeIs or
            OpCode.CastType or
            OpCode.CopyValue or OpCode.Duplicate or OpCode.Negate or OpCode.Not or OpCode.ToBoolean or
            OpCode.JumpIfFalse or OpCode.GetObjectField or OpCode.GetIterationVersion or OpCode.CheckRangeStep or
            OpCode.GetNativeProperty or OpCode.Return or OpCode.Pop or OpCode.StoreUpvalue or
            OpCode.IsEnumVariant or OpCode.GetEnumPayload or OpCode.CopyRecord or OpCode.GetRecordField => 1,
        OpCode.CreateIndexReference or OpCode.StoreReference or OpCode.StoreReferenceDiscard or OpCode.Add or
            OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or OpCode.Equal or
            OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or
            OpCode.SetObjectField or OpCode.InitializeObjectField or OpCode.GetIndex or
            OpCode.GetIterationCount or OpCode.AppendChildren or OpCode.UpdateRecordField => 2,
        OpCode.SetIndex or OpCode.GetIterationItem or OpCode.GetIterationValue => 3,
        OpCode.SliceList => 4,
        OpCode.Throw => instruction.Operand == 0 ? 1 : 0,
        OpCode.CallFlet or OpCode.CallNative or OpCode.CallExtern or OpCode.MakeRecord => instruction.Operand2,
        OpCode.CallObjectMethod or OpCode.CallNativeMethod or OpCode.CallValue => instruction.Operand2 + 1,
        OpCode.CreateError or OpCode.CreateList => instruction.Operand,
        OpCode.CreateMap => instruction.Operand * 2,
        OpCode.MakeEnum => (uint)instruction.Operand < (uint)module.Enums.Count &&
            (uint)instruction.Operand2 < (uint)module.Enums[instruction.Operand].Variants.Count
                ? module.Enums[instruction.Operand].Variants[instruction.Operand2].PayloadTypes.Count
                : 0,
        _ => 0
    };

    private int GetOperandCount(Instruction instruction) => GetOperandCount(_module, instruction);

    /// <summary>The opcodes that take an element reference as it is: a load or a store through it, a copy, a drop.</summary>
    internal static bool IsElementReferenceAware(Instruction instruction) => instruction.OpCode is
        OpCode.LoadReference or OpCode.StoreReference or OpCode.StoreReferenceDiscard or OpCode.Duplicate or
        OpCode.Pop;

    /// <summary>Widens the element references among an opcode's operands into runtime reference objects.</summary>
    private static void WidenElementReferences(FlowState state, int operandCount)
    {
        for (int index = Math.Max(0, state.Stack.Count - operandCount); index < state.Stack.Count; index++)
        {
            if (state.Stack[index].IsElementReference)
                state.Stack[index] = state.Stack[index].Widen();
        }
    }

    /// <summary>Replaces every nominal value among the top operands by the dynamic value it boxes to.</summary>
    internal static void WidenNominalOperands(List<IlValueType> stack, int operandCount)
    {
        for (int index = Math.Max(0, stack.Count - operandCount); index < stack.Count; index++)
            stack[index] = stack[index].Widen();
    }

    private static void WidenNominalOperands(FlowState state, int operandCount) =>
        WidenNominalOperands(state.Stack, operandCount);

    /// <summary>
    /// A field reference on an object of a generated class: a managed reference straight to the .NET field,
    /// carrying the field it points into so a store through it still meets the field's contract. A constant
    /// field keeps the dynamic path, whose reference refuses it with FLET2402 as the virtual machine does.
    /// </summary>
    private bool TryGetTypedFieldReference(Instruction instruction, FlowState state, out IlValueType reference)
    {
        reference = default;
        if (state.Stack.Count == 0 || (uint)instruction.Operand2 >= (uint)_module.Classes.Count)
            return false;
        int slot = instruction.Operand;
        IlValueType receiver = state.Stack[^1];
        if (receiver.Nominal is IlStructLayout structLayout && (receiver.IsNominal || receiver.IsNominalReference))
        {
            // Every field of a value struct is reached by address, a dynamic one included: the dynamic path
            // would box the struct, and a store into the box would be lost to the struct itself.
            if (structLayout.Definition.Id != instruction.Operand2 || (uint)slot >= (uint)structLayout.Fields.Length ||
                structLayout.Definition.Fields[slot].IsConst)
            {
                return false;
            }
            reference = IlValueType.FromReference(structLayout.FieldTypes[slot]) with
            {
                FieldOrigin = new IlFieldOrigin(structLayout.Definition, slot, structLayout.Fields[slot],
                    structLayout.FieldTypes[slot], structLayout.DefinitionField)
            };
            return true;
        }
        if (receiver.Nominal is not IlClassLayout layout || !receiver.IsNominal ||
            (uint)slot >= (uint)layout.Fields.Length ||
            types!.GetClass(instruction.Operand2) is not { } staticLayout ||
            !layout.DerivesFrom(staticLayout) ||
            layout.FieldTypes[slot].IsDynamic ||
            layout.Definition.Fields[slot].IsConst)
        {
            return false;
        }
        reference = IlValueType.FromReference(layout.FieldTypes[slot]) with
        {
            FieldOrigin = new IlFieldOrigin(layout.Definition, slot, layout.Fields[slot], layout.FieldTypes[slot],
                layout.DefinitionField)
        };
        return true;
    }
}
