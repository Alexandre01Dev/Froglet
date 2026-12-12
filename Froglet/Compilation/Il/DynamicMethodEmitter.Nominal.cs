using System.Reflection;
using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Runtime;
using FletOpCode = Froglet.Bytecode.OpCode;

namespace Froglet.Compilation.Il;

/// <summary>
/// Emission of the nominal values a refined lowering produces: records held as generated structs, the boxing
/// of a nominal operand an opcode does not handle itself, and the checked conversions that repeat the virtual
/// machine's contract where a dynamic value enters a nominal slot.
/// </summary>
internal sealed partial class DynamicMethodEmitter
{
    private static bool HasNominalSignature(TypedFunction function) =>
        function.ReturnType.IsNominal ||
        function.ParameterTypes.Any(type => type.IsNominal || type.IsNominalReference);

    /// <summary>
    /// Turns a struct receiver into an address: one that already is an address stays, a value is parked in a
    /// temporary first. Anything else is left as it is.
    /// </summary>
    private static void EmitStructReceiverAddress(ILGenerator il, IlValueType receiver)
    {
        if (!receiver.IsNominal || receiver.Nominal is not IlStructLayout layout)
            return;
        LocalBuilder temporary = il.DeclareLocal(layout.ValueType);
        il.Emit(OpCodes.Stloc, temporary);
        il.Emit(OpCodes.Ldloca, temporary);
    }

    /// <summary>Converts between a nominal value and its uniform form; refuses anything the lowerer refuses.</summary>
    private static void EmitNominalConversion(ILGenerator il, IlValueType source, IlValueType target)
    {
        if (source.IsElementReference)
        {
            // An element reference becomes the runtime's reference object only where it has to.
            if (!target.IsDynamicReference || target.IsElementReference)
                throw new InvalidOperationException(
                    $"Typed IL accepted a conversion from '{source.DisplayName}' to '{target.DisplayName}'.");
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.MaterializeElement)));
            return;
        }
        if (source.IsNominalReference)
        {
            // A struct's address read as its value, and boxed if the value has to be dynamic.
            if (source.Nominal is not IlStructLayout addressed ||
                !(target.IsDynamic || (target.IsNominal && ReferenceEquals(target.Nominal, addressed))))
            {
                throw new InvalidOperationException(
                    $"Typed IL accepted a conversion from '{source.DisplayName}' to '{target.DisplayName}'.");
            }
            il.Emit(OpCodes.Ldobj, addressed.ValueType);
            if (target.IsDynamic)
                EmitBox(il, addressed);
            return;
        }
        if (IlNullableScalarType.Is(target, out IlNullableScalarType? nullableTarget) && !source.IsNominal &&
            !source.IsDynamic)
        {
            EmitToNullableScalar(il, source, nullableTarget);
            return;
        }
        if (source.IsNominal && target.IsNominal)
        {
            // The same type, or a class read as its base: the reference already has the target's .NET type.
            if (!ReferenceEquals(source.Nominal, target.Nominal) && !TypedBytecodeLowerer.IsClassUpcast(source, target) &&
                !TypedBytecodeLowerer.IsEnumWidening(source, target))
                throw new InvalidOperationException(
                    $"Typed IL accepted a conversion from '{source.DisplayName}' to '{target.DisplayName}'.");
            return;
        }
        if (source.IsNominal && target.IsDynamic)
        {
            EmitBox(il, source.Nominal!);
            return;
        }
        if (source.IsDynamic && target.IsNominal)
        {
            EmitUnbox(il, target.Nominal!);
            return;
        }
        throw new InvalidOperationException(
            $"Typed IL accepted a conversion from '{source.DisplayName}' to '{target.DisplayName}'.");
    }

    private static void EmitBox(ILGenerator il, IlNominalType nominal)
    {
        switch (nominal)
        {
            case IlRecordLayout record:
                record.EmitBox(il);
                return;
            case IlClassLayout:
                il.Emit(OpCodes.Call, IlTypedOperations.FromObjectMethod);
                return;
            case IlStructLayout structLayout:
                il.Emit(OpCodes.Call, structLayout.BoxMethod);
                return;
            case IlNullableScalarType nullable:
                il.Emit(OpCodes.Call, NullableScalarMethod("Box", nullable));
                return;
            case IlEnumType:
                il.Emit(OpCodes.Call, FromEnumValueMethod);
                return;
            default:
                throw new InvalidOperationException($"No boxing for nominal type '{nominal.Name}'.");
        }
    }

    private static void EmitUnbox(ILGenerator il, IlNominalType nominal)
    {
        switch (nominal)
        {
            case IlRecordLayout record:
                record.EmitUnbox(il);
                return;
            case IlClassLayout layout:
                il.Emit(OpCodes.Call, layout.UnboxMethod!);
                return;
            case IlStructLayout structLayout:
                il.Emit(OpCodes.Call, structLayout.UnboxMethod);
                return;
            case IlNullableScalarType nullable:
                il.Emit(OpCodes.Call, NullableScalarMethod("Unbox", nullable));
                return;
            case IlEnumType:
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.UnboxEnum)));
                return;
            default:
                throw new InvalidOperationException($"No unboxing for nominal type '{nominal.Name}'.");
        }
    }

    private static MethodInfo IsBoxedMethod(IlNominalType nominal) => nominal switch
    {
        IlRecordLayout record => record.IsBoxedMethod,
        IlClassLayout layout => layout.IsBoxedMethod!,
        IlStructLayout structLayout => structLayout.IsBoxedMethod,
        IlNullableScalarType nullable => NullableScalarMethod("Is", nullable),
        // Only the enum's own name is proven by the class: an instantiation of Result checks its payload.
        IlEnumType { IsWholeEnum: true } enumType => enumType.Layout.IsBoxedMethod,
        IlEnumType => IlTypedOperations.Method(nameof(IlTypedOperations.NeverProven)),
        _ => throw new InvalidOperationException($"No box test for nominal type '{nominal.Name}'.")
    };

    /// <summary>The conversion helper of a nullable scalar: <c>Box</c>, <c>Unbox</c> or the acceptance test <c>Is</c>.</summary>
    private static MethodInfo NullableScalarMethod(string operation, IlNullableScalarType nullable) =>
        IlValueConversions.NullableMethod(operation + "Nullable" + (
            ReferenceEquals(nullable, IlNullableScalarType.Int) ? "Int64"
            : ReferenceEquals(nullable, IlNullableScalarType.Float) ? "Float64"
            : "Boolean"));

    /// <summary>
    /// A scalar or the null literal as a nullable scalar: a scalar is converted to the nullable's own as it would
    /// be to the scalar itself, and null is the empty value. The lowerer accepts no other source.
    /// </summary>
    private static void EmitToNullableScalar(ILGenerator il, IlValueType source, IlNullableScalarType target)
    {
        if (source.IsNull)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Call, IlValueConversions.NullableGenericMethod(
                nameof(IlValueConversions.NoValue), target.Underlying.ClrType));
            return;
        }
        if (!source.IsNumeric && !source.IsBoolean)
            throw new InvalidOperationException(
                $"Typed IL accepted a conversion from '{source.DisplayName}' to '{target.Name}'.");
        EmitConversion(il, source, target.Underlying);
        il.Emit(OpCodes.Newobj, target.SlotType.GetConstructor([target.Underlying.ClrType])!);
    }

    /// <summary>
    /// Narrows a nullable scalar to its scalar where the virtual machine checks the scalar's contract
    /// (<c>IlValueConversions.Narrow</c>): one call, as the dynamic check it replaces was.
    /// </summary>
    private static void EmitNullableScalarToUnderlying(
        ILGenerator il,
        IlNullableScalarType source,
        string expectedType,
        FieldBuilder contextField)
    {
        il.Emit(OpCodes.Ldstr, expectedType);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, IlValueConversions.NullableGenericMethod(
            nameof(IlValueConversions.Narrow), source.Underlying.ClrType));
    }

    /// <summary>
    /// Converts the value on top of the stack to a nominal type at a point where the virtual machine checks the
    /// value's contract. A value that already is this type passes; a box of it passes after one type test; any
    /// other value goes through <paramref name="emitContractCheck"/>, which receives it as a dynamic value on
    /// the stack, must consume it, and either throws the virtual machine's own error or accepts it.
    /// </summary>
    private void EmitCheckedToNominal(
        ILGenerator il,
        IlValueType source,
        IlValueType target,
        Action<ILGenerator> emitContractCheck)
    {
        if (target.Nominal is IlEnumType enumTarget)
        {
            EmitCheckedToEnum(il, source, enumTarget, emitContractCheck);
            return;
        }
        if (source.IsNominal && (ReferenceEquals(source.Nominal, target.Nominal) ||
                                 TypedBytecodeLowerer.IsClassUpcast(source, target)))
            return;
        if (source.IsNominalReference && ReferenceEquals(source.Nominal, target.Nominal))
        {
            EmitConversion(il, source, target);
            return;
        }
        if (IlNullableScalarType.Is(target, out IlNullableScalarType? nullable) &&
            (source.IsNull || source.IsNumeric || source.IsBoolean))
        {
            EmitToNullableScalar(il, source, nullable);
            return;
        }
        EmitConversion(il, source, source.Widen());
        if (!source.Widen().IsDynamic)
            EmitConversion(il, source.Widen(), IlValueType.Dynamic);
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        Label accepted = il.DefineLabel();
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Call, IsBoxedMethod(target.Nominal!));
        il.Emit(OpCodes.Brtrue, accepted);
        il.Emit(OpCodes.Ldloc, value);
        emitContractCheck(il);
        il.MarkLabel(accepted);
        il.Emit(OpCodes.Ldloc, value);
        EmitUnbox(il, target.Nominal!);
    }

    /// <summary>
    /// Boxes every nominal value among an opcode's operands, in place, for an opcode that only knows dynamic
    /// values, and returns the state that opcode should be emitted against. The slots above the deepest nominal
    /// one are parked in locals and put back in order.
    /// </summary>
    private FlowState BoxNominalOperands(ILGenerator il, Instruction instruction, FlowState state, bool force = false)
    {
        if (types is null)
            return state;
        // A nominal-aware opcode keeps its nominal operands; an element reference is kept only by the
        // opcodes that load or store through it, and becomes the runtime's reference object for any other.
        bool nominalAware = !force && (TypedBytecodeLowerer.IsNominalAware(module, types, instruction) ||
                                       TypedBytecodeLowerer.IsNullableScalarAware(module, instruction, state.Stack) ||
                                       TypedBytecodeLowerer.IsEnumAware(instruction, state.Stack));
        bool elementAware = !force && TypedBytecodeLowerer.IsElementReferenceAware(instruction);
        bool MustBox(IlValueType operand) =>
            (!nominalAware && (operand.IsNominal || operand.IsNominalReference)) ||
            (!elementAware && operand.IsElementReference);
        int operandCount = Math.Min(TypedBytecodeLowerer.GetOperandCount(module, instruction), state.Stack.Count);
        int deepest = -1;
        for (int depth = 0; depth < operandCount; depth++)
        {
            if (MustBox(state.Stack[state.Stack.Count - 1 - depth]))
                deepest = depth;
        }
        if (deepest < 0)
            return state;

        if (deepest == 0)
        {
            EmitConversion(il, state.Stack[^1], state.Stack[^1].Widen());
        }
        else
        {
            LocalBuilder[] parked = new LocalBuilder[deepest + 1];
            IlValueType[] parkedTypes = new IlValueType[deepest + 1];
            for (int depth = 0; depth <= deepest; depth++)
            {
                IlValueType type = state.Stack[state.Stack.Count - 1 - depth];
                parkedTypes[depth] = MustBox(type) ? type.Widen() : type;
                EmitConversion(il, type, parkedTypes[depth]);
                parked[depth] = il.DeclareLocal(ToSystemType(parkedTypes[depth]));
                il.Emit(OpCodes.Stloc, parked[depth]);
            }
            for (int depth = deepest; depth >= 0; depth--)
                il.Emit(OpCodes.Ldloc, parked[depth]);
        }

        FlowState boxed = state.Clone();
        for (int depth = 0; depth < operandCount; depth++)
        {
            int index = boxed.Stack.Count - 1 - depth;
            if (MustBox(boxed.Stack[index]))
                boxed.Stack[index] = boxed.Stack[index].Widen();
        }
        return boxed;
    }

    /// <summary>
    /// The four record operations on a record that has a generated layout: built as a struct, read and copied
    /// with one field access, updated by writing one field of a copy. Nothing is allocated. A receiver that is
    /// not already the struct is unboxed first, which refuses a value of any other type with the same FLET2005
    /// the virtual machine's record handlers raise.
    /// </summary>
    private void EmitTypedRecordOperation(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlRecordLayout layout,
        FieldBuilder contextField)
    {
        IlValueType nominal = IlValueType.FromNominal(layout);
        switch (instruction.OpCode)
        {
            case FletOpCode.MakeRecord:
            {
                int count = layout.Fields.Length;
                int start = state.Stack.Count - count;
                LocalBuilder[] fields = new LocalBuilder[count];
                for (int index = count - 1; index >= 0; index--)
                {
                    fields[index] = il.DeclareLocal(ToSystemType(state.Stack[start + index]));
                    il.Emit(OpCodes.Stloc, fields[index]);
                }
                // The virtual machine checks the fields in declaration order once all of them are evaluated,
                // so the checks run here in that order too, after every value is parked.
                for (int index = 0; index < count; index++)
                {
                    il.Emit(OpCodes.Ldloc, fields[index]);
                    EmitRecordFieldValue(il, state.Stack[start + index], layout, index, contextField);
                }
                il.Emit(OpCodes.Newobj, layout.ValueConstructor);
                return;
            }
            case FletOpCode.CopyRecord:
                EmitRecordReceiver(il, state.Stack[^1], nominal);
                return;
            case FletOpCode.GetRecordField:
                EmitRecordReceiver(il, state.Stack[^1], nominal);
                il.Emit(OpCodes.Ldfld, layout.Fields[instruction.Operand]);
                if (layout.FieldTypes[instruction.Operand].IsDynamic)
                {
                    // A dynamic field may hold a struct object, which a read copies, as the VM's handler does.
                    LocalBuilder fieldValue = il.DeclareLocal(typeof(FletValue));
                    il.Emit(OpCodes.Stloc, fieldValue);
                    il.Emit(OpCodes.Ldsfld, contextField);
                    il.Emit(OpCodes.Ldloc, fieldValue);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CopyValue)));
                }
                return;
            default:
            {
                int fieldIndex = instruction.Operand;
                LocalBuilder value = il.DeclareLocal(ToSystemType(state.Stack[^1]));
                il.Emit(OpCodes.Stloc, value);
                EmitRecordReceiver(il, state.Stack[^2], nominal);
                LocalBuilder copy = il.DeclareLocal(layout.ValueType);
                il.Emit(OpCodes.Stloc, copy);
                il.Emit(OpCodes.Ldloca, copy);
                il.Emit(OpCodes.Ldloc, value);
                EmitRecordFieldValue(il, state.Stack[^1], layout, fieldIndex, contextField);
                il.Emit(OpCodes.Stfld, layout.Fields[fieldIndex]);
                il.Emit(OpCodes.Ldloc, copy);
                return;
            }
        }
    }

    /// <summary>Brings a record operation's receiver to the record's struct, unboxing a dynamic one.</summary>
    private static void EmitRecordReceiver(ILGenerator il, IlValueType receiver, IlValueType nominal)
    {
        if (receiver.IsNominal && ReferenceEquals(receiver.Nominal, nominal.Nominal))
            return;
        EmitConversion(il, receiver, receiver.Widen());
        EmitConversion(il, receiver.Widen(), nominal);
    }

    /// <summary>
    /// Converts a value on top of the stack to a record field's type. A value whose IL type already is the
    /// field's needs nothing: the virtual machine's check could not fail on it. Any other one is checked against
    /// the field's contract, with the virtual machine's message, before it is converted.
    /// </summary>
    private static void EmitRecordFieldValue(
        ILGenerator il,
        IlValueType source,
        IlRecordLayout layout,
        int fieldIndex,
        FieldBuilder contextField)
    {
        IlValueType target = layout.FieldTypes[fieldIndex];
        if (source == target && !source.IsString)
            return;

        // A String slot can still hold null when a native result typed String returned nothing, and a String
        // field refuses null, so even a matching String goes through the check unless it is not null.
        if (source == target)
        {
            Label done = il.DefineLabel();
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brtrue, done);
            EmitConversion(il, source, IlValueType.Dynamic);
            EmitRecordFieldCheck(il, layout, fieldIndex, contextField);
            EmitConversion(il, IlValueType.Dynamic, target);
            il.MarkLabel(done);
            return;
        }

        EmitConversion(il, source, source.Widen());
        EmitConversion(il, source.Widen(), IlValueType.Dynamic);
        EmitRecordFieldCheck(il, layout, fieldIndex, contextField);
        EmitConversion(il, IlValueType.Dynamic, target);
    }

    private static void EmitRecordFieldCheck(
        ILGenerator il,
        IlRecordLayout layout,
        int fieldIndex,
        FieldBuilder contextField)
    {
        il.Emit(OpCodes.Ldsfld, layout.DefinitionField);
        il.Emit(OpCodes.Ldc_I4, fieldIndex);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.CheckRecordField)));
    }

    /// <summary>
    /// The uniform entry of a function whose signature carries generated types: dynamic arguments in, a dynamic
    /// result out. It checks every parameter contract in declaration order, as the virtual machine does when it
    /// enters a call, before converting and calling the typed body; the body's own prologue then finds the
    /// contracts it still checks already met.
    /// </summary>
    private MethodBuilder DefineUniformWrapper(
        TypeBuilder typeBuilder,
        TypedFunction function,
        int functionId,
        MethodBuilder body,
        FieldBuilder contextField)
    {
        IlValueType[] parameters = function.ParameterTypes;
        Type[] uniformParameters = parameters.Select(type => ToSystemType(type.Widen())).ToArray();
        if (function.Function.Captures.Count != 0)
            uniformParameters = [.. uniformParameters, typeof(FletReferenceCell[])];
        MethodBuilder wrapper = typeBuilder.DefineMethod(
            $"Froglet_{functionId}_{SanitizeName(function.Function.Name)}",
            MethodAttributes.Public | MethodAttributes.Static,
            ToSystemType(function.ReturnType.Widen()),
            uniformParameters);
        ILGenerator il = wrapper.GetILGenerator();
        // Every contract in declaration order, the dynamic ones the body would check too: should two arguments
        // both be wrong, the first one is reported, as the virtual machine reports it.
        for (int index = 0; index < parameters.Length && index < function.Function.Parameters.Count; index++)
        {
            FletParameterInfo parameter = function.Function.Parameters[index];
            string? runtimeTypeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            if (runtimeTypeName is null)
                continue;
            if (parameters[index].IsNominal)
            {
                Label accepted = il.DefineLabel();
                il.Emit(OpCodes.Ldarg, index);
                il.Emit(OpCodes.Call, IsBoxedMethod(parameters[index].Nominal!));
                il.Emit(OpCodes.Brtrue, accepted);
                il.Emit(OpCodes.Ldarg, index);
                EmitParameterContractCall(il, parameter, runtimeTypeName, contextField);
                il.MarkLabel(accepted);
            }
            else if (parameters[index].IsDynamic && RequiresRuntimeContract(runtimeTypeName))
            {
                il.Emit(OpCodes.Ldarg, index);
                EmitParameterContractCall(il, parameter, runtimeTypeName, contextField);
            }
        }
        // A struct method reached through the runtime gets the address of the struct inside the box, so its
        // mutations land in the object the caller holds; an object of the virtual machine's form is copied in
        // and written back afterwards.
        if (parameters.Length > 0 && parameters[0].IsNominalReference && parameters[0].Nominal is IlStructLayout receiverLayout)
        {
            LocalBuilder structCopy = il.DeclareLocal(receiverLayout.ValueType);
            Label copied = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, receiverLayout.IsBoxedMethod);
            il.Emit(OpCodes.Brfalse, copied);
            il.Emit(OpCodes.Ldarga_S, (byte)0);
            il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
            il.Emit(OpCodes.Castclass, receiverLayout.BoxType);
            il.Emit(OpCodes.Ldflda, receiverLayout.BoxValueField);
            EmitWrapperArguments(il, parameters, uniformParameters.Length, firstArgument: 1);
            il.Emit(OpCodes.Call, body);
            EmitConversion(il, function.ReturnType, function.ReturnType.Widen());
            il.Emit(OpCodes.Ret);
            il.MarkLabel(copied);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, receiverLayout.UnboxMethod);
            il.Emit(OpCodes.Stloc, structCopy);
            il.Emit(OpCodes.Ldloca, structCopy);
            EmitWrapperArguments(il, parameters, uniformParameters.Length, firstArgument: 1);
            il.Emit(OpCodes.Call, body);
            LocalBuilder? result = function.ReturnType.IsVoid ? null : il.DeclareLocal(ToSystemType(function.ReturnType));
            if (result is not null)
                il.Emit(OpCodes.Stloc, result);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, structCopy);
            il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.WriteBackStruct)).MakeGenericMethod(receiverLayout.ValueType));
            if (result is not null)
            {
                il.Emit(OpCodes.Ldloc, result);
                EmitConversion(il, function.ReturnType, function.ReturnType.Widen());
            }
            il.Emit(OpCodes.Ret);
            return wrapper;
        }

        EmitWrapperArguments(il, parameters, uniformParameters.Length, firstArgument: 0);
        il.Emit(OpCodes.Call, body);
        EmitConversion(il, function.ReturnType, function.ReturnType.Widen());
        il.Emit(OpCodes.Ret);
        return wrapper;
    }

    private static void EmitWrapperArguments(ILGenerator il, IlValueType[] parameters, int count, int firstArgument)
    {
        for (int index = firstArgument; index < count; index++)
        {
            il.Emit(OpCodes.Ldarg, index);
            if (index < parameters.Length)
                EmitConversion(il, parameters[index].Widen(), parameters[index]);
        }
    }

    /// <summary>Calls the parameter contract on the dynamic value on top of the stack; consumes it.</summary>
    private static void EmitParameterContractCall(
        ILGenerator il,
        FletParameterInfo parameter,
        string runtimeTypeName,
        FieldBuilder contextField)
    {
        il.Emit(OpCodes.Ldstr, runtimeTypeName);
        il.Emit(OpCodes.Ldstr, parameter.Name);
        il.Emit(OpCodes.Ldstr, parameter.TypeName ?? runtimeTypeName);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.EnsureParameterType)));
    }

    /// <summary>Calls the return contract on the dynamic value on top of the stack; consumes it.</summary>
    private static void EmitReturnContractCall(ILGenerator il, TypedFunction function, FieldBuilder contextField)
    {
        FletFunction source = function.Function;
        string runtimeTypeName = source.RuntimeReturnTypeName ?? source.ReturnTypeName!;
        il.Emit(OpCodes.Ldstr, runtimeTypeName);
        il.Emit(OpCodes.Ldstr, source.Name);
        il.Emit(OpCodes.Ldstr, source.ReturnTypeName ?? runtimeTypeName);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.EnsureReturnType)));
        il.Emit(OpCodes.Pop);
    }

    /// <summary>Converts a returned value to the function's return type, repeating the return contract.</summary>
    private void EmitReturnConversion(
        ILGenerator il,
        TypedFunction function,
        IlValueType source,
        FieldBuilder contextField)
    {
        if (function.ReturnType.IsNominal)
        {
            EmitCheckedToNominal(il, source, function.ReturnType,
                generator => EmitReturnContractCall(generator, function, contextField));
            return;
        }
        EmitConversion(il, source, function.ReturnType, ReturnNarrowing(function));
    }

    /// <summary>
    /// Whether a direct call passes a dynamic value to a nominal parameter. The callee's body cannot check what
    /// it receives as a struct, so the caller checks the contract instead.
    /// </summary>
    private static bool RequiresCheckedArguments(TypedFunction callee, FlowState state, int argumentStart)
    {
        for (int index = 0; index < callee.ParameterTypes.Length; index++)
        {
            IlValueType target = callee.ParameterTypes[index];
            IlValueType source = state.Stack[argumentStart + index];
            if (target.IsNominal && !(source.IsNominal && (ReferenceEquals(source.Nominal, target.Nominal) ||
                                                           TypedBytecodeLowerer.IsClassUpcast(source, target))))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A direct call whose arguments must meet contracts on the caller's side: every argument is parked, then
    /// every contract is checked in declaration order — the dynamic ones the callee would check too — exactly
    /// as the virtual machine checks them when it enters the call, and only then is the callee called.
    /// </summary>
    private void EmitCheckedFletCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        TypedFunction callee,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder contextField)
    {
        int argumentCount = callee.ParameterTypes.Length;
        int argumentStart = state.Stack.Count - argumentCount;
        LocalBuilder[] parked = new LocalBuilder[argumentCount];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            parked[index] = il.DeclareLocal(ToSystemType(state.Stack[argumentStart + index]));
            il.Emit(OpCodes.Stloc, parked[index]);
        }

        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        for (int index = 0; index < argumentCount; index++)
        {
            IlValueType source = state.Stack[argumentStart + index];
            IlValueType target = callee.ParameterTypes[index];
            FletParameterInfo? parameter = index < callee.Function.Parameters.Count
                ? callee.Function.Parameters[index]
                : null;
            string? runtimeTypeName = parameter is null ? null : parameter.RuntimeTypeName ?? parameter.TypeName;
            if (target.IsNominalReference && source.IsNominal && ReferenceEquals(source.Nominal, target.Nominal))
            {
                arguments[index] = parked[index];
                continue;
            }
            il.Emit(OpCodes.Ldloc, parked[index]);
            if (target.IsNominal)
            {
                EmitCheckedToNominal(il, source, target,
                    generator => EmitParameterContractCall(generator, parameter!, runtimeTypeName!, contextField));
            }
            else
            {
                EmitConversion(il, source, target);
                if (target.IsDynamic && runtimeTypeName is not null && RequiresRuntimeContract(runtimeTypeName))
                {
                    il.Emit(OpCodes.Dup);
                    EmitParameterContractCall(il, parameter!, runtimeTypeName, contextField);
                }
            }
            arguments[index] = il.DeclareLocal(ToSystemType(target));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }

        for (int index = 0; index < argumentCount; index++)
        {
            bool byAddress = callee.ParameterTypes[index].IsNominalReference &&
                state.Stack[argumentStart + index].IsNominal;
            il.Emit(byAddress ? OpCodes.Ldloca : OpCodes.Ldloc, arguments[index]);
        }
        il.Emit(OpCodes.Call, methods[instruction.Operand]);
        if (callee.ReturnType.IsVoid)
            il.Emit(OpCodes.Ldnull);
    }
}
