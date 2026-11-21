using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// Objects of generated classes: fields read and written as .NET fields, and methods called directly — or
/// through a chain of type tests when several classes implement the method — instead of through the reflection
/// the runtime helper uses. A receiver whose class has no generated type, or that is not an object at all, still
/// goes to that helper, which raises the virtual machine's errors.
/// </summary>
internal sealed partial class DynamicMethodEmitter
{
    /// <summary>The most implementations a call site tests before it hands the call to the runtime helper.</summary>
    private const int MaximumDispatchTargets = 8;

    private bool TryEmitTypedFieldRead(ILGenerator il, Instruction instruction, FlowState state, IlValueType result)
    {
        if (!TryGetFieldTarget(instruction, out IlClassLayout? staticLayout))
            return false;
        int slot = instruction.Operand;
        FieldBuilder field = staticLayout!.Fields[slot];
        IlValueType storage = staticLayout.FieldTypes[slot];
        IlValueType receiver = state.Stack[^1];
        if (receiver.Nominal is IlClassLayout layout && layout.DerivesFrom(staticLayout))
        {
            il.Emit(OpCodes.Ldfld, field);
            EmitConversion(il, storage, result);
            return true;
        }
        if (!receiver.IsDynamic)
            return false;

        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder read = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloca, value);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Isinst, staticLayout.Type);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brfalse, slow);
        il.Emit(OpCodes.Ldfld, field);
        EmitConversion(il, storage, result);
        il.Emit(OpCodes.Stloc, read);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetObjectField)));
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, read);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, read);
        return true;
    }

    /// <summary>
    /// A field store on an object of a generated class: the value meets the field's contract — only checked when
    /// its IL type does not already prove it — and is written to the .NET field. A constant field keeps the
    /// helper, which refuses it with FLET2402.
    /// </summary>
    private bool TryEmitTypedFieldStore(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        if (!TryGetFieldTarget(instruction, out IlClassLayout? staticLayout))
            return false;
        int slot = instruction.Operand;
        if (staticLayout!.Definition.Fields[slot].IsConst)
            return false;
        IlValueType receiver = state.Stack[^2];
        IlValueType value = state.Stack[^1];
        bool nominalReceiver = receiver.Nominal is IlClassLayout layout && layout.DerivesFrom(staticLayout);
        if (!nominalReceiver && !receiver.IsDynamic)
            return false;

        FieldBuilder field = staticLayout.Fields[slot];
        IlValueType storage = staticLayout.FieldTypes[slot];
        LocalBuilder parkedValue = il.DeclareLocal(ToSystemType(value));
        LocalBuilder parkedReceiver = il.DeclareLocal(ToSystemType(receiver));
        LocalBuilder stored = il.DeclareLocal(ToSystemType(result));
        il.Emit(OpCodes.Stloc, parkedValue);
        il.Emit(OpCodes.Stloc, parkedReceiver);
        Label done = il.DefineLabel();
        Label slow = il.DefineLabel();

        LocalBuilder target = parkedReceiver;
        if (!nominalReceiver)
        {
            target = il.DeclareLocal(staticLayout.Type);
            il.Emit(OpCodes.Ldloca, parkedReceiver);
            il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
            il.Emit(OpCodes.Isinst, staticLayout.Type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Stloc, target);
            il.Emit(OpCodes.Brfalse, slow);
        }

        LocalBuilder converted = il.DeclareLocal(ToSystemType(storage));
        il.Emit(OpCodes.Ldloc, parkedValue);
        EmitObjectFieldValue(il, value, staticLayout, slot, contextField);
        il.Emit(OpCodes.Stloc, converted);
        il.Emit(OpCodes.Ldloc, target);
        il.Emit(OpCodes.Ldloc, converted);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ldloc, converted);
        EmitConversion(il, storage, result);
        il.Emit(OpCodes.Stloc, stored);

        if (!nominalReceiver)
        {
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(slow);
            il.Emit(OpCodes.Ldloc, parkedReceiver);
            il.Emit(OpCodes.Ldloc, parkedValue);
            EmitConversion(il, value, value.Widen());
            EmitConversion(il, value.Widen(), IlValueType.Dynamic);
            il.Emit(OpCodes.Ldc_I4, instruction.Operand);
            il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
            il.Emit(instruction.OpCode == Froglet.Bytecode.OpCode.InitializeObjectField ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.SetObjectField)));
            EmitConversion(il, IlValueType.Dynamic, result);
            il.Emit(OpCodes.Stloc, stored);
        }
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, stored);
        return true;
    }

    /// <summary>The generated class whose field slot an object-field opcode names, when it has one.</summary>
    private bool TryGetFieldTarget(Instruction instruction, out IlClassLayout? staticLayout)
    {
        staticLayout = types?.GetClass(instruction.Operand2);
        return staticLayout is not null && (uint)instruction.Operand < (uint)staticLayout.Fields.Length;
    }

    /// <summary>
    /// Converts the value on top of the stack to a field's storage type. A value whose IL type is the storage
    /// type passes as it is; any other is checked against the field's contract, with FLET2403, first.
    /// </summary>
    private static void EmitObjectFieldValue(
        ILGenerator il,
        IlValueType source,
        IlClassLayout layout,
        int slot,
        FieldBuilder contextField)
    {
        IlValueType storage = layout.FieldTypes[slot];
        if (source == storage && !source.IsDynamic && !source.IsString)
            return;
        Label done = il.DefineLabel();
        if (source == storage && source.IsString)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brtrue, done);
        }
        EmitConversion(il, source, source.Widen());
        EmitConversion(il, source.Widen(), IlValueType.Dynamic);
        il.Emit(OpCodes.Ldsfld, layout.DefinitionField);
        il.Emit(OpCodes.Ldc_I4, slot);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.CheckObjectField)));
        EmitConversion(il, IlValueType.Dynamic, storage);
        il.MarkLabel(done);
    }

    /// <summary>A store through a reference into a typed field, with a value its IL type does not prove.</summary>
    private static void EmitCheckedFieldReferenceStore(
        ILGenerator il,
        bool preserveValue,
        IlFieldOrigin origin,
        IlValueType valueType,
        FieldBuilder contextField)
    {
        IlValueType storage = origin.Layout.FieldTypes[origin.Slot];
        EmitObjectFieldValue(il, valueType, origin.Layout, origin.Slot, contextField);
        LocalBuilder value = il.DeclareLocal(ToSystemType(storage));
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Stobj, ToSystemType(storage));
        if (preserveValue)
            il.Emit(OpCodes.Ldloc, value);
    }

    /// <summary>
    /// A method call resolved against the generated classes. Every concrete class the receiver's static type
    /// admits is asked for the method; each distinct implementation becomes one type test and a direct call of
    /// its typed body, the most derived class first, and anything else — an object of a class without a
    /// generated type, a value that is not an object — goes to the runtime helper.
    /// </summary>
    private bool TryEmitTypedMethodCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder contextField)
    {
        if (types is null)
            return false;
        int argumentCount = instruction.Operand2;
        IlValueType receiver = state.Stack[state.Stack.Count - argumentCount - 1];
        string? staticName = receiver.DynamicTypeName;
        if (staticName is null || staticName == FletTypeFacts.Any || (!receiver.IsNominal && !receiver.IsDynamic))
            return false;
        string methodName = module.Constants[instruction.Operand].AsString();

        List<(IlClassLayout Layout, int FunctionId)> targets = [];
        foreach (FletClass candidate in module.Classes)
        {
            if (candidate.IsInterface || candidate.IsAbstract || !candidate.IsAssignableTo(staticName))
                continue;
            FletMethod? method = candidate.FindMethod(methodName);
            if (method is null || method.FunctionId < 0 || method.ParameterCount != argumentCount ||
                !functions.TryGetValue(method.FunctionId, out TypedFunction? callee) ||
                callee.Function.Captures.Count != 0 ||
                callee.ParameterTypes.Length != argumentCount + 1 ||
                callee.ParameterTypes[0].Nominal is not IlClassLayout declaring ||
                types.GetClass(candidate.Id) is not { } candidateLayout ||
                !candidateLayout.DerivesFrom(declaring))
            {
                continue;
            }
            if (!targets.Any(target => target.FunctionId == method.FunctionId))
                targets.Add((declaring, method.FunctionId));
        }
        if (targets.Count == 0 || targets.Count > MaximumDispatchTargets)
            return false;
        // A class overriding a method its base implements is tested before that base.
        targets.Sort((left, right) => Depth(right.Layout).CompareTo(Depth(left.Layout)));

        int argumentStart = state.Stack.Count - argumentCount;
        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            arguments[index] = il.DeclareLocal(ToSystemType(state.Stack[argumentStart + index]));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        LocalBuilder parkedReceiver = il.DeclareLocal(ToSystemType(receiver));
        il.Emit(OpCodes.Stloc, parkedReceiver);
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label done = il.DefineLabel();

        // A receiver statically of one class that nothing below it overrides needs no test at all.
        if (receiver.Nominal is IlClassLayout exact &&
            targets.Count(target => exact.DerivesFrom(target.Layout) || target.Layout.DerivesFrom(exact)) == 1 &&
            targets.First(target => exact.DerivesFrom(target.Layout) || target.Layout.DerivesFrom(exact)) is var only &&
            exact.DerivesFrom(only.Layout))
        {
            il.Emit(OpCodes.Ldloc, parkedReceiver);
            EmitTypedMethodInvocation(il, state, argumentStart, arguments, functions[only.FunctionId],
                methods[only.FunctionId], result, contextField);
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Ldloc, outcome);
            return true;
        }

        LocalBuilder reference = il.DeclareLocal(typeof(object));
        if (receiver.IsNominal)
        {
            il.Emit(OpCodes.Ldloc, parkedReceiver);
        }
        else
        {
            il.Emit(OpCodes.Ldloca, parkedReceiver);
            il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        }
        il.Emit(OpCodes.Stloc, reference);
        foreach ((IlClassLayout layout, int functionId) in targets)
        {
            Label next = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, layout.Type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse, next);
            EmitTypedMethodInvocation(il, state, argumentStart, arguments, functions[functionId],
                methods[functionId], result, contextField);
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(next);
            il.Emit(OpCodes.Pop);
        }

        il.Emit(OpCodes.Ldloc, parkedReceiver);
        EmitConversion(il, receiver, receiver.Widen());
        il.Emit(OpCodes.Ldstr, methodName);
        il.Emit(OpCodes.Ldc_I4, argumentCount);
        il.Emit(OpCodes.Newarr, typeof(FletValue));
        for (int index = 0; index < argumentCount; index++)
        {
            IlValueType type = state.Stack[argumentStart + index];
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, arguments[index]);
            EmitConversion(il, type, type.Widen());
            EmitConversion(il, type.Widen(), IlValueType.Dynamic);
            il.Emit(OpCodes.Stelem, typeof(FletValue));
        }
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallObjectMethod)));
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// Calls a method's typed body with the typed receiver on the stack: the arguments meet the parameter
    /// contracts in declaration order, as the virtual machine checks them on entry, and the result is brought
    /// to the type the call site expects.
    /// </summary>
    private void EmitTypedMethodInvocation(
        ILGenerator il,
        FlowState state,
        int argumentStart,
        LocalBuilder[] arguments,
        TypedFunction callee,
        MethodBuilder body,
        IlValueType result,
        FieldBuilder contextField)
    {
        LocalBuilder receiver = il.DeclareLocal(ToSystemType(callee.ParameterTypes[0]));
        il.Emit(OpCodes.Stloc, receiver);
        LocalBuilder[] converted = new LocalBuilder[arguments.Length];
        for (int index = 0; index < arguments.Length; index++)
        {
            IlValueType source = state.Stack[argumentStart + index];
            IlValueType target = callee.ParameterTypes[index + 1];
            FletParameterInfo? parameter = index + 1 < callee.Function.Parameters.Count
                ? callee.Function.Parameters[index + 1]
                : null;
            string? runtimeTypeName = parameter is null ? null : parameter.RuntimeTypeName ?? parameter.TypeName;
            il.Emit(OpCodes.Ldloc, arguments[index]);
            if (target.IsNominal)
            {
                EmitCheckedToNominal(il, source, target,
                    generator => EmitParameterContractCall(generator, parameter!, runtimeTypeName!, contextField));
            }
            else
            {
                EmitConversion(il, source, target, parameter is null
                    ? Narrowing.TypeContract
                    : Narrowing.Parameter(parameter.Name, parameter.TypeName ?? target.DisplayName));
                if (target.IsDynamic && runtimeTypeName is not null && RequiresRuntimeContract(runtimeTypeName))
                {
                    il.Emit(OpCodes.Dup);
                    EmitParameterContractCall(il, parameter!, runtimeTypeName, contextField);
                }
            }
            converted[index] = il.DeclareLocal(ToSystemType(target));
            il.Emit(OpCodes.Stloc, converted[index]);
        }
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder argument in converted)
            il.Emit(OpCodes.Ldloc, argument);
        il.Emit(OpCodes.Call, body);
        if (callee.ReturnType.IsVoid)
        {
            il.Emit(OpCodes.Ldnull);
            EmitConversion(il, IlValueType.Null, result);
            return;
        }
        IlValueType returned = callee.ReturnType;
        if (returned != result && returned.IsNominal)
        {
            EmitConversion(il, returned, returned.Widen());
            returned = returned.Widen();
        }
        EmitConversion(il, returned, result);
    }

    private static int Depth(IlClassLayout layout)
    {
        int depth = 0;
        for (IlClassLayout? current = layout.Base; current is not null; current = current.Base)
            depth++;
        return depth;
    }
}
