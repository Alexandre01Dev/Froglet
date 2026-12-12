using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Hosting;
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
    /// <summary>
    /// The most implementations a call site tests one after the other; past this, a call site on classes only
    /// jumps through a table indexed by the receiver's class id (<see cref="EmitClassIdDispatch"/>).
    /// </summary>
    private const int MaximumDispatchTargets = 8;

    /// <summary>The most implementations a class-id table dispatches to before the call goes to the runtime helper.</summary>
    private const int MaximumTableDispatchTargets = 512;

    private bool TryEmitTypedFieldRead(ILGenerator il, Instruction instruction, FlowState state, IlValueType result)
    {
        if (TryEmitStructFieldRead(il, instruction, state, result))
            return true;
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

        EmitGuardedFieldRead(il, instruction, result, staticLayout.Type, () =>
        {
            il.Emit(OpCodes.Ldfld, field);
            EmitConversion(il, storage, result);
        });
        return true;
    }

    /// <summary>
    /// A field read on a dynamic value: when the value holds an object of <paramref name="type"/>,
    /// <paramref name="readField"/> reads the field from it (on the stack) as <paramref name="result"/>; anything
    /// else goes to the runtime helper, which raises the virtual machine's errors.
    /// </summary>
    private void EmitGuardedFieldRead(
        ILGenerator il,
        Instruction instruction,
        IlValueType result,
        Type type,
        Action readField)
    {
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder read = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloca, value);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Isinst, type);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brfalse, slow);
        readField();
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
        if (TryEmitStructFieldStore(il, instruction, state, result, contextField))
            return true;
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
        EmitObjectFieldValue(il, value, storage, staticLayout.DefinitionField, slot, contextField);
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
        IlValueType storage,
        FieldBuilder definitionField,
        int slot,
        FieldBuilder contextField)
    {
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
        il.Emit(OpCodes.Ldsfld, definitionField);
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
        IlValueType storage = origin.Storage;
        EmitObjectFieldValue(il, valueType, storage, origin.DefinitionField, origin.Slot, contextField);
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
        if (staticName is null || staticName == FletTypeFacts.Any ||
            (!receiver.IsNominal && !receiver.IsDynamic && !receiver.IsNominalReference))
        {
            return false;
        }
        string methodName = module.Constants[instruction.Operand].AsString();

        List<(IlClassLayout Layout, int FunctionId)> targets = [];
        List<(IlStructLayout Layout, int FunctionId)> structTargets = [];
        // The implementation each concrete class runs, as the virtual machine finds it on the receiver's class:
        // the table a class-id dispatch jumps through.
        Dictionary<int, int> functionByClassId = [];
        foreach (FletClass candidate in module.Classes)
        {
            if (candidate.IsInterface || candidate.IsAbstract || !candidate.IsAssignableTo(staticName))
                continue;
            FletMethod? method = candidate.FindMethod(methodName);
            if (method is null || method.FunctionId < 0 || method.ParameterCount != argumentCount ||
                !functions.TryGetValue(method.FunctionId, out TypedFunction? callee) ||
                callee.Function.Captures.Count != 0 ||
                callee.ParameterTypes.Length != argumentCount + 1)
            {
                continue;
            }
            if (types.GetStruct(candidate.Id) is { } structLayout)
            {
                if (callee.ParameterTypes[0].IsNominalReference &&
                    ReferenceEquals(callee.ParameterTypes[0].Nominal, structLayout))
                {
                    structTargets.Add((structLayout, method.FunctionId));
                }
                continue;
            }
            if (callee.ParameterTypes[0].Nominal is not IlClassLayout declaring ||
                types.GetClass(candidate.Id) is not { } candidateLayout ||
                !candidateLayout.DerivesFrom(declaring))
            {
                continue;
            }
            if (!targets.Any(target => target.FunctionId == method.FunctionId))
                targets.Add((declaring, method.FunctionId));
            functionByClassId[candidate.Id] = method.FunctionId;
        }

        // A value struct, or its address, has exactly one implementation: structs have no subclasses.
        if ((receiver.IsNominal || receiver.IsNominalReference) && receiver.Nominal is IlStructLayout ownStruct)
        {
            if (structTargets.FirstOrDefault(target => ReferenceEquals(target.Layout, ownStruct)) is not
                { Layout: not null } own)
            {
                return false;
            }
            int start = state.Stack.Count - argumentCount;
            LocalBuilder[] parkedArguments = new LocalBuilder[argumentCount];
            for (int index = argumentCount - 1; index >= 0; index--)
            {
                parkedArguments[index] = il.DeclareLocal(ToSystemType(state.Stack[start + index]));
                il.Emit(OpCodes.Stloc, parkedArguments[index]);
            }
            EmitStructReceiverAddress(il, receiver);
            EmitTypedMethodInvocation(il, state, start, parkedArguments, functions[own.FunctionId],
                methods[own.FunctionId], result, contextField);
            return true;
        }
        if (!receiver.IsDynamic && !receiver.IsNominal)
            return false;
        bool tableDispatch = targets.Count + structTargets.Count > MaximumDispatchTargets;
        if (targets.Count + structTargets.Count == 0 ||
            (tableDispatch && (structTargets.Count != 0 || targets.Count > MaximumTableDispatchTargets)))
        {
            return false;
        }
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
        Label fallback = il.DefineLabel();
        if (tableDispatch)
        {
            EmitClassIdDispatch(il, state, argumentStart, arguments, targets, functionByClassId, reference, outcome,
                done, fallback, result, functions, methods, contextField);
            targets = [];
        }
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
        // A boxed struct is the object the virtual machine would mutate: the method gets the address of the
        // struct inside the box.
        foreach ((IlStructLayout layout, int functionId) in structTargets)
        {
            Label next = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, layout.BoxType);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse, next);
            il.Emit(OpCodes.Ldflda, layout.BoxValueField);
            EmitTypedMethodInvocation(il, state, argumentStart, arguments, functions[functionId],
                methods[functionId], result, contextField);
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(next);
            il.Emit(OpCodes.Pop);
        }

        il.MarkLabel(fallback);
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
    /// A call site with more implementations than a chain of type tests should try (a method every syntax node
    /// overrides): the receiver's class id indexes a jump table, each entry the implementation that class runs,
    /// called directly once a type test confirms the object is of the generated class. A class the table does not
    /// list, an object without a generated type or a value that is not an object jumps to
    /// <paramref name="fallback"/>, the runtime helper.
    /// </summary>
    private void EmitClassIdDispatch(
        ILGenerator il,
        FlowState state,
        int argumentStart,
        LocalBuilder[] arguments,
        List<(IlClassLayout Layout, int FunctionId)> targets,
        Dictionary<int, int> functionByClassId,
        LocalBuilder reference,
        LocalBuilder outcome,
        Label done,
        Label fallback,
        IlValueType result,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder contextField)
    {
        Dictionary<int, Label> bodies = targets.ToDictionary(target => target.FunctionId, _ => il.DefineLabel());
        Label[] table = new Label[functionByClassId.Keys.Max() + 1];
        for (int classId = 0; classId < table.Length; classId++)
        {
            table[classId] = functionByClassId.TryGetValue(classId, out int functionId) ? bodies[functionId] : fallback;
        }
        il.Emit(OpCodes.Ldloc, reference);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.ObjectClassId)));
        il.Emit(OpCodes.Switch, table);
        il.Emit(OpCodes.Br, fallback);
        foreach ((IlClassLayout layout, int functionId) in targets)
        {
            Label mismatch = il.DefineLabel();
            il.MarkLabel(bodies[functionId]);
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, layout.Type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse, mismatch);
            EmitTypedMethodInvocation(il, state, argumentStart, arguments, functions[functionId],
                methods[functionId], result, contextField);
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(mismatch);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Br, fallback);
        }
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
        // The receiver stays on the evaluation stack under the arguments: parking a struct's address in a local
        // would make the JIT treat the struct as address-exposed and keep it out of registers.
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
        }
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

    /// <summary>
    /// A field read on a value struct, a struct's address, or a dynamic value that may box one. The box is
    /// read through the address of the struct it holds.
    /// </summary>
    private bool TryEmitStructFieldRead(ILGenerator il, Instruction instruction, FlowState state, IlValueType result)
    {
        if (types?.GetStruct(instruction.Operand2) is not { } layout ||
            (uint)instruction.Operand >= (uint)layout.Fields.Length)
        {
            return false;
        }
        int slot = instruction.Operand;
        IlValueType receiver = state.Stack[^1];
        if ((receiver.IsNominal || receiver.IsNominalReference) && ReferenceEquals(receiver.Nominal, layout))
        {
            il.Emit(OpCodes.Ldfld, layout.Fields[slot]);
            EmitConversion(il, layout.FieldTypes[slot], result);
            return true;
        }
        if (!receiver.IsDynamic)
            return false;

        EmitGuardedFieldRead(il, instruction, result, layout.BoxType, () =>
        {
            il.Emit(OpCodes.Ldflda, layout.BoxValueField);
            il.Emit(OpCodes.Ldfld, layout.Fields[slot]);
            EmitConversion(il, layout.FieldTypes[slot], result);
        });
        return true;
    }

    /// <summary>A field store on a value struct's storage: its address, or a temporary for a fresh value.</summary>
    private bool TryEmitStructFieldStore(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        if (types?.GetStruct(instruction.Operand2) is not { } layout ||
            (uint)instruction.Operand >= (uint)layout.Fields.Length ||
            layout.Definition.Fields[instruction.Operand].IsConst)
        {
            return false;
        }
        int slot = instruction.Operand;
        IlValueType receiver = state.Stack[^2];
        IlValueType value = state.Stack[^1];
        if (!(receiver.IsNominal || receiver.IsNominalReference) || !ReferenceEquals(receiver.Nominal, layout))
            return false;

        IlValueType storage = layout.FieldTypes[slot];
        LocalBuilder parkedValue = il.DeclareLocal(ToSystemType(value));
        il.Emit(OpCodes.Stloc, parkedValue);
        // The address stays on the stack, never in a local, so the struct can live in registers.
        EmitStructReceiverAddress(il, receiver);
        il.Emit(OpCodes.Ldloc, parkedValue);
        EmitObjectFieldValue(il, value, storage, layout.DefinitionField, slot, contextField);
        LocalBuilder converted = il.DeclareLocal(ToSystemType(storage));
        il.Emit(OpCodes.Stloc, converted);
        il.Emit(OpCodes.Ldloc, converted);
        il.Emit(OpCodes.Stfld, layout.Fields[slot]);
        il.Emit(OpCodes.Ldloc, converted);
        EmitConversion(il, storage, result);
        return true;
    }

    /// <summary>
    /// <c>.length</c> answered inline for a list, a map or a string, when the host's member for each is the
    /// standard library's. The receiver is already dynamic; any other receiver takes the native call.
    /// </summary>
    private bool TryEmitIntrinsicProperty(
        ILGenerator il,
        Instruction instruction,
        IlValueType result,
        FieldBuilder contextField)
    {
        if (module.Constants[instruction.Operand].AsString() != "length" ||
            !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.List, "length", "ListLength") ||
            !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.Map, "length", "MapLength") ||
            !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.String, "length", "StringLength"))
        {
            return false;
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        LocalBuilder length = il.DeclareLocal(typeof(long));
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.TryLength)));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, length);
        il.Emit(OpCodes.Ldc_I4_M1);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Beq, slow);
        il.Emit(OpCodes.Ldloc, length);
        EmitConversion(il, IntType(), result);
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitNativeProperty(il, instruction, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// <c>error.code</c> and <c>error.message</c> of an Error value, read where they lie when the host's members are
    /// the standard library's; any other receiver (an object of a class extending Error) goes through the host.
    /// </summary>
    private bool TryEmitErrorProperty(
        ILGenerator il,
        Instruction instruction,
        IlValueType result,
        FieldBuilder contextField)
    {
        string name = module.Constants[instruction.Operand].AsString();
        string? helper = name switch
        {
            "code" => nameof(IlStandardOperations.ErrorCode),
            "message" => nameof(IlStandardOperations.ErrorMessage),
            _ => null
        };
        if (helper is null || !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.Error, name, helper))
            return false;
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        LocalBuilder text = il.DeclareLocal(typeof(string));
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Call, StandardOperation(helper));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, text);
        il.Emit(OpCodes.Brfalse, slow);
        il.Emit(OpCodes.Ldloc, text);
        EmitConversion(il, IlValueType.String, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitNativeProperty(il, instruction, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// <c>list.add(value)</c> and <c>map.containsKey(key)</c> answered inline when the host's member is the
    /// standard library's; any other receiver takes the native call with the same operands.
    /// </summary>
    private bool TryEmitIntrinsicMethod(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        string name = module.Constants[instruction.Operand].AsString();
        if (TryEmitStringMember(il, instruction, state, result, contextField))
            return true;
        if (TryEmitCollectionMethod(il, instruction, state, result, contextField))
            return true;
        if (instruction.Operand2 != 1 || state.Stack.Count < 2)
            return false;
        IlValueType argumentType = state.Stack[^1];
        IlValueType receiverType = state.Stack[^2];
        // The receiver's static type picks the member: a Set has an `add` of its own, returning Bool.
        string? staticName = receiverType.DynamicTypeName;
        bool add = name == "add" && result.IsNull && IsCollectionType(staticName, FletTypeFacts.List) &&
            IlCollectionOperations.IsStandardMember(host, FletTypeFacts.List, "add", "ListAdd");
        bool containsKey = name == "containsKey" && result.IsBoolean && IsCollectionType(staticName, FletTypeFacts.Map) &&
            IlCollectionOperations.IsStandardMember(host, FletTypeFacts.Map, "containsKey", "MapContainsKey");
        if (!add && !containsKey)
            return false;
        if (argumentType.IsReference || receiverType.IsReference)
            return false;

        LocalBuilder argument = il.DeclareLocal(ToSystemType(argumentType));
        LocalBuilder receiver = il.DeclareLocal(ToSystemType(receiverType));
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, argument);
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitConversion(il, receiverType, IlValueType.Dynamic);
        il.Emit(OpCodes.Ldloc, argument);
        bool int64 = add && IsInt64(argumentType);
        if (!int64)
            EmitConversion(il, argumentType, IlValueType.Dynamic);
        if (add)
        {
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(int64
                ? nameof(IlCollectionOperations.TryListAddInt64)
                : nameof(IlCollectionOperations.TryListAdd)));
            il.Emit(OpCodes.Brfalse, slow);
            il.Emit(OpCodes.Ldnull);
            EmitConversion(il, IlValueType.Null, result);
        }
        else
        {
            LocalBuilder answer = il.DeclareLocal(typeof(int));
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.TryContainsKey)));
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Stloc, answer);
            il.Emit(OpCodes.Ldc_I4_M1);
            il.Emit(OpCodes.Beq, slow);
            il.Emit(OpCodes.Ldloc, answer);
            EmitConversion(il, IlValueType.Boolean, result);
        }
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldloc, argument);
        EmitNativeMethod(il, instruction, state, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    private static bool IsCollectionType(string? typeName, string collection) =>
        typeName is not null &&
        (typeName == collection || typeName.StartsWith(collection + "<", StringComparison.Ordinal));

    /// <summary>
    /// Builds an enum value as its variant's generated class — the one shared instance for a variant without a
    /// payload. Each payload meets its contract in order, checked only when its IL type does not prove it. The
    /// object is left as it is when the lowering holds the value as its enum object, wrapped otherwise.
    /// </summary>
    private bool TryEmitTypedMakeEnum(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField,
        bool asEnumObject)
    {
        if (types?.GetEnum(instruction.Operand) is not { } layout ||
            (uint)instruction.Operand2 >= (uint)layout.Variants.Length)
        {
            return false;
        }
        IlEnumVariantLayout variant = layout.Variants[instruction.Operand2];
        if (variant.PayloadFields.Length == 1 && IsProvenPayloadContract(variant, 0) &&
            layout.FindSpecialization(variant.Index, state.Stack[^1]) is { } specialized)
        {
            variant = specialized;
        }
        if (variant.SingletonField is not null)
        {
            il.Emit(OpCodes.Ldsfld, variant.SingletonField);
            if (!asEnumObject)
                il.Emit(OpCodes.Call, FromEnumValueMethod);
            return true;
        }

        int count = variant.PayloadFields.Length;
        int start = state.Stack.Count - count;
        LocalBuilder[] parked = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            parked[index] = il.DeclareLocal(ToSystemType(state.Stack[start + index]));
            il.Emit(OpCodes.Stloc, parked[index]);
        }
        for (int index = 0; index < count; index++)
        {
            IlValueType source = state.Stack[start + index];
            IlValueType target = variant.PayloadTypes[index];
            il.Emit(OpCodes.Ldloc, parked[index]);
            string contract = variant.Definition.RuntimePayloadTypes?[index] ?? variant.Definition.PayloadTypes[index];
            bool proven = (source == target && !source.IsString && !source.IsDynamic) ||
                IsProvenPayloadContract(variant, index);
            if (!proven)
            {
                EmitConversion(il, source, source.Widen());
                EmitConversion(il, source.Widen(), IlValueType.Dynamic);
                Label accepted = il.DefineLabel();
                if (TryEmitInlineContract(il, contract))
                    il.Emit(OpCodes.Brtrue, accepted);
                il.Emit(OpCodes.Ldsfld, EnumDefinitionField(layout));
                il.Emit(OpCodes.Ldc_I4, variant.Index);
                il.Emit(OpCodes.Ldc_I4, index);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.CheckEnumPayload)));
                il.MarkLabel(accepted);
                source = IlValueType.Dynamic;
            }
            EmitConversion(il, source, target);
        }
        il.Emit(OpCodes.Newobj, variant.Constructor);
        if (!asEnumObject)
            il.Emit(OpCodes.Call, FromEnumValueMethod);
        return true;
    }

    /// <summary>Whether a payload's contract accepts every value, null included: <c>Any?</c>, as Ok and Err have.</summary>
    private bool IsProvenPayloadContract(IlEnumVariantLayout variant, int index) =>
        module.GetRuntimeTypeCheck(variant.Definition.RuntimePayloadTypes?[index] ?? variant.Definition.PayloadTypes[index])
            is { Shape: FletRuntimeTypeCheck.Kind.Any, Nullable: true };

    private static readonly System.Reflection.MethodInfo FromEnumValueMethod =
        typeof(FletValue).GetMethod(nameof(FletValue.FromEnumValue),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

    private readonly Dictionary<IlEnumLayout, FieldBuilder> _enumDefinitionFields = [];

    /// <summary>A static field of the module holding an enum's definition, for the payload contract's message.</summary>
    private FieldBuilder EnumDefinitionField(IlEnumLayout layout)
    {
        if (!_enumDefinitionFields.TryGetValue(layout, out FieldBuilder? field))
        {
            field = _moduleTypeBuilder!.DefineField(
                $"EnumDefinition_{layout.Definition.Id}",
                typeof(FletEnumDefinition),
                System.Reflection.FieldAttributes.Private | System.Reflection.FieldAttributes.Static);
            _enumDefinitionFields.Add(layout, field);
        }
        return field;
    }

    /// <summary>
    /// <c>IsEnumVariant</c> as type tests: a value of the variant's class is the variant, a value of another
    /// variant of the same enum is not, and anything else asks the general helper, which compares names.
    /// </summary>
    private bool TryEmitTypedEnumTest(ILGenerator il, Instruction instruction, FlowState state, FieldBuilder contextField)
    {
        if (types?.GetEnum(instruction.Operand) is not { } layout ||
            (uint)instruction.Operand2 >= (uint)layout.Variants.Length)
        {
            return false;
        }
        Label yes = il.DefineLabel();
        Label no = il.DefineLabel();
        Label done = il.DefineLabel();
        LocalBuilder reference = EmitEnumSubjectReference(il, state.Stack[^1], out LocalBuilder? value);
        foreach (IlEnumVariantLayout variant in layout.ClassesOf(instruction.Operand2))
        {
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, variant.Type);
            il.Emit(OpCodes.Brtrue, yes);
        }
        EmitIsEnumLayout(il, reference, layout, instruction.Operand2);
        il.Emit(OpCodes.Brtrue, no);
        EmitEnumSubjectValue(il, reference, value);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.IsEnumVariant)));
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(yes);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(no);
        il.Emit(OpCodes.Ldc_I4_0);
        il.MarkLabel(done);
        return true;
    }

    /// <summary>
    /// <c>GetEnumPayload</c> read from the variant classes that have that payload, the dynamic value on top of
    /// the stack replaced by the payload, boxed; any other value takes the general helper and its error.
    /// </summary>
    private bool TryEmitTypedEnumPayload(ILGenerator il, Instruction instruction, FlowState state)
    {
        if (types is null)
            return false;
        int payload = instruction.Operand;
        List<IlEnumVariantLayout> candidates = [];
        // An enum object of a known enum can only be one of that enum's classes, or a value built elsewhere.
        if (state.Stack[^1].Nominal is IlEnumType { } subjectType && TypedBytecodeLowerer.IsEnumValue(state.Stack[^1]))
        {
            candidates.AddRange(subjectType.Layout.Classes.Where(variant => variant.PayloadFields.Length > payload));
        }
        else
        {
            for (int enumId = 0; enumId < module.Enums.Count; enumId++)
            {
                if (types.GetEnum(enumId) is not { } layout)
                    continue;
                candidates.AddRange(layout.Classes.Where(variant => variant.PayloadFields.Length > payload));
            }
        }
        if (candidates.Count == 0 || candidates.Count > MaximumDispatchTargets)
            return false;

        LocalBuilder outcome = il.DeclareLocal(typeof(FletValue));
        Label done = il.DefineLabel();
        LocalBuilder reference = EmitEnumSubjectReference(il, state.Stack[^1], out LocalBuilder? value);
        foreach (IlEnumVariantLayout variant in candidates)
        {
            Label next = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, variant.Type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse, next);
            il.Emit(OpCodes.Ldfld, variant.PayloadFields[payload]);
            EmitConversion(il, variant.PayloadTypes[payload], IlValueType.Dynamic);
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(next);
            il.Emit(OpCodes.Pop);
        }
        EmitEnumSubjectValue(il, reference, value);
        il.Emit(OpCodes.Ldc_I4, payload);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetEnumPayload)));
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// A payload read the lowering typed as the scalar the next instruction checks it against (a pattern binding):
    /// read straight from a class that holds the payload as that scalar; any other value takes the general read,
    /// then the check of <paramref name="check"/>, which throws the virtual machine's error on a wrong payload.
    /// </summary>
    private void EmitCheckedEnumPayload(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType payloadType,
        Instruction check,
        FieldBuilder contextField)
    {
        int payload = instruction.Operand;
        IlEnumLayout layout = ((IlEnumType)state.Stack[^1].Nominal!).Layout;
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(payloadType));
        Label general = il.DefineLabel();
        Label done = il.DefineLabel();
        LocalBuilder reference = EmitEnumSubjectReference(il, state.Stack[^1], out LocalBuilder? value);
        foreach (IlEnumVariantLayout variant in layout.Classes)
        {
            if (variant.PayloadFields.Length <= payload || variant.PayloadTypes[payload] != payloadType)
                continue;
            Label next = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, variant.Type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse, next);
            il.Emit(OpCodes.Ldfld, variant.PayloadFields[payload]);
            if (payloadType.IsString)
            {
                // A String slot may hold null, which the String contract refuses: the general path says so.
                Label present = il.DefineLabel();
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Brtrue, present);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Br, general);
                il.MarkLabel(present);
            }
            il.Emit(OpCodes.Stloc, outcome);
            il.Emit(OpCodes.Br, done);
            il.MarkLabel(next);
            il.Emit(OpCodes.Pop);
        }
        il.MarkLabel(general);
        EmitEnumSubjectValue(il, reference, value);
        il.Emit(OpCodes.Ldc_I4, payload);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetEnumPayload)));
        FlowState read = state.Clone();
        read.Stack[^1] = IlValueType.Dynamic;
        EmitTypeCheckConversion(il, check, read, contextField);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
    }

    /// <summary>
    /// <c>Result&lt;A, B&gt;</c> with kind-test contracts for A and B, answered inline on the generated Ok and
    /// Err classes; pushes the answer above the value, as <see cref="TryEmitInlineContract"/> does.
    /// </summary>
    private bool TryEmitInlineResultContract(ILGenerator il, string typeName)
    {
        if (!TryGetResultContract(typeName, out ResultContract contract))
            return false;
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder reference = il.DeclareLocal(typeof(object));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloca, value);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Stloc, reference);
        EmitResultAccepts(il, reference, contract);
        return true;
    }

    /// <summary>The generated Result layout, its Ok and Err variants, and the kind tests a Result contract reduces to.</summary>
    private readonly record struct ResultContract(
        IlEnumLayout Layout,
        IlEnumVariantLayout Ok,
        IlEnumVariantLayout Err,
        int OkCode,
        bool OkNullable,
        int ErrCode,
        bool ErrNullable);

    private bool TryGetResultContract(string typeName, out ResultContract contract)
    {
        contract = default;
        if (types is null || typeName.EndsWith('?') ||
            !FletTypeFacts.TryGetResultTypes(typeName, out string successType, out string errorType) ||
            !IlTypedOperations.TryGetContractCode(module.GetRuntimeTypeCheck(successType), out int okCode) ||
            !IlTypedOperations.TryGetContractCode(module.GetRuntimeTypeCheck(errorType), out int errCode))
        {
            return false;
        }
        int resultId = -1;
        for (int index = 0; index < module.Enums.Count; index++)
        {
            if (module.Enums[index].Name == FletTypeFacts.Result)
                resultId = index;
        }
        if (types.GetEnum(resultId) is not { } layout ||
            layout.Variants.FirstOrDefault(variant => variant.Definition.Name == "Ok") is not { PayloadFields.Length: 1 } ok ||
            layout.Variants.FirstOrDefault(variant => variant.Definition.Name == "Err") is not { PayloadFields.Length: 1 } err)
        {
            return false;
        }
        contract = new ResultContract(layout, ok, err, okCode, module.GetRuntimeTypeCheck(successType).Nullable,
            errCode, module.GetRuntimeTypeCheck(errorType).Nullable);
        return true;
    }

    /// <summary>
    /// Pushes whether the object in <paramref name="reference"/> is a generated Ok or Err meeting the contract. A
    /// payload held as a scalar other than a String is answered at compile time, its kind being fixed.
    /// </summary>
    private static void EmitResultAccepts(ILGenerator il, LocalBuilder reference, ResultContract contract)
    {
        Label done = il.DefineLabel();
        foreach (IlEnumVariantLayout variant in contract.Layout.ClassesOf(contract.Ok.Index))
            EmitResultClassAccepts(il, reference, variant, contract.OkCode, contract.OkNullable, done);
        foreach (IlEnumVariantLayout variant in contract.Layout.ClassesOf(contract.Err.Index))
            EmitResultClassAccepts(il, reference, variant, contract.ErrCode, contract.ErrNullable, done);
        il.Emit(OpCodes.Ldc_I4_0);
        il.MarkLabel(done);
    }

    private static void EmitResultClassAccepts(
        ILGenerator il,
        LocalBuilder reference,
        IlEnumVariantLayout variant,
        int code,
        bool nullable,
        Label done)
    {
        Label next = il.DefineLabel();
        IlValueType held = variant.PayloadTypes[0];
        il.Emit(OpCodes.Ldloc, reference);
        il.Emit(OpCodes.Isinst, variant.Type);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brfalse, next);
        if (held.IsDynamic || held.IsString)
        {
            il.Emit(OpCodes.Ldfld, variant.PayloadFields[0]);
            EmitConversion(il, held, IlValueType.Dynamic);
            il.Emit(OpCodes.Ldc_I4, code);
            il.Emit(nullable ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsCoded)));
        }
        else
        {
            il.Emit(OpCodes.Pop);
            il.Emit(IlTypedOperations.CodeAcceptsKind(code, held.IsBoolean
                ? FletValueKind.Bool
                : held.NumericType!.CanonicalName == FletTypeFacts.Int64 ? FletValueKind.Integer : FletValueKind.Float)
                ? OpCodes.Ldc_I4_1
                : OpCodes.Ldc_I4_0);
        }
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(next);
        il.Emit(OpCodes.Pop);
    }

    /// <summary>
    /// Converts the value on top of the stack to an enum type where the virtual machine checks the contract. A
    /// value already proven to meet it passes as it is; a generated object the inline test accepts passes after
    /// that test; anything else goes through <paramref name="emitContractCheck"/>, which receives it as a dynamic
    /// value, consumes it, and throws the virtual machine's error or accepts it.
    /// </summary>
    private void EmitCheckedToEnum(
        ILGenerator il,
        IlValueType source,
        IlEnumType target,
        Action<ILGenerator> emitContractCheck)
    {
        IlValueType targetType = IlValueType.FromNominal(target);
        if ((source.IsNominal && ReferenceEquals(source.Nominal, target)) ||
            TypedBytecodeLowerer.IsEnumWidening(source, targetType))
        {
            return;
        }
        if (!TypedBytecodeLowerer.IsEnumValue(source))
        {
            EmitConversion(il, source, source.Widen());
            EmitConversion(il, source.Widen(), IlValueType.Dynamic);
        }
        LocalBuilder reference = EmitEnumSubjectReference(il, TypedBytecodeLowerer.IsEnumValue(source)
            ? source
            : IlValueType.Dynamic, out LocalBuilder? value);
        Label accepted = il.DefineLabel();
        if (EmitEnumAccepts(il, reference, target))
            il.Emit(OpCodes.Brtrue, accepted);
        EmitEnumSubjectValue(il, reference, value);
        emitContractCheck(il);
        il.MarkLabel(accepted);
        if (value is null)
        {
            il.Emit(OpCodes.Ldloc, reference);
        }
        else
        {
            il.Emit(OpCodes.Ldloc, value);
            il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.UnboxEnum)));
        }
    }

    /// <summary>
    /// Pushes whether the object in <paramref name="reference"/> is a generated one that meets the enum type's
    /// contract with no general check; emits nothing and answers false when the contract has no such test.
    /// </summary>
    private bool EmitEnumAccepts(ILGenerator il, LocalBuilder reference, IlEnumType target)
    {
        if (target.IsWholeEnum)
        {
            EmitIsEnumLayout(il, reference, target.Layout, -1);
            return true;
        }
        if (!TryGetResultContract(target.Name, out ResultContract contract))
            return false;
        EmitResultAccepts(il, reference, contract);
        return true;
    }

    /// <summary>
    /// Parks the subject of an enum operation, an enum object or a dynamic value, and returns the local holding
    /// its object; <paramref name="value"/> is the dynamic value, or null for an enum object.
    /// </summary>
    private static LocalBuilder EmitEnumSubjectReference(ILGenerator il, IlValueType subject, out LocalBuilder? value)
    {
        if (TypedBytecodeLowerer.IsEnumValue(subject))
        {
            value = null;
            LocalBuilder enumObject = il.DeclareLocal(typeof(FletEnumValue));
            il.Emit(OpCodes.Stloc, enumObject);
            return enumObject;
        }
        value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder reference = il.DeclareLocal(typeof(object));
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloca, value);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Stloc, reference);
        return reference;
    }

    /// <summary>Pushes the subject parked by <see cref="EmitEnumSubjectReference"/> as a dynamic value.</summary>
    private static void EmitEnumSubjectValue(ILGenerator il, LocalBuilder reference, LocalBuilder? value)
    {
        if (value is not null)
        {
            il.Emit(OpCodes.Ldloc, value);
            return;
        }
        il.Emit(OpCodes.Ldloc, reference);
        il.Emit(OpCodes.Call, FromEnumValueMethod);
    }

    /// <summary>
    /// An enum's own name as a contract: a value of one of the enum's generated classes meets it, and anything
    /// else is left to the general check — a value built elsewhere, null, another type.
    /// </summary>
    private bool TryEmitInlineEnumContract(ILGenerator il, string typeName)
    {
        if (types is null)
            return false;
        int enumId = -1;
        for (int index = 0; index < module.Enums.Count; index++)
        {
            if (module.Enums[index].Name != typeName)
                continue;
            if (enumId >= 0)
                return false;
            enumId = index;
        }
        if (enumId < 0 || module.Records.Any(record => record.Name == typeName) ||
            module.Classes.Any(candidate => candidate.Name == typeName) ||
            types.GetEnum(enumId) is not { } layout)
        {
            return false;
        }
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder reference = il.DeclareLocal(typeof(object));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloca, value);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Stloc, reference);
        EmitIsEnumLayout(il, reference, layout, -1);
        return true;
    }

    private const int MaximumInlineVariantTests = 8;

    /// <summary>
    /// Pushes whether <paramref name="reference"/> is a value of one of the enum's generated classes, the variant
    /// <paramref name="skippedVariant"/> aside (the caller tested it already). The variant classes are sealed, so
    /// each test is one method table comparison, where a test against their abstract base is a helper call.
    /// </summary>
    private static void EmitIsEnumLayout(ILGenerator il, LocalBuilder reference, IlEnumLayout layout, int skippedVariant)
    {
        if (layout.Variants.Length + layout.Specializations.Count > MaximumInlineVariantTests)
        {
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, layout.BaseType);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Cgt_Un);
            return;
        }
        Label found = il.DefineLabel();
        Label done = il.DefineLabel();
        foreach (IlEnumVariantLayout variant in layout.Classes)
        {
            if (variant.Index == skippedVariant)
                continue;
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Isinst, variant.Type);
            il.Emit(OpCodes.Brtrue, found);
        }
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(found);
        il.Emit(OpCodes.Ldc_I4_1);
        il.MarkLabel(done);
    }

    private readonly Dictionary<NativeMemberDescriptor, FieldBuilder> _memberFields = [];

    /// <summary>A static field of the module holding a native member resolved at compile time.</summary>
    private FieldBuilder MemberField(NativeMemberDescriptor member)
    {
        if (!_memberFields.TryGetValue(member, out FieldBuilder? field))
        {
            field = _moduleTypeBuilder!.DefineField(
                $"Member_{_memberFields.Count}",
                typeof(NativeMemberDescriptor),
                System.Reflection.FieldAttributes.Private | System.Reflection.FieldAttributes.Static);
            _memberFields.Add(member, field);
        }
        return field;
    }

    /// <summary>
    /// A native method on a receiver statically a String, called directly when the value is a String — whose
    /// members are the ones resolved here — and through the general path otherwise, null included.
    /// </summary>
    private bool TryEmitStringMember(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        int count = instruction.Operand2;
        if (host is null || _hostFieldForMembers is null || count > 2 || state.Stack.Count < count + 1)
            return false;
        if (TryEmitTypedStringMember(il, instruction, state, result, contextField))
            return true;
        IlValueType receiverType = state.Stack[state.Stack.Count - count - 1];
        if (!(receiverType.IsString || (receiverType.IsDynamic && receiverType.DynamicTypeName == FletTypeFacts.String)))
            return false;
        string name = module.Constants[instruction.Operand].AsString();
        if (!host.TryResolveMember(FletTypeFacts.String, name, out NativeMemberDescriptor? member) ||
            member!.Kind != NativeMemberKind.Method || count < member.MinimumArguments ||
            count > member.MaximumArguments || member.Parameters.Any(parameter => parameter.IsReference))
        {
            return false;
        }
        int start = state.Stack.Count - count;
        LocalBuilder[] arguments = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            EmitConversion(il, state.Stack[start + index], state.Stack[start + index].Widen());
            EmitConversion(il, state.Stack[start + index].Widen(), IlValueType.Dynamic);
            arguments[index] = il.DeclareLocal(typeof(FletValue));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        EmitConversion(il, receiverType, IlValueType.Dynamic);
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, receiver);
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldc_I4, (int)FletValueKind.String);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsKind)));
        il.Emit(OpCodes.Brfalse, slow);
        il.Emit(OpCodes.Ldsfld, MemberField(member));
        il.Emit(OpCodes.Ldsfld, _hostFieldForMembers);
        il.Emit(OpCodes.Ldstr, module.Sources[instruction.SourceIndex].FilePath);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Start);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Length);
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder argument in arguments)
            il.Emit(OpCodes.Ldloc, argument);
        il.Emit(OpCodes.Call, typeof(IlNativeCallOperations).GetMethod($"InvokeMember{count}")!);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder argument in arguments)
            il.Emit(OpCodes.Ldloc, argument);
        FlowState dynamicOperands = state.Clone();
        for (int index = dynamicOperands.Stack.Count - count - 1; index < dynamicOperands.Stack.Count; index++)
            dynamicOperands.Stack[index] = IlValueType.Dynamic;
        EmitNativeMethod(il, instruction, dynamicOperands, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// A standard String member on a typed String receiver with typed arguments, as the call the member makes
    /// (IlStandardOperations): <c>value</c>, <c>search</c> and the like are Strings, <c>start</c> and <c>length</c>
    /// are Ints. The implementation names the member's method in StandardFletModule, so a host that registers its
    /// own member of the same name keeps it.
    /// </summary>
    private static readonly Dictionary<(string Name, int Count), (string Implementation, string Helper, bool[] Strings)>
        TypedStringMembers = new()
        {
            [("contains", 1)] = ("StringContains", nameof(IlStandardOperations.StringContains), [true]),
            [("startsWith", 1)] = ("StringStartsWith", nameof(IlStandardOperations.StringStartsWith), [true]),
            [("endsWith", 1)] = ("StringEndsWith", nameof(IlStandardOperations.StringEndsWith), [true]),
            [("indexOf", 1)] = ("StringIndexOf", nameof(IlStandardOperations.StringIndexOf), [true]),
            [("substring", 1)] = ("StringSubstring", nameof(IlStandardOperations.StringSubstringFrom), [false]),
            [("substring", 2)] = ("StringSubstring", nameof(IlStandardOperations.StringSubstring), [false, false]),
            [("replace", 2)] = ("StringReplace", nameof(IlStandardOperations.StringReplace), [true, true]),
            [("trim", 0)] = ("StringTrim", nameof(IlStandardOperations.StringTrim), []),
            [("toUpper", 0)] = ("StringToUpper", nameof(IlStandardOperations.StringToUpper), []),
            [("toLower", 0)] = ("StringToLower", nameof(IlStandardOperations.StringToLower), []),
        };

    /// <summary>
    /// The member answered by its BCL call when the receiver and every String argument are not null; a null, or
    /// a bound or search the member refuses (the helper's null), takes the general path and its error.
    /// </summary>
    private bool TryEmitTypedStringMember(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        int count = instruction.Operand2;
        string name = module.Constants[instruction.Operand].AsString();
        int start = state.Stack.Count - count;
        if (!TypedStringMembers.TryGetValue((name, count), out var form) || !state.Stack[start - 1].IsString ||
            !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.String, name, form.Implementation))
        {
            return false;
        }
        for (int index = 0; index < count; index++)
        {
            if (form.Strings[index] ? !state.Stack[start + index].IsString : !IsInt64(state.Stack[start + index]))
                return false;
        }

        System.Reflection.MethodInfo helper = StandardOperation(form.Helper);
        LocalBuilder[] arguments = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            arguments[index] = il.DeclareLocal(state.Stack[start + index].ClrType);
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(string));
        il.Emit(OpCodes.Stloc, receiver);
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Brfalse, slow);
        for (int index = 0; index < count; index++)
        {
            if (!form.Strings[index])
                continue;
            il.Emit(OpCodes.Ldloc, arguments[index]);
            il.Emit(OpCodes.Brfalse, slow);
        }
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder argument in arguments)
            il.Emit(OpCodes.Ldloc, argument);
        il.Emit(OpCodes.Call, helper);
        IlValueType answer = helper.ReturnType == typeof(long) ? IntType() : FromSystemType(helper.ReturnType);
        if (answer.IsString && name is "substring" or "replace")
        {
            LocalBuilder text = il.DeclareLocal(typeof(string));
            il.Emit(OpCodes.Stloc, text);
            il.Emit(OpCodes.Ldloc, text);
            il.Emit(OpCodes.Brfalse, slow);
            il.Emit(OpCodes.Ldloc, text);
        }
        EmitConversion(il, answer, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitConversion(il, IlValueType.String, IlValueType.Dynamic);
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Ldloc, arguments[index]);
            EmitConversion(il, state.Stack[start + index], IlValueType.Dynamic);
        }
        FlowState dynamicOperands = state.Clone();
        for (int index = start - 1; index < dynamicOperands.Stack.Count; index++)
            dynamicOperands.Stack[index] = IlValueType.Dynamic;
        EmitNativeMethod(il, instruction, dynamicOperands, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// <c>.length</c> and <c>.isEmpty</c> of a typed String read in place when the host's member is the standard
    /// library's; a null receiver takes the general path and its error. Leaves the receiver untouched otherwise.
    /// </summary>
    private bool TryEmitTypedStringProperty(
        ILGenerator il,
        Instruction instruction,
        IlValueType receiverType,
        IlValueType result,
        FieldBuilder contextField)
    {
        string name = module.Constants[instruction.Operand].AsString();
        bool length = name == "length";
        if (!receiverType.IsString || !(length || name == "isEmpty") ||
            !IlCollectionOperations.IsStandardMember(host, FletTypeFacts.String, name,
                length ? "StringLength" : "StringIsEmpty"))
        {
            return false;
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(string));
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Brfalse, slow);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Callvirt, typeof(string).GetProperty(nameof(string.Length))!.GetMethod!);
        if (length)
        {
            il.Emit(OpCodes.Conv_I8);
            EmitConversion(il, IntType(), result);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ceq);
            EmitConversion(il, IlValueType.Boolean, result);
        }
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitConversion(il, IlValueType.String, IlValueType.Dynamic);
        EmitNativeProperty(il, instruction, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }
}
