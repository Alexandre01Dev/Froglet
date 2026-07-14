using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Runtime;
using FletOpCode = Froglet.Bytecode.OpCode;

namespace Froglet.Compilation.Il;

internal sealed class DynamicMethodEmitter(BytecodeModule module)
{
    public FletIlCompiledFunction Emit(TypedFunction function)
    {
        Type[] parameterTypes = function.ParameterTypes.Select(ToSystemType).ToArray();
        Type returnType = ToSystemType(function.ReturnType);
        DynamicMethod method = new(
            $"Froglet_{SanitizeName(function.Function.Name)}",
            returnType,
            parameterTypes,
            typeof(FletIlCompiler).Module,
            skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        LocalBuilder?[] locals = DeclareLocals(il, function.LocalTypes);
        Dictionary<IlValueType, LocalBuilder> numericScratches = DeclareNumericScratches(il);
        CopyParametersToLocals(il, function, locals);

        int entryPoint = function.Function.EntryPoint;
        Label?[] labels = new Label?[function.States.Length];
        for (int index = 0; index < function.States.Length; index++)
        {
            if (function.States[index] is not null)
                labels[index] = il.DefineLabel();
        }

        for (int instructionIndex = entryPoint; instructionIndex < function.EndPoint; instructionIndex++)
        {
            FlowState? state = function.States[instructionIndex - entryPoint];
            if (state is null)
                continue;

            il.MarkLabel(labels[instructionIndex - entryPoint]!.Value);
            EmitInstruction(
                il,
                module.Instructions[instructionIndex],
                state,
                function,
                entryPoint,
                labels,
                locals,
                numericScratches);
        }

        return new FletIlCompiledFunction(
            function.Function.Name,
            method,
            parameterTypes,
            returnType);
    }

    private void EmitInstruction(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        TypedFunction function,
        int entryPoint,
        Label?[] labels,
        LocalBuilder?[] locals,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        switch (instruction.OpCode)
        {
            case FletOpCode.LoadConstant:
                EmitConstant(il, module.Constants[instruction.Operand]);
                break;
            case FletOpCode.LoadLocal:
                il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!);
                break;
            case FletOpCode.StoreLocal:
                EmitConversion(il, state.Stack[^1], function.LocalTypes[instruction.Operand]!.Value);
                il.Emit(OpCodes.Stloc, locals[instruction.Operand]!);
                break;
            case FletOpCode.CheckType:
                EmitTypeCheckConversion(il, instruction, state);
                break;
            case FletOpCode.Duplicate:
                il.Emit(OpCodes.Dup);
                break;
            case FletOpCode.Pop:
                il.Emit(OpCodes.Pop);
                break;
            case FletOpCode.Add:
            case FletOpCode.Subtract:
            case FletOpCode.Multiply:
            case FletOpCode.Divide:
            case FletOpCode.Remainder:
                EmitNumericBinary(il, instruction.OpCode, state, numericScratches);
                break;
            case FletOpCode.Negate:
                EmitNegate(il, state.Stack[^1], numericScratches);
                break;
            case FletOpCode.Equal:
            case FletOpCode.NotEqual:
                EmitEquality(il, instruction.OpCode, state, numericScratches);
                break;
            case FletOpCode.Less:
            case FletOpCode.LessOrEqual:
            case FletOpCode.Greater:
            case FletOpCode.GreaterOrEqual:
                EmitComparison(il, instruction.OpCode, state, numericScratches);
                break;
            case FletOpCode.Not:
                EmitBooleanNot(il);
                break;
            case FletOpCode.ToBoolean:
                break;
            case FletOpCode.Jump:
                il.Emit(OpCodes.Br, GetLabel(instruction.Operand, entryPoint, labels));
                break;
            case FletOpCode.JumpIfFalse:
                il.Emit(OpCodes.Brfalse, GetLabel(instruction.Operand, entryPoint, labels));
                break;
            case FletOpCode.Return:
                EmitConversion(il, state.Stack[^1], function.ReturnType);
                il.Emit(OpCodes.Ret);
                break;
            default:
                throw new InvalidOperationException(
                    $"Typed IL lowering accepted unsupported opcode '{instruction.OpCode}'.");
        }
    }

    private void EmitTypeCheckConversion(ILGenerator il, Instruction instruction, FlowState state)
    {
        string expectedName = module.Constants[instruction.Operand].AsString();
        if (!TypedBytecodeLowerer.TryMapType(expectedName, out IlValueType expectedType))
            throw new InvalidOperationException($"Typed IL accepted unsupported type check '{expectedName}'.");
        EmitConversion(il, state.Stack[^1], expectedType);
    }

    private static void EmitNumericBinary(
        ILGenerator il,
        FletOpCode opCode,
        FlowState state,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        IlValueType resultType = PrepareNumericPair(il, state, numericScratches);
        if (resultType.NumericType!.IsFloatingPoint)
        {
            il.Emit(opCode switch
            {
                FletOpCode.Add => OpCodes.Add,
                FletOpCode.Subtract => OpCodes.Sub,
                FletOpCode.Multiply => OpCodes.Mul,
                FletOpCode.Divide => OpCodes.Div,
                FletOpCode.Remainder => OpCodes.Rem,
                _ => throw new InvalidOperationException($"Unsupported numeric opcode '{opCode}'.")
            });
            return;
        }

        bool unsigned = resultType.NumericType.IsUnsigned;
        il.Emit(opCode switch
        {
            FletOpCode.Add => unsigned ? OpCodes.Add_Ovf_Un : OpCodes.Add_Ovf,
            FletOpCode.Subtract => unsigned ? OpCodes.Sub_Ovf_Un : OpCodes.Sub_Ovf,
            FletOpCode.Multiply => unsigned ? OpCodes.Mul_Ovf_Un : OpCodes.Mul_Ovf,
            FletOpCode.Divide => unsigned ? OpCodes.Div_Un : OpCodes.Div,
            FletOpCode.Remainder => unsigned ? OpCodes.Rem_Un : OpCodes.Rem,
            _ => throw new InvalidOperationException($"Unsupported numeric opcode '{opCode}'.")
        });
    }

    private static void EmitNegate(
        ILGenerator il,
        IlValueType type,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        if (type.NumericType!.IsFloatingPoint)
        {
            il.Emit(OpCodes.Neg);
            return;
        }

        LocalBuilder scratch = numericScratches[type];
        il.Emit(OpCodes.Stloc, scratch);
        EmitIntegerZero(il, type);
        il.Emit(OpCodes.Ldloc, scratch);
        il.Emit(OpCodes.Sub_Ovf);
        EmitConversion(il, IntegerStackType(type), type);
    }

    private static void EmitEquality(
        ILGenerator il,
        FletOpCode opCode,
        FlowState state,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        IlValueType left = state.Stack[^2];
        IlValueType right = state.Stack[^1];
        if (left.IsNumeric && right.IsNumeric)
            PrepareNumericPair(il, state, numericScratches);

        il.Emit(OpCodes.Ceq);
        if (opCode == FletOpCode.NotEqual)
            EmitBooleanNot(il);
    }

    private static void EmitComparison(
        ILGenerator il,
        FletOpCode opCode,
        FlowState state,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        IlValueType comparisonType = PrepareNumericPair(il, state, numericScratches);
        bool unsigned = comparisonType.NumericType!.IsUnsigned;
        bool unorderedIsTrue = unsigned || comparisonType.NumericType.IsFloatingPoint;
        switch (opCode)
        {
            case FletOpCode.Less:
                il.Emit(unsigned ? OpCodes.Clt_Un : OpCodes.Clt);
                break;
            case FletOpCode.LessOrEqual:
                il.Emit(unorderedIsTrue ? OpCodes.Cgt_Un : OpCodes.Cgt);
                EmitBooleanNot(il);
                break;
            case FletOpCode.Greater:
                il.Emit(unsigned ? OpCodes.Cgt_Un : OpCodes.Cgt);
                break;
            case FletOpCode.GreaterOrEqual:
                il.Emit(unorderedIsTrue ? OpCodes.Clt_Un : OpCodes.Clt);
                EmitBooleanNot(il);
                break;
            default:
                throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.");
        }
    }

    private static IlValueType PrepareNumericPair(
        ILGenerator il,
        FlowState state,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        IlValueType left = state.Stack[^2];
        IlValueType right = state.Stack[^1];
        if (!FletTypeFacts.TryPromoteNumericTypes(
                left.NumericType!.CanonicalName,
                right.NumericType!.CanonicalName,
                out FletNumericType? promotedNumericType))
        {
            throw new InvalidOperationException(
                $"Typed IL accepted incompatible numeric types '{left.DisplayName}' and '{right.DisplayName}'.");
        }

        IlValueType result = IlValueType.FromNumeric(promotedNumericType!);
        LocalBuilder rightScratch = numericScratches[right];
        il.Emit(OpCodes.Stloc, rightScratch);
        EmitConversion(il, left, result);
        il.Emit(OpCodes.Ldloc, rightScratch);
        EmitConversion(il, right, result);
        return result;
    }

    private static void EmitConversion(ILGenerator il, IlValueType source, IlValueType target)
    {
        if (source == target)
            return;
        if (!source.IsNumeric || !target.IsNumeric)
        {
            throw new InvalidOperationException(
                $"Typed IL accepted conversion from '{source.DisplayName}' to '{target.DisplayName}'.");
        }

        FletNumericType sourceNumeric = source.NumericType!;
        FletNumericType targetNumeric = target.NumericType!;
        if (targetNumeric.IsFloatingPoint)
        {
            if (sourceNumeric.IsFloatingPoint &&
                sourceNumeric.BitWidth == 64 &&
                targetNumeric.BitWidth == 32)
            {
                il.Emit(
                    OpCodes.Call,
                    typeof(IlNumericConversions).GetMethod(nameof(IlNumericConversions.ToFloat32Checked))!);
                return;
            }
            if (sourceNumeric.IsUnsigned)
                il.Emit(OpCodes.Conv_R_Un);
            il.Emit(targetNumeric.BitWidth == 32 ? OpCodes.Conv_R4 : OpCodes.Conv_R8);
            return;
        }

        bool unsignedSource = sourceNumeric.IsUnsigned;
        il.Emit(GetCheckedIntegerConversion(targetNumeric, unsignedSource));
    }

    private static System.Reflection.Emit.OpCode GetCheckedIntegerConversion(
        FletNumericType target,
        bool unsignedSource) =>
        (target.ClrType, unsignedSource) switch
        {
            (Type type, false) when type == typeof(sbyte) => OpCodes.Conv_Ovf_I1,
            (Type type, true) when type == typeof(sbyte) => OpCodes.Conv_Ovf_I1_Un,
            (Type type, false) when type == typeof(byte) => OpCodes.Conv_Ovf_U1,
            (Type type, true) when type == typeof(byte) => OpCodes.Conv_Ovf_U1_Un,
            (Type type, false) when type == typeof(short) => OpCodes.Conv_Ovf_I2,
            (Type type, true) when type == typeof(short) => OpCodes.Conv_Ovf_I2_Un,
            (Type type, false) when type == typeof(ushort) => OpCodes.Conv_Ovf_U2,
            (Type type, true) when type == typeof(ushort) => OpCodes.Conv_Ovf_U2_Un,
            (Type type, false) when type == typeof(int) => OpCodes.Conv_Ovf_I4,
            (Type type, true) when type == typeof(int) => OpCodes.Conv_Ovf_I4_Un,
            (Type type, false) when type == typeof(uint) => OpCodes.Conv_Ovf_U4,
            (Type type, true) when type == typeof(uint) => OpCodes.Conv_Ovf_U4_Un,
            (Type type, false) when type == typeof(long) => OpCodes.Conv_Ovf_I8,
            (Type type, true) when type == typeof(long) => OpCodes.Conv_Ovf_I8_Un,
            (Type type, false) when type == typeof(ulong) => OpCodes.Conv_Ovf_U8,
            (Type type, true) when type == typeof(ulong) => OpCodes.Conv_Ovf_U8_Un,
            _ => throw new InvalidOperationException($"Unsupported integer conversion target '{target.CanonicalName}'.")
        };

    private static IlValueType IntegerStackType(IlValueType type)
    {
        if (type.NumericType!.BitWidth == 64)
            return type;
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Int32, out FletNumericType? int32Type);
        return IlValueType.FromNumeric(int32Type!);
    }

    private static void EmitIntegerZero(ILGenerator il, IlValueType type)
    {
        if (type.NumericType!.BitWidth == 64)
            il.Emit(OpCodes.Ldc_I8, 0L);
        else
            il.Emit(OpCodes.Ldc_I4_0);
    }

    private static LocalBuilder?[] DeclareLocals(ILGenerator il, IlValueType?[] localTypes)
    {
        LocalBuilder?[] locals = new LocalBuilder?[localTypes.Length];
        for (int index = 0; index < localTypes.Length; index++)
        {
            if (localTypes[index] is IlValueType type)
                locals[index] = il.DeclareLocal(ToSystemType(type));
        }
        return locals;
    }

    private static Dictionary<IlValueType, LocalBuilder> DeclareNumericScratches(ILGenerator il) =>
        FletTypeFacts.NumericTypes.ToDictionary(
            IlValueType.FromNumeric,
            numericType => il.DeclareLocal(numericType.ClrType));

    private static void CopyParametersToLocals(
        ILGenerator il,
        TypedFunction function,
        LocalBuilder?[] locals)
    {
        for (int index = 0; index < function.ParameterTypes.Length; index++)
        {
            il.Emit(OpCodes.Ldarg, index);
            il.Emit(OpCodes.Stloc, locals[index]!);
        }
    }

    private static void EmitConstant(ILGenerator il, FletValue value)
    {
        switch (value.Kind)
        {
            case FletValueKind.Integer:
                il.Emit(OpCodes.Ldc_I8, value.AsInteger());
                break;
            case FletValueKind.Float:
                il.Emit(OpCodes.Ldc_R8, value.AsFloat());
                break;
            case FletValueKind.Bool:
                il.Emit(value.AsBoolean() ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                break;
            default:
                throw new InvalidOperationException($"Unsupported typed IL constant '{value.Kind}'.");
        }
    }

    private static void EmitBooleanNot(ILGenerator il)
    {
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ceq);
    }

    private static Label GetLabel(int instructionIndex, int entryPoint, Label?[] labels) =>
        labels[instructionIndex - entryPoint] ??
        throw new InvalidOperationException("Typed IL branch target was not lowered.");

    private static Type ToSystemType(IlValueType type) => type.ClrType;

    private static string SanitizeName(string name) =>
        new(name.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());
}
