using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using FletOpCode = Froglet.Bytecode.OpCode;

namespace Froglet.Compilation.Il;

/// <remarks>
/// <c>types</c> holds the generated types of a refined compilation, whose dynamic assembly the module's
/// functions join; it is null for an unrefined one, which defines its own assembly as it always has.
/// </remarks>
internal sealed partial class DynamicMethodEmitter(
    BytecodeModule module,
    FletHost? host,
    FletIlCompilationOptions options,
    IlGeneratedTypes? types = null)
{
    private static int _nextAssemblyId;

    /// <summary>
    /// One static field per extern in the generated module, holding its address once resolved: the typed
    /// call loads it, and only an empty field pays for the resolution.
    /// </summary>
    private FieldBuilder[] _externAddressFields = [];

    /// <summary>Per generated method (by name), the IL offset each bytecode instruction starts at (IlSourceMap).</summary>
    private readonly Dictionary<string, List<(int IlOffset, int Instruction)>> _sourceOffsets = new(StringComparer.Ordinal);

    /// <summary>The generated module's execution context, held for the code that draws object identities.</summary>
    private FieldBuilder? _contextObjectField;

    /// <summary>The module type being built, for static fields an emission adds as it needs them.</summary>
    private TypeBuilder? _moduleTypeBuilder;

    /// <summary>The module's host field, which direct native member calls hand to the member.</summary>
    private FieldBuilder? _hostFieldForMembers;

    /// <summary>The execution context the module being emitted registered.</summary>
    private int _contextId;

    /// <summary>String constants loaded from a static field of the module rather than by ldstr (StringConstantField).</summary>
    private readonly Dictionary<string, FieldBuilder> _stringConstantFields = new(StringComparer.Ordinal);

    /// <summary>The instructions of the function being emitted that lie in a basic block ending in a throw.</summary>
    private HashSet<int> _throwBlockInstructions = [];

    public FletIlCompiledFunction Emit(
        IReadOnlyDictionary<int, TypedFunction> functions,
        int rootFunctionId)
    {
        FletIlCompiledModule module = EmitModule(
            functions,
            rootFunctionId,
            new Dictionary<string, List<int>>(StringComparer.Ordinal),
            new HashSet<int> { rootFunctionId });
        return module.GetFunction(rootFunctionId);
    }

    public FletIlCompiledModule EmitModule(
        IReadOnlyDictionary<int, TypedFunction> functions,
        int initializerFunctionId,
        IReadOnlyDictionary<string, List<int>> eventFunctionIds,
        IReadOnlySet<int>? hostFunctionIds = null)
    {
        if (!functions.TryGetValue(initializerFunctionId, out TypedFunction? initializer))
            throw new ArgumentException("The generated module has no initializer function.", nameof(functions));

        IlDynamicOperations.IlContextLease contextLease = IlDynamicOperations.Register(module, host);
        int contextId = _contextId = contextLease.ContextId;
        int assemblyId;
        ModuleBuilder dynamicModule;
        if (types is not null)
        {
            assemblyId = types.AssemblyId;
            dynamicModule = types.Module;
        }
        else
        {
            assemblyId = Interlocked.Increment(ref _nextAssemblyId);
            AssemblyName assemblyName = new($"Froglet.DynamicIl.{assemblyId}");
            AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
                assemblyName,
                AssemblyBuilderAccess.RunAndCollect);
            // The generated code calls internal helpers (IlTypedOperations.AcceptsNumber for a Float contract)
            // exactly as the assembly of the generated types does, so it needs the same access.
            assembly.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(IgnoresAccessChecksToAttribute).GetConstructor([typeof(string)])!,
                [typeof(FletValue).Assembly.GetName().Name!]));
            dynamicModule = assembly.DefineDynamicModule(assemblyName.Name!);
        }
        TypeBuilder typeBuilder = _moduleTypeBuilder = dynamicModule.DefineType(
            $"FrogletGeneratedModule_{assemblyId}",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        FieldBuilder? hostField = host is null
            ? null
            : typeBuilder.DefineField("Host", typeof(FletHost), FieldAttributes.Private | FieldAttributes.Static);
        _hostFieldForMembers = hostField;
        FieldBuilder contextField = typeBuilder.DefineField(
            "ContextId", typeof(int), FieldAttributes.Private | FieldAttributes.Static);
        _contextObjectField = typeBuilder.DefineField(
            "ContextObject",
            typeof(IlDynamicOperations.IlExecutionContext),
            FieldAttributes.Private | FieldAttributes.Static);
        FieldBuilder contextLeaseField = typeBuilder.DefineField(
            "ContextLease",
            typeof(IlDynamicOperations.IlContextLease),
            FieldAttributes.Private | FieldAttributes.Static);
        FieldBuilder? budgetField = options.BudgetMode == FletIlBudgetMode.Off
            ? null
            : typeBuilder.DefineField(
                "InstructionBudget",
                typeof(FletIlInstructionBudget),
                FieldAttributes.Private | FieldAttributes.Static);
        IlValueType?[] globalTypes = MergeGlobalTypes(functions.Values);
        // A global some closure captures is held in one shared cell for the whole run, as the virtual
        // machine holds it, so a closure and the generated code read and write the same storage.
        IReadOnlySet<int> capturedGlobals = TypedBytecodeLowerer.GetCapturedGlobalSlots(module);
        FieldBuilder?[] globalFields = new FieldBuilder?[globalTypes.Length];
        for (int index = 0; index < globalTypes.Length; index++)
        {
            if (globalTypes[index] is IlValueType globalType)
            {
                globalFields[index] = typeBuilder.DefineField(
                    $"Global_{index}_{SanitizeName(module.GlobalNames[index])}",
                    capturedGlobals.Contains(index) ? typeof(FletReferenceCell) : ToSystemType(globalType),
                    FieldAttributes.Private | FieldAttributes.Static);
            }
        }
        _externAddressFields = new FieldBuilder[module.Externs.Count];
        for (int index = 0; index < module.Externs.Count; index++)
        {
            _externAddressFields[index] = typeBuilder.DefineField(
                $"Extern_{index}_{SanitizeName(module.Externs[index].Symbol)}",
                typeof(nint),
                FieldAttributes.Private | FieldAttributes.Static);
        }
        Dictionary<int, MethodBuilder> methods = [];
        foreach ((int functionId, TypedFunction function) in functions.OrderBy(pair => pair.Key))
        {
            Type[] parameterTypes = ToMethodParameterTypes(function);
            Type returnType = ToSystemType(function.ReturnType);
            // A body whose signature carries generated types is called directly by generated code only; the
            // runtime, the host and function values reach it through the uniform wrapper defined below, which
            // takes the name the method table looks for.
            string prefix = HasNominalSignature(function) ? "FrogletTyped" : "Froglet";
            MethodBuilder method = typeBuilder.DefineMethod(
                $"{prefix}_{functionId}_{SanitizeName(function.Function.Name)}",
                MethodAttributes.Public | MethodAttributes.Static,
                returnType,
                parameterTypes);
            methods.Add(functionId, method);
        }
        Dictionary<int, MethodBuilder> uniformMethods = [];
        foreach ((int functionId, TypedFunction function) in functions.OrderBy(pair => pair.Key))
        {
            uniformMethods[functionId] = HasNominalSignature(function)
                ? DefineUniformWrapper(typeBuilder, function, functionId, methods[functionId], contextField)
                : methods[functionId];
        }

        foreach ((int functionId, TypedFunction function) in functions.OrderBy(pair => pair.Key))
        {
            ILGenerator body = methods[functionId].GetILGenerator();
            EmitFunction(
                body,
                function,
                functions,
                methods,
                hostField,
                contextField,
                budgetField,
                globalFields,
                _sourceOffsets[methods[functionId].Name] = []);
            // The slow paths of contracts and helpers make a small function's IL look large to the JIT, which then
            // keeps a call where C# would inline the same body.
            if (body.ILOffset <= MaximumInlinedFunctionIlBytes)
                methods[functionId].SetImplementationFlags(MethodImplAttributes.AggressiveInlining);
        }

        HashSet<int> entryFunctionIds = [initializerFunctionId];
        entryFunctionIds.UnionWith(eventFunctionIds.Values.SelectMany(functionIds => functionIds));
        if (hostFunctionIds is not null)
            entryFunctionIds.UnionWith(hostFunctionIds);
        Dictionary<int, MethodBuilder> entryMethods = [];
        foreach (int functionId in entryFunctionIds)
        {
            TypedFunction rootFunction = functions[functionId];
            entryMethods[functionId] = budgetField is null
                ? uniformMethods[functionId]
                : DefineBudgetEntryMethod(
                    typeBuilder,
                    rootFunction,
                    uniformMethods[functionId],
                    budgetField,
                    functionId);
        }

        types?.CreateTypes();
        Type generatedType = typeBuilder.CreateType()!;
        if (host is not null)
            generatedType.GetField("Host", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, host);
        generatedType.GetField("ContextId", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, contextId);
        generatedType.GetField("ContextObject", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, IlDynamicOperations.GetContext(contextId));
        types?.AttachContext(IlDynamicOperations.GetContext(contextId));
        foreach ((NativeMemberDescriptor member, FieldBuilder memberField) in _memberFields)
        {
            generatedType.GetField(memberField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, member);
        }
        foreach ((IlEnumLayout enumLayout, FieldBuilder definitionField) in _enumDefinitionFields)
        {
            generatedType.GetField(definitionField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, enumLayout.Definition);
        }
        foreach ((string typeName, FieldBuilder checkerField) in _typeCheckerFields)
        {
            generatedType.GetField(checkerField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, module.GetTypeChecker(typeName));
        }
        foreach ((string text, FieldBuilder stringField) in _stringConstantFields)
        {
            generatedType.GetField(stringField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, text);
        }
        generatedType.GetField("ContextLease", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, contextLease);
        if (_functionsField is not null)
        {
            generatedType.GetField(_functionsField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, module.Functions.ToArray());
        }
        foreach (FieldBuilder? globalField in globalFields)
        {
            if (globalField is null || globalField.FieldType != typeof(FletReferenceCell))
                continue;
            generatedType.GetField(globalField.Name, BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, new FletReferenceCell(FletValue.Null));
        }
        FletIlInstructionBudget? instructionBudget = null;
        if (budgetField is not null)
        {
            instructionBudget = new FletIlInstructionBudget(options.InstructionBudget!.Value);
            generatedType.GetField("InstructionBudget", BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, instructionBudget);
        }
        IlDynamicOperations.AttachMethods(contextLease, generatedType);

        Dictionary<int, FletIlCompiledFunction> compiledFunctions = [];
        foreach ((int functionId, MethodBuilder entryMethod) in entryMethods)
        {
            TypedFunction function = functions[functionId];
            compiledFunctions[functionId] = CreateCompiledFunction(
                generatedType,
                entryMethod,
                function,
                instructionBudget);
        }

        Dictionary<string, IReadOnlyList<FletIlCompiledFunction>> compiledEvents = new(StringComparer.Ordinal);
        foreach ((string eventName, List<int> functionIds) in eventFunctionIds)
        {
            compiledEvents.Add(
                eventName,
                functionIds.Select(functionId => compiledFunctions[functionId]).ToArray());
        }

        FieldInfo?[] compiledGlobalFields = globalFields
            .Select(field => field is null
                ? null
                : generatedType.GetField(field.Name, BindingFlags.NonPublic | BindingFlags.Static))
            .ToArray();
        return new FletIlCompiledModule(
            module,
            compiledFunctions[initializerFunctionId],
            compiledEvents,
            compiledFunctions,
            compiledGlobalFields,
            contextLease,
            IlDynamicOperations.AttachSourceMap(contextLease, new IlSourceMap(generatedType, _sourceOffsets)));
    }

    private static FletIlCompiledFunction CreateCompiledFunction(
        Type generatedType,
        MethodBuilder entryMethod,
        TypedFunction function,
        FletIlInstructionBudget? instructionBudget)
    {
        MethodInfo method = generatedType.GetMethod(entryMethod.Name)!;
        Type[] parameterTypes = function.ParameterTypes.Select(type => ToSystemType(type.Widen())).ToArray();
        return new FletIlCompiledFunction(
            function.Function.Name,
            method,
            parameterTypes,
            ToSystemType(function.ReturnType.Widen()),
            instructionBudget);
    }

    /// <summary>
    /// The most the locals of one generated function may take (PooledIlGenerator.LocalBytes): with the frame the IL
    /// bound allows, still well inside the guard's 128 KB.
    /// </summary>
    internal const int MaximumFunctionLocalBytes = 24 * 1024;

    /// <summary>The most IL one generated function may hold: a frame of 45 KB or so, inside the guard's 128 KB.</summary>
    internal const int MaximumFunctionIlBytes = 32 * 1024;
    private const int MaximumInlinedFunctionIlBytes = 400;

    private void EmitFunction(
        ILGenerator il,
        TypedFunction function,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder? hostField,
        FieldBuilder contextField,
        FieldBuilder? budgetField,
        FieldBuilder?[] globalFields,
        List<(int IlOffset, int Instruction)> sourceOffsets)
    {
        // Each instruction's temporaries are handed on to the next (PooledIlGenerator): the frame no longer grows with
        // the function's length.
        PooledIlGenerator pooled = new(il);
        il = pooled;
        LocalBuilder?[] locals = DeclareLocals(il, function);
        Dictionary<IlValueType, LocalBuilder> numericScratches = DeclareNumericScratches(il);
        CopyParametersToLocals(il, function, locals, contextField);
        IReadOnlyDictionary<int, int> exactBlockCosts = options.BudgetMode == FletIlBudgetMode.Exact
            ? CalculateBasicBlockCosts(function)
            : new Dictionary<int, int>();
        // A budget asks for runaway code to end in an error: a runaway recursion too, before the stack overflows (which
        // no handler survives), as the virtual machine's frames, on the heap, never do.
        if (options.BudgetMode != FletIlBudgetMode.Off)
        {
            il.Emit(OpCodes.Call, typeof(FletIlInstructionBudget).GetMethod(
                nameof(FletIlInstructionBudget.EnsureCallDepth), BindingFlags.Public | BindingFlags.Static)!);
        }
        if (options.BudgetMode == FletIlBudgetMode.Safe)
            EmitBudgetConsumption(il, budgetField!, 1);

        ExceptionRegion[] exceptionRegions = FindExceptionRegions(function);
        _throwBlockInstructions = FindThrowBlockInstructions(function);
        // Each region's caught exception, set aside by its handler (the function's own locals: never shared).
        _caughtExceptions = exceptionRegions.ToDictionary(region => region, _ => il.DeclareLocal(typeof(Exception)));
        LocalBuilder? protectedReturn = exceptionRegions.Length > 0 && !function.ReturnType.IsVoid
            ? il.DeclareLocal(function.ReturnType.IsNominal ? typeof(FletValue) : function.ReturnType.ClrType)
            : null;
        // Set when a return inside a region did not fit an exact-width return type; raised at the exit.
        LocalBuilder? protectedReturnFailed = protectedReturn is not null && function.ReturnType.IsNumeric
            ? il.DeclareLocal(typeof(bool))
            : null;
        Label protectedReturnTarget = il.DefineLabel();

        int entryPoint = function.Function.EntryPoint;
        Label?[] labels = new Label?[function.States.Length];
        for (int index = 0; index < function.States.Length; index++)
        {
            if (function.States[index] is not null)
                labels[index] = il.DefineLabel();
        }

        for (int instructionIndex = entryPoint; instructionIndex < function.EndPoint; instructionIndex++)
        {
            pooled.BeginInstruction(instructionIndex);

            FlowState? state = function.States[instructionIndex - entryPoint];
            if (state is null)
                continue;

            foreach (ExceptionRegion region in exceptionRegions
                         .Where(region => region.Start == instructionIndex)
                         .OrderBy(region => region.End))
            {
                il.BeginExceptionBlock();
            }
            if (exceptionRegions.Any(region => region.CatchStart == instructionIndex))
            {
                // A filter, not a catch that throws on: what a script must not catch (its budget run out, its calls too
                // deep, the host out of memory) never enters the handler, so nothing is thrown again from a frame of a
                // stack already nearly spent (a throw from each catch of a deep recursion overflowed it).
                il.BeginExceptFilterBlock();
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.IsCatchableByScript)));
                il.BeginCatchBlock(null);
                // The handler only sets the exception aside and ends. What the script wrote in its catch (and what a
                // finally or a defer is compiled to: a catch that throws on) runs after it, as the function's ordinary
                // code, once the frames under it are gone. Run inside the handler, a throw from it started a new
                // unwinding on top of all the frames the first had not yet let go: a few kilobytes a level, so an
                // error rising through 200 levels of try/finally overflowed 1 MB (security audit, H1).
                LocalBuilder caught = _caughtExceptions[exceptionRegions.Single(region => region.CatchStart == instructionIndex)];
                il.Emit(OpCodes.Castclass, typeof(Exception));
                il.Emit(OpCodes.Stloc, caught);
                il.EndExceptionBlock();
                il.Emit(OpCodes.Ldloc, caught);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetExceptionValue)));
            }

            il.MarkLabel(labels[instructionIndex - entryPoint]!.Value);
            // Where this instruction's code starts, its budget check included: a failure in it (or in a call it makes)
            // is reported at its span, as the virtual machine reports it.
            sourceOffsets.Add((il.ILOffset, instructionIndex));
            if (exactBlockCosts.TryGetValue(instructionIndex, out int blockCost))
                EmitBudgetConsumption(il, budgetField!, blockCost);
            if (options.BudgetMode == FletIlBudgetMode.Safe &&
                module.Instructions[instructionIndex] is { OpCode: FletOpCode.Jump } backwardJump &&
                backwardJump.Operand <= instructionIndex)
            {
                EmitBudgetConsumption(il, budgetField!, instructionIndex - backwardJump.Operand + 1);
            }
            EmitInstruction(
                il,
                instructionIndex,
                module.Instructions[instructionIndex],
                state,
                function,
                entryPoint,
                labels,
                locals,
                numericScratches,
                functions,
                methods,
                hostField,
                contextField,
                budgetField,
                globalFields,
                exceptionRegions,
                protectedReturn,
                protectedReturnFailed,
                protectedReturnTarget);
        }

        pooled.EndInstructions();
        // A frame the depth guard can vouch for: the guard is checked once the frame is taken, so a frame must fit
        // the margin it keeps (128 KB on 64 bits). Measured, a frame takes 1 to 1.4 bytes for each byte of IL while the
        // JIT optimises (to about 60 KB of IL), 2 beyond; sharing temporaries keeps the locals few, but the JIT's own
        // temporaries still grow with the body. A function past either bound stays on the virtual machine, whose
        // frames are on the heap, and its module with it (security audit of 2026-11-25, F3).
        if (pooled.LocalBytes > MaximumFunctionLocalBytes || il.ILOffset > MaximumFunctionIlBytes)
        {
            throw new IlEmissionUnsupportedException(
                $"Function '{function.Function.Name}' compiles to {il.ILOffset} bytes of IL and {pooled.LocalBytes} bytes of locals, " +
                $"more than the {MaximumFunctionIlBytes} bytes of IL and {MaximumFunctionLocalBytes} bytes of locals a bounded frame allows.");
        }
        if (exceptionRegions.Length > 0)
        {
            il.MarkLabel(protectedReturnTarget);
            if (function.ReturnType.IsVoid)
            {
                il.Emit(OpCodes.Ret);
            }
            else
            {
                if (protectedReturnFailed is not null)
                {
                    Label fitted = il.DefineLabel();
                    il.Emit(OpCodes.Ldloc, protectedReturnFailed);
                    il.Emit(OpCodes.Brfalse, fitted);
                    il.Emit(OpCodes.Ldstr, ReturnNarrowing(function).Describe(function.ReturnType));
                    il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.FailContract)));
                    il.MarkLabel(fitted);
                }
                il.Emit(OpCodes.Ldloc, protectedReturn!);
                if (function.ReturnType.IsNominal)
                    EmitReturnConversion(il, function, IlValueType.Dynamic, contextField);
                EmitReturnContractCheck(il, function, contextField);
                il.Emit(OpCodes.Ret);
            }
        }
    }

    private void EmitInstruction(
        ILGenerator il,
        int instructionIndex,
        Instruction instruction,
        FlowState state,
        TypedFunction function,
        int entryPoint,
        Label?[] labels,
        LocalBuilder?[] locals,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder? hostField,
        FieldBuilder contextField,
        FieldBuilder? budgetField,
        FieldBuilder?[] globalFields,
        IReadOnlyList<ExceptionRegion> exceptionRegions,
        LocalBuilder? protectedReturn,
        LocalBuilder? protectedReturnFailed,
        Label protectedReturnTarget)
    {
        state = BoxNominalOperands(il, instruction, state);
        switch (instruction.OpCode)
        {
            case FletOpCode.LoadConstant
                when module.Constants[instruction.Operand].Kind == FletValueKind.String &&
                     _throwBlockInstructions.Contains(instructionIndex):
                il.Emit(OpCodes.Ldsfld, StringConstantField(module.Constants[instruction.Operand].AsString()));
                break;
            case FletOpCode.LoadConstant:
                EmitConstant(il, module.Constants[instruction.Operand]);
                break;
            case FletOpCode.LoadLocal:
                // A struct local loaded as a mutating receiver is loaded as its address.
                if (GetNextStackType(function, instructionIndex).IsNominalReference &&
                    function.LocalTypes[instruction.Operand] is { IsNominal: true })
                {
                    il.Emit(OpCodes.Ldloca, locals[instruction.Operand]!);
                    break;
                }
                il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!);
                if (IsCapturedLocal(function, instruction.Operand))
                    il.Emit(OpCodes.Callvirt, CellValueGetter);
                break;
            case FletOpCode.LoadGlobal:
                il.Emit(OpCodes.Ldsfld, globalFields[instruction.Operand]!);
                if (IsGlobalCell(globalFields[instruction.Operand]))
                    il.Emit(OpCodes.Callvirt, CellValueGetter);
                break;
            case FletOpCode.StoreLocal:
                EmitConversion(il, state.Stack[^1], function.LocalTypes[instruction.Operand]!.Value);
                if (IsCapturedLocal(function, instruction.Operand))
                {
                    EmitCellStore(il, () => il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!));
                    break;
                }
                il.Emit(OpCodes.Stloc, locals[instruction.Operand]!);
                break;
            case FletOpCode.StoreGlobal:
                EmitConversion(il, state.Stack[^1], function.GlobalTypes[instruction.Operand]!.Value);
                if (IsGlobalCell(globalFields[instruction.Operand]))
                {
                    EmitCellStore(il, () => il.Emit(OpCodes.Ldsfld, globalFields[instruction.Operand]!));
                    break;
                }
                il.Emit(OpCodes.Stsfld, globalFields[instruction.Operand]!);
                break;
            case FletOpCode.LoadUpvalue:
                EmitLoadUpvalueCell(il, function, instruction.Operand);
                il.Emit(OpCodes.Callvirt, CellValueGetter);
                break;
            case FletOpCode.StoreUpvalue:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                EmitCellStore(il, () => EmitLoadUpvalueCell(il, function, instruction.Operand));
                break;
            case FletOpCode.CreateUpvalueReference:
                EmitLoadUpvalueCell(il, function, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeCellReference)));
                break;
            case FletOpCode.FreshLocalCell:
                if (IsOverwrittenAtOnce(function, instructionIndex))
                {
                    // The store right after replaces the value the fresh cell would copy, and cannot fail: the cell
                    // starts empty, which saves reading the old cell and a write barrier on every loop pass.
                    LocalBuilder empty = il.DeclareLocal(typeof(FletValue));
                    il.Emit(OpCodes.Ldloca, empty);
                    il.Emit(OpCodes.Initobj, typeof(FletValue));
                    il.Emit(OpCodes.Ldloc, empty);
                    il.Emit(OpCodes.Newobj, CellConstructor);
                }
                else
                {
                    il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!);
                    EmitFreshCell(il);
                }
                il.Emit(OpCodes.Stloc, locals[instruction.Operand]!);
                break;
            case FletOpCode.FreshGlobalCell:
                il.Emit(OpCodes.Ldsfld, globalFields[instruction.Operand]!);
                EmitFreshCell(il);
                il.Emit(OpCodes.Stsfld, globalFields[instruction.Operand]!);
                break;
            case FletOpCode.CreateLocalReference:
                if (IsCapturedLocal(function, instruction.Operand))
                {
                    il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeCellReference)));
                }
                else if (function.LocalTypes[instruction.Operand]!.Value.IsReference)
                {
                    il.Emit(OpCodes.Ldloc, locals[instruction.Operand]!);
                }
                else
                {
                    il.Emit(OpCodes.Ldloca, locals[instruction.Operand]!);
                }
                break;
            case FletOpCode.CreateGlobalReference:
                if (IsGlobalCell(globalFields[instruction.Operand]))
                {
                    il.Emit(OpCodes.Ldsfld, globalFields[instruction.Operand]!);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeCellReference)));
                    break;
                }
                il.Emit(OpCodes.Ldsflda, globalFields[instruction.Operand]!);
                break;
            case FletOpCode.CreateObjectFieldReference:
                if (GetNextStackType(function, instructionIndex).FieldOrigin is { } origin)
                {
                    EmitStructReceiverAddress(il, state.Stack[^1]);
                    il.Emit(OpCodes.Ldflda, origin.Field);
                    break;
                }
                state = BoxNominalOperands(il, instruction, state, force: true);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateObjectFieldReference)));
                break;
            case FletOpCode.CreateNativePropertyReference:
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(FletValue), typeof(int));
                il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateNativePropertyReference)));
                break;
            case FletOpCode.CreateIndexReference:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                if (GetNextStackType(function, instructionIndex).IsElementReference)
                {
                    il.Emit(OpCodes.Newobj, typeof(IlElementReference).GetConstructor([typeof(FletValue), typeof(FletValue)])!);
                    break;
                }
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateIndexReference)));
                break;
            case FletOpCode.LoadReference when state.Stack[^1].IsElementReference:
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.LoadElement)));
                EmitConversion(il, IlValueType.Dynamic, state.Stack[^1].ElementType);
                break;
            case FletOpCode.StoreReference or FletOpCode.StoreReferenceDiscard
                when state.Stack[^2].IsElementReference && IsInt64(state.Stack[^1]):
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.StoreElementInt64)));
                if (instruction.OpCode == FletOpCode.StoreReference)
                    EmitConversion(il, IntType(), state.Stack[^2].ElementType);
                else
                    il.Emit(OpCodes.Pop);
                break;
            case FletOpCode.StoreReference or FletOpCode.StoreReferenceDiscard when state.Stack[^2].IsElementReference:
                EmitConversion(il, state.Stack[^1], state.Stack[^2].ElementType);
                EmitConversion(il, state.Stack[^2].ElementType, IlValueType.Dynamic);
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.StoreElement)));
                if (instruction.OpCode == FletOpCode.StoreReference)
                    EmitConversion(il, IlValueType.Dynamic, state.Stack[^2].ElementType);
                else
                    il.Emit(OpCodes.Pop);
                break;
            case FletOpCode.LoadReference:
                if (state.Stack[^1].IsDynamicReference)
                {
                    LocalBuilder reference = il.DeclareLocal(typeof(FletValue));
                    il.Emit(OpCodes.Stloc, reference);
                    il.Emit(OpCodes.Ldsfld, contextField);
                    il.Emit(OpCodes.Ldloc, reference);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.LoadReference)));
                    EmitConversion(il, IlValueType.Dynamic, state.Stack[^1].ElementType);
                }
                else
                {
                    il.Emit(OpCodes.Ldobj, state.Stack[^1].ElementType.ClrType);
                }
                break;
            case FletOpCode.StoreReference:
            case FletOpCode.StoreReferenceDiscard:
                if (state.Stack[^2].IsDynamicReference)
                    EmitDynamicReferenceStore(
                        il,
                        contextField,
                        instruction.OpCode == FletOpCode.StoreReference,
                        state.Stack[^1],
                        state.Stack[^2].ElementType);
                else if (state.Stack[^2].FieldOrigin is { } storeOrigin &&
                         (state.Stack[^1] != state.Stack[^2].ElementType || storeOrigin.Storage.IsDynamic))
                    EmitCheckedFieldReferenceStore(
                        il,
                        instruction.OpCode == FletOpCode.StoreReference,
                        storeOrigin,
                        state.Stack[^1],
                        contextField);
                else
                    EmitReferenceStore(
                        il,
                        instruction.OpCode == FletOpCode.StoreReference,
                        state.Stack[^2].ElementType,
                        state.Stack[^1]);
                break;
            case FletOpCode.CheckType:
                EmitTypeCheckConversion(il, instruction, state, contextField);
                break;
            case FletOpCode.CastType:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CastType)));
                break;
            case FletOpCode.TypeIs:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.IsType)));
                break;
            case FletOpCode.CopyValue:
                if (state.Stack[^1].Nominal is IlRecordLayout or IlNullableScalarType)
                    break;
                if (state.Stack[^1].Nominal is IlStructLayout copiedStruct)
                {
                    if (state.Stack[^1].IsNominalReference)
                        il.Emit(OpCodes.Ldobj, copiedStruct.ValueType);
                    il.Emit(OpCodes.Call, copiedStruct.CopyOfMethod);
                    break;
                }
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(FletValue), typeof(int));
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CopyValue)));
                EmitConversion(il, IlValueType.Dynamic, state.Stack[^1]);
                break;
            // Error("CODE", "message") of typed Strings: one call rather than an array built in place, which keeps the
            // throw block of the function small.
            case FletOpCode.CreateError when instruction.Operand == 2 && state.Stack[^2].IsString && state.Stack[^1].IsString:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.CreateStringError)));
                break;
            case FletOpCode.CreateError when instruction.Operand == 1 && state.Stack[^1].IsString:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.CreateMessageError)));
                break;
            case FletOpCode.CreateError:
                EmitDynamicArray(il, state, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateError)));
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
                if (state.Stack[^2].IsDynamic || state.Stack[^1].IsDynamic)
                {
                    EmitDynamicBinary(il, instruction.OpCode, state);
                }
                else if (instruction.OpCode == FletOpCode.Add &&
                    state.Stack[^2].IsString &&
                    state.Stack[^1].IsString)
                {
                    il.Emit(OpCodes.Call, typeof(string).GetMethod(
                        nameof(string.Concat),
                        [typeof(string), typeof(string)])!);
                }
                else
                {
                    EmitNumericBinary(il, instruction.OpCode, state, numericScratches);
                }
                break;
            case FletOpCode.Negate:
                if (state.Stack[^1].IsDynamic)
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.Negate)));
                else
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
                EmitTruthiness(il, state.Stack[^1]);
                EmitBooleanNot(il);
                break;
            case FletOpCode.ToBoolean:
                EmitTruthiness(il, state.Stack[^1]);
                break;
            case FletOpCode.Jump:
                // The merged state at the target may have widened its top to the dynamic representation; a
                // path arriving with a concrete type converts here, on its own edge. The lowerer only widens
                // in functions without exception regions, so this jump is never a stack-clearing `leave`
                // when a conversion is pending.
                EmitMergeConversion(il, function, instruction.Operand, state);
                il.Emit(
                    RequiresLeave(instructionIndex, instruction.Operand, exceptionRegions)
                        ? OpCodes.Leave
                        : OpCodes.Br,
                    GetLabel(instruction.Operand, entryPoint, labels));
                break;
            case FletOpCode.JumpIfFalse:
                EmitTruthiness(il, state.Stack[^1]);
                if (options.BudgetMode == FletIlBudgetMode.Safe && instruction.Operand <= instructionIndex)
                {
                    Label continueLabel = il.DefineLabel();
                    il.Emit(OpCodes.Brtrue, continueLabel);
                    EmitBudgetConsumption(il, budgetField!, instructionIndex - instruction.Operand + 1);
                    il.Emit(OpCodes.Br, GetLabel(instruction.Operand, entryPoint, labels));
                    il.MarkLabel(continueLabel);
                }
                else
                {
                    il.Emit(OpCodes.Brfalse, GetLabel(instruction.Operand, entryPoint, labels));
                }
                break;
            case FletOpCode.CallFlet:
                EmitFletCall(il, instruction, state, functions, methods, contextField);
                break;
            case FletOpCode.MakeRecord:
            case FletOpCode.CopyRecord:
            case FletOpCode.GetRecordField:
            case FletOpCode.UpdateRecordField:
                int recordId = instruction.OpCode is FletOpCode.GetRecordField or FletOpCode.UpdateRecordField
                    ? instruction.Operand2
                    : instruction.Operand;
                if (types?.GetRecord(recordId) is { } recordLayout)
                {
                    EmitTypedRecordOperation(il, instruction, state, recordLayout, contextField);
                    break;
                }
                state = BoxNominalOperands(il, instruction, state, force: true);
                EmitRecordOperation(il, instruction, state, contextField);
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.MakeClosure:
                EmitMakeClosure(il, instruction, function, locals, globalFields);
                break;
            case FletOpCode.CallValue:
                EmitFunctionValueCall(
                    il, instruction, state, GetNextStackType(function, instructionIndex), functions, methods, contextField);
                break;
            case FletOpCode.CallObjectMethod:
                if (TryEmitTypedMethodCall(il, instruction, state, GetNextStackType(function, instructionIndex),
                        functions, methods, contextField))
                {
                    break;
                }
                state = BoxNominalOperands(il, instruction, state, force: true);
                EmitObjectMethodCall(il, instruction, state);
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.CallNative:
                EmitNativeCall(il, instruction, state, hostField!, contextField);
                break;
            case FletOpCode.CallExtern:
                EmitExternCall(il, instruction, state, contextField);
                EmitConversion(il, TypedBytecodeLowerer.MapExternResult(module.Externs[instruction.Operand].ReturnType),
                    GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.CreateObject:
                if (GetNextStackType(function, instructionIndex).Nominal is IlStructLayout createdStruct)
                {
                    il.Emit(OpCodes.Call, createdStruct.NewMethod);
                    break;
                }
                if (GetNextStackType(function, instructionIndex).Nominal is IlClassLayout createdLayout)
                {
                    il.Emit(OpCodes.Ldsfld, _contextObjectField!);
                    il.Emit(OpCodes.Call, typeof(IlDynamicOperations.IlExecutionContext)
                        .GetMethod(nameof(IlDynamicOperations.IlExecutionContext.NextIdentity))!);
                    il.Emit(OpCodes.Newobj, createdLayout.Constructor);
                    break;
                }
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateObject)));
                break;
            case FletOpCode.MakeEnum:
                if (TryEmitTypedMakeEnum(il, instruction, state, contextField,
                        TypedBytecodeLowerer.IsEnumValue(GetNextStackType(function, instructionIndex))))
                    break;
                EmitMakeEnum(il, instruction, state, contextField, module);
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.GetEnumPayload when !GetNextStackType(function, instructionIndex).IsDynamic:
                EmitCheckedEnumPayload(il, instruction, state, GetNextStackType(function, instructionIndex),
                    module.Instructions[instructionIndex + 1], contextField);
                break;
            case FletOpCode.GetEnumPayload when TryEmitTypedEnumPayload(il, instruction, state):
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.GetEnumPayload:
                // The subject is already on the stack, so the index goes on top of it and the argument
                // order matches the helper: no stack swap, and nothing to get backwards.
                EmitConversion(il, state.Stack[^1], state.Stack[^1].Widen());
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetEnumPayload)));
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.IsEnumVariant when TryEmitTypedEnumTest(il, instruction, state, contextField):
                break;
            case FletOpCode.IsEnumVariant:
                EmitConversion(il, state.Stack[^1], state.Stack[^1].Widen());
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.IsEnumVariant)));
                break;
            case FletOpCode.GetObjectField:
                if (TryEmitTypedFieldRead(il, instruction, state, GetNextStackType(function, instructionIndex)))
                    break;
                state = BoxNominalOperands(il, instruction, state, force: true);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetObjectField)));
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.SetObjectField:
            case FletOpCode.InitializeObjectField:
                if (TryEmitTypedFieldStore(il, instruction, state, GetNextStackType(function, instructionIndex), contextField))
                    break;
                state = BoxNominalOperands(il, instruction, state, force: true);
                EmitObjectFieldStore(il, instruction, state, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.CreateList when instruction.Operand > 0 &&
                                             FletListForms.FromOperand(instruction.Operand2) is
                                                 FletListForm.General or FletListForm.Int64 &&
                                             state.Stack.Skip(state.Stack.Count - instruction.Operand).All(IsInt64):
                EmitIntegerArray(il, instruction.Operand);
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(long[]), typeof(int));
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.CreateIntegerList)));
                break;
            case FletOpCode.CreateList when FletListForms.FromOperand(instruction.Operand2) != FletListForm.General:
                // The form the list's static type asks for: a List<UInt8> starts as a byte array.
                EmitDynamicArray(il, state, instruction.Operand);
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(FletValue[]), typeof(int));
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.CreateListOfForm)));
                break;
            case FletOpCode.CreateList:
                EmitDynamicArray(il, state, instruction.Operand);
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(FletValue[]), typeof(int));
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateList)));
                break;
            case FletOpCode.AppendChildren:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.AppendChildren)));
                break;
            case FletOpCode.CreateFuture:
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateFuture)));
                break;
            case FletOpCode.CompletedFuture:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(instruction.Operand == 1 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CompletedFuture)));
                break;
            case FletOpCode.CompleteFuture:
                EmitDynamicArray(il, state, 2);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CompleteFuture)));
                break;
            case FletOpCode.FutureThen:
                EmitDynamicArray(il, state, 2);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.FutureThen)));
                break;
            case FletOpCode.CreateMap:
                EmitDynamicArray(il, state, instruction.Operand * 2);
                il.Emit(OpCodes.Ldsfld, contextField);
                EmitSwapTwo(il, typeof(FletValue[]), typeof(int));
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateMap)));
                break;
            case FletOpCode.CreateCollection when instruction.Operand2 == 1:
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateCollectionFrom)));
                break;
            case FletOpCode.CreateCollection:
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateCollection)));
                break;
            case FletOpCode.GetIndex:
                if (TryEmitCollectionGetIndex(il, state, GetNextStackType(function, instructionIndex)))
                    break;
                if (IsInt64(state.Stack[^1]) && IsInt64(GetNextStackType(function, instructionIndex)))
                {
                    il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.GetInt64)));
                    break;
                }
                if (IsInt64(state.Stack[^1]))
                {
                    il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.GetIndex)));
                }
                else
                {
                    EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetIndex)));
                }
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.SetIndex:
                EmitSetIndex(il, state, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.SliceList:
                EmitSlice(il, state, contextField);
                break;
            case FletOpCode.GetIterationVersion:
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.GetIterationVersion)));
                break;
            case FletOpCode.GetIterationCount:
                EmitConversion(il, state.Stack[^1], IntType());
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.GetIterationCount)));
                break;
            case FletOpCode.GetIterationItem:
                EmitIterationItem(il, state, IsInt64(GetNextStackType(function, instructionIndex)));
                if (!IsInt64(GetNextStackType(function, instructionIndex)))
                    EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.GetIterationValue:
                EmitIterationOperands(il, state);
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.GetIterationValue)));
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.CheckRangeStep:
                // A dynamic step and a numeric one take the same path: through Int, checked, and back.
                EmitConversion(il, state.Stack[^1], IntType());
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CheckRangeStep)));
                EmitConversion(il, IntType(), state.Stack[^1]);
                break;
            case FletOpCode.EnterTry:
            case FletOpCode.LeaveTry:
                break;
            case FletOpCode.LeaveCatch:
                ExceptionRegion catchRegion = exceptionRegions
                    .Where(region => instructionIndex >= region.CatchStart && instructionIndex < region.End)
                    .OrderByDescending(region => region.Start)
                    .First();
                il.Emit(OpCodes.Leave, GetLabel(catchRegion.End, entryPoint, labels));
                break;
            case FletOpCode.Throw:
                if (instruction.Operand == 1)
                {
                    // The exception of the catch this is in, thrown again from ordinary code (see the handler).
                    ExceptionRegion rethrown = exceptionRegions
                        .Where(region => instructionIndex >= region.CatchStart && instructionIndex < region.End)
                        .OrderByDescending(region => region.Start)
                        .First();
                    il.Emit(OpCodes.Ldsfld, contextField);
                    il.Emit(OpCodes.Ldloc, _caughtExceptions[rethrown]);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.PrepareRethrow)));
                    il.Emit(OpCodes.Throw);
                }
                else
                {
                    EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                    il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CreateThrownException)));
                    il.Emit(OpCodes.Throw);
                }
                break;
            case FletOpCode.GetNativeProperty:
                if (TryEmitCollectionProperty(il, instruction, state, GetNextStackType(function, instructionIndex), contextField))
                    break;
                if (TryEmitTypedStringProperty(il, instruction, state.Stack[^1],
                        GetNextStackType(function, instructionIndex), contextField))
                {
                    break;
                }
                // A typed String, Bool or number receiver is boxed into the Froglet value the member takes.
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                if (TryEmitIntrinsicProperty(il, instruction, GetNextStackType(function, instructionIndex), contextField) ||
                    TryEmitErrorProperty(il, instruction, GetNextStackType(function, instructionIndex), contextField))
                {
                    break;
                }
                EmitNativeProperty(il, instruction, contextField);
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.CallNativeMethod:
                if (TryEmitIntrinsicMethod(il, instruction, state, GetNextStackType(function, instructionIndex), contextField))
                    break;
                EmitNativeMethod(il, instruction, state, contextField);
                EmitConversion(il, IlValueType.Dynamic, GetNextStackType(function, instructionIndex));
                break;
            case FletOpCode.Return:
                if (IsProtected(instructionIndex, exceptionRegions))
                {
                    if (function.ReturnType.IsVoid)
                    {
                        il.Emit(OpCodes.Pop);
                    }
                    else
                    {
                        // The contract is not checked here: the virtual machine checks a return value
                        // after the call frame is gone, so a failure must not be caught by this function's
                        // own handler. The check waits for the shared exit below, outside every region —
                        // a numeric narrowing included, whose outcome is recorded here and raised there. A
                        // nominal result waits there as its dynamic form, since converting it is the check.
                        if (function.ReturnType.IsNominal)
                        {
                            EmitConversion(il, state.Stack[^1], state.Stack[^1].Widen());
                            if (!state.Stack[^1].Widen().IsDynamic)
                                EmitConversion(il, state.Stack[^1].Widen(), IlValueType.Dynamic);
                        }
                        else
                        {
                            EmitConversion(il, state.Stack[^1], function.ReturnType,
                                ReturnNarrowing(function, protectedReturnFailed));
                        }
                        il.Emit(OpCodes.Stloc, protectedReturn!);
                    }
                    il.Emit(OpCodes.Leave, protectedReturnTarget);
                }
                else
                {
                    if (function.ReturnType.IsVoid)
                    {
                        il.Emit(OpCodes.Pop);
                    }
                    else
                    {
                        EmitReturnConversion(il, function, state.Stack[^1], contextField);
                        EmitReturnContractCheck(il, function, contextField);
                    }
                    il.Emit(OpCodes.Ret);
                }
                break;
            case FletOpCode.Halt:
                il.Emit(OpCodes.Ret);
                break;
            default:
                throw new InvalidOperationException(
                    $"Typed IL lowering accepted unsupported opcode '{instruction.OpCode}'.");
        }
    }

    private ExceptionRegion[] FindExceptionRegions(TypedFunction function)
    {
        List<ExceptionRegion> regions = [];
        for (int index = function.Function.EntryPoint; index < function.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode != FletOpCode.EnterTry)
                continue;
            int catchStart = instruction.Operand;
            if (catchStart <= index || catchStart > function.EndPoint ||
                module.Instructions[catchStart - 1].OpCode != FletOpCode.Jump)
            {
                throw new InvalidOperationException("ENTER_TRY does not describe a structured exception region.");
            }
            int end = module.Instructions[catchStart - 1].Operand;
            regions.Add(new ExceptionRegion(index, catchStart, end, catchStart - 1));
        }
        return regions.ToArray();
    }

    /// <summary>
    /// The instructions that share a straight-line run with a later throw: no jump leaves the run and none lands
    /// inside it. The JIT compiles an ldstr in a block that ends in a throw to a helper that resolves the literal on
    /// every pass (CORINFO_HELP_STRCNS, most of the time of a script that throws often), so the string constants of
    /// these instructions are read from static fields instead (StringConstantField).
    /// </summary>
    private HashSet<int> FindThrowBlockInstructions(TypedFunction function)
    {
        int start = function.Function.EntryPoint;
        int end = function.EndPoint;
        HashSet<int> targets = [];
        for (int index = start; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is FletOpCode.Jump or FletOpCode.JumpIfFalse or FletOpCode.EnterTry)
                targets.Add(instruction.Operand);
        }
        HashSet<int> found = [];
        for (int index = start; index < end; index++)
        {
            if (module.Instructions[index].OpCode != FletOpCode.Throw)
                continue;
            for (int previous = index; previous >= start; previous--)
            {
                found.Add(previous);
                if (targets.Contains(previous) || previous == start ||
                    module.Instructions[previous - 1].OpCode is FletOpCode.Jump or FletOpCode.JumpIfFalse or
                        FletOpCode.Return or FletOpCode.Halt or FletOpCode.Throw or FletOpCode.EnterTry or
                        FletOpCode.LeaveTry or FletOpCode.LeaveCatch)
                {
                    break;
                }
            }
        }
        return found;
    }

    /// <summary>A static field of the module holding a string constant, set once the module type exists.</summary>
    private FieldBuilder StringConstantField(string text)
    {
        if (!_stringConstantFields.TryGetValue(text, out FieldBuilder? field))
        {
            field = _moduleTypeBuilder!.DefineField(
                $"String_{_stringConstantFields.Count}",
                typeof(string),
                FieldAttributes.Private | FieldAttributes.Static);
            _stringConstantFields.Add(text, field);
        }
        return field;
    }

    private static bool IsProtected(int instructionIndex, IReadOnlyList<ExceptionRegion> regions) =>
        regions.Any(region => instructionIndex > region.Start && instructionIndex < region.End);

    // The IL try block of a region is its try part alone (its catch body is ordinary code after the block): a jump out
    // of that part is a leave.
    private static bool RequiresLeave(
        int source,
        int target,
        IReadOnlyList<ExceptionRegion> regions) =>
        regions.Any(region => source > region.Start && source < region.CatchStart &&
            (target <= region.Start || target >= region.CatchStart));

    private readonly record struct ExceptionRegion(int Start, int CatchStart, int End, int TryExitJump);

    private Dictionary<ExceptionRegion, LocalBuilder> _caughtExceptions = [];

    private void EmitFletCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder contextField)
    {
        TypedFunction callee = functions[instruction.Operand];
        int argumentCount = callee.ParameterTypes.Length;
        int argumentStart = state.Stack.Count - argumentCount;
        if (RequiresCheckedArguments(callee, state, argumentStart))
        {
            EmitCheckedFletCall(il, instruction, state, callee, methods, contextField);
            return;
        }
        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        List<(LocalBuilder Reference, LocalBuilder Value)> writeBacks = [];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            IlValueType sourceType = state.Stack[argumentStart + index];
            IlValueType targetType = callee.ParameterTypes[index];
            if (sourceType.IsDynamicReference && targetType.IsManagedReference)
            {
                LocalBuilder reference = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, reference);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.LoadReference)));
                EmitConversion(il, IlValueType.Dynamic, targetType.ElementType);
                LocalBuilder value = il.DeclareLocal(ToSystemType(targetType.ElementType));
                il.Emit(OpCodes.Stloc, value);
                arguments[index] = value;
                writeBacks.Add((reference, value));
                continue;
            }
            if (targetType.IsNominalReference && sourceType.IsNominal)
            {
                // A struct method's receiver given as a value: a temporary whose address the callee takes.
                arguments[index] = il.DeclareLocal(ToSystemType(sourceType));
                il.Emit(OpCodes.Stloc, arguments[index]);
                continue;
            }
            EmitConversion(il, sourceType, targetType, index < callee.Function.Parameters.Count
                ? Narrowing.Parameter(
                    callee.Function.Parameters[index].Name,
                    callee.Function.Parameters[index].TypeName ?? targetType.DisplayName)
                : Narrowing.TypeContract);
            arguments[index] = il.DeclareLocal(ToSystemType(targetType));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        for (int index = 0; index < arguments.Length; index++)
        {
            if ((callee.ParameterTypes[index].IsManagedReference &&
                 state.Stack[argumentStart + index].IsDynamicReference) ||
                (callee.ParameterTypes[index].IsNominalReference && state.Stack[argumentStart + index].IsNominal))
            {
                il.Emit(OpCodes.Ldloca, arguments[index]);
            }
            else
            {
                il.Emit(OpCodes.Ldloc, arguments[index]);
            }
        }

        il.Emit(OpCodes.Call, methods[instruction.Operand]);
        LocalBuilder? returnValue = null;
        if (writeBacks.Count > 0 && !callee.ReturnType.IsVoid)
        {
            returnValue = il.DeclareLocal(ToSystemType(callee.ReturnType));
            il.Emit(OpCodes.Stloc, returnValue);
        }
        foreach ((LocalBuilder reference, LocalBuilder value) in writeBacks)
        {
            il.Emit(OpCodes.Ldsfld, contextField);
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Ldloc, value);
            EmitConversion(il, FromSystemType(value.LocalType), IlValueType.Dynamic);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.StoreReference)));
            il.Emit(OpCodes.Pop);
        }
        if (returnValue is not null)
            il.Emit(OpCodes.Ldloc, returnValue);
        if (callee.ReturnType.IsVoid)
            il.Emit(OpCodes.Ldnull);
    }

    private static void EmitReferenceStore(
        ILGenerator il,
        bool preserveValue,
        IlValueType targetType,
        IlValueType valueType)
    {
        EmitConversion(il, valueType, targetType);
        LocalBuilder value = il.DeclareLocal(ToSystemType(targetType));
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Stobj, ToSystemType(targetType));
        if (preserveValue)
            il.Emit(OpCodes.Ldloc, value);
    }

    private static void EmitDynamicReferenceStore(
        ILGenerator il,
        FieldBuilder contextField,
        bool preserveValue,
        IlValueType valueType,
        IlValueType targetType)
    {
        EmitConversion(il, valueType, targetType);
        EmitConversion(il, targetType, IlValueType.Dynamic);
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        LocalBuilder reference = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Stloc, reference);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, reference);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.StoreReference)));
        if (preserveValue)
            EmitConversion(il, IlValueType.Dynamic, targetType);
        else
            il.Emit(OpCodes.Pop);
    }

    private static void EmitDynamicBinary(ILGenerator il, FletOpCode opCode, FlowState state)
    {
        // Add, subtract and multiply of Ints answer inline when the dynamic side holds an Int.
        if (opCode is FletOpCode.Add or FletOpCode.Subtract or FletOpCode.Multiply)
        {
            IlValueType leftType = state.Stack[^2];
            IlValueType rightType = state.Stack[^1];
            string? fast = (IsInt64(leftType), leftType.IsDynamic, IsInt64(rightType), rightType.IsDynamic) switch
            {
                (true, _, _, true) => nameof(IlTypedOperations.BinaryIntDynamic),
                (_, true, true, _) => nameof(IlTypedOperations.BinaryDynamicInt),
                (_, true, _, true) => nameof(IlTypedOperations.BinaryDynamicDynamic),
                _ => null
            };
            if (fast is not null)
            {
                LocalBuilder rightValue = il.DeclareLocal(ToSystemType(rightType));
                il.Emit(OpCodes.Stloc, rightValue);
                LocalBuilder leftValue = il.DeclareLocal(ToSystemType(leftType));
                il.Emit(OpCodes.Stloc, leftValue);
                il.Emit(OpCodes.Ldc_I4, (int)opCode);
                il.Emit(OpCodes.Ldloc, leftValue);
                il.Emit(OpCodes.Ldloc, rightValue);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(fast));
                return;
            }
        }

        LocalBuilder right = il.DeclareLocal(typeof(FletValue));
        EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
        il.Emit(OpCodes.Stloc, right);
        EmitConversion(il, state.Stack[^2], IlValueType.Dynamic);
        il.Emit(OpCodes.Ldc_I4, (int)opCode);
        EmitSwapTwo(il, typeof(FletValue), typeof(int));
        il.Emit(OpCodes.Ldloc, right);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.Binary)));
    }

    private static void EmitObjectFieldStore(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType resultType)
    {
        EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, value);
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
        il.Emit(instruction.OpCode == FletOpCode.InitializeObjectField ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.SetObjectField)));
        EmitConversion(il, IlValueType.Dynamic, resultType);
    }

    /// <summary>
    /// An indexed store: the receiver, the index and the value go straight to the store, an Int index to the
    /// list fast path. Packing the three into an array first, as this used to, allocated on every store.
    /// </summary>
    private static void EmitSetIndex(ILGenerator il, FlowState state, IlValueType resultType)
    {
        if (TryEmitCollectionSetIndex(il, state, resultType))
            return;
        if (IsInt64(state.Stack[^1]) && IsInt64(state.Stack[^2]) && IsInt64(resultType))
        {
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.SetInt64)));
            return;
        }
        EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, value);
        if (IsInt64(state.Stack[^2]))
        {
            il.Emit(OpCodes.Ldloc, value);
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.SetIndex)));
        }
        else
        {
            EmitConversion(il, state.Stack[^2], IlValueType.Dynamic);
            il.Emit(OpCodes.Ldloc, value);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.SetIndex)));
        }
        EmitConversion(il, IlValueType.Dynamic, resultType);
    }

    private static bool IsInt64(IlValueType type) =>
        type.IsNumeric && type.NumericType!.ClrType == typeof(long);

    private static void EmitSlice(ILGenerator il, FlowState state, FieldBuilder contextField)
    {
        if (IsInt64(state.Stack[^3]) && IsInt64(state.Stack[^2]) && state.Stack[^1].IsNull)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldsfld, contextField);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.SliceListRange)));
            return;
        }
        LocalBuilder[] parts = new LocalBuilder[3];
        for (int index = 2; index >= 0; index--)
        {
            EmitConversion(il, state.Stack[state.Stack.Count - 3 + index], IlValueType.Dynamic);
            parts[index] = il.DeclareLocal(typeof(FletValue));
            il.Emit(OpCodes.Stloc, parts[index]);
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder part in parts)
            il.Emit(OpCodes.Ldloc, part);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.SliceList)));
    }

    private static void EmitIterationItem(ILGenerator il, FlowState state, bool asInt64)
    {
        EmitIterationOperands(il, state);
        il.Emit(OpCodes.Call, IlCollectionOperations.Method(asInt64
            ? nameof(IlCollectionOperations.GetIterationInt64)
            : nameof(IlCollectionOperations.GetIterationItem)));
    }

    // The collection, then the index and the version as longs, whatever form they had on the stack.
    private static void EmitIterationOperands(ILGenerator il, FlowState state)
    {
        EmitConversion(il, state.Stack[^1], IntType());
        LocalBuilder version = il.DeclareLocal(typeof(long));
        il.Emit(OpCodes.Stloc, version);
        EmitConversion(il, state.Stack[^2], IntType());
        LocalBuilder index = il.DeclareLocal(typeof(long));
        il.Emit(OpCodes.Stloc, index);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldloc, version);
    }

    private void EmitNativeProperty(ILGenerator il, Instruction instruction, FieldBuilder contextField)
    {
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
        EmitSourceLocation(il, instruction);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetNativeProperty)));
    }

    private void EmitNativeMethod(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField)
    {
        string memberName = module.Constants[instruction.Operand].AsString();
        NativeMemberDescriptor? descriptor = host?.GetMemberCandidates(memberName)
            .Where(candidate => candidate.Kind == NativeMemberKind.Method &&
                instruction.Operand2 >= candidate.MinimumArguments &&
                instruction.Operand2 <= candidate.MaximumArguments)
            .FirstOrDefault(candidate => candidate.Parameters.Any(parameter => parameter.IsReference));
        if (descriptor is not null)
        {
            EmitNativeMethodWithReferences(il, instruction, state, contextField, descriptor);
            return;
        }

        IlValueType receiverType = state.Stack[state.Stack.Count - instruction.Operand2 - 1];
        if (instruction.Operand2 <= 3)
        {
            // Up to three arguments (sprite.move(dx, dy), every frame for every sprite): passed as they are and laid
            // out in a buffer the context keeps, instead of two arrays allocated for each call (FL6).
            int count = instruction.Operand2;
            int start = state.Stack.Count - count;
            LocalBuilder[] values = new LocalBuilder[count];
            for (int index = count - 1; index >= 0; index--)
            {
                EmitConversion(il, state.Stack[start + index], IlValueType.Dynamic);
                values[index] = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, values[index]);
            }
            LocalBuilder directReceiver = il.DeclareLocal(typeof(FletValue));
            EmitConversion(il, receiverType, IlValueType.Dynamic);
            il.Emit(OpCodes.Stloc, directReceiver);
            il.Emit(OpCodes.Ldsfld, contextField);
            il.Emit(OpCodes.Ldloc, directReceiver);
            il.Emit(OpCodes.Ldstr, memberName);
            foreach (LocalBuilder value in values)
                il.Emit(OpCodes.Ldloc, value);
            EmitSourceLocation(il, instruction);
            il.Emit(OpCodes.Call, DynamicMethod("CallNativeMethod" + count));
            return;
        }
        EmitDynamicArray(il, state, instruction.Operand2);
        LocalBuilder arguments = il.DeclareLocal(typeof(FletValue[]));
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, arguments);
        EmitConversion(il, receiverType, IlValueType.Dynamic);
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
        il.Emit(OpCodes.Ldloc, arguments);
        EmitSourceLocation(il, instruction);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallNativeMethod)));
    }

    private void EmitNativeMethodWithReferences(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField,
        NativeMemberDescriptor descriptor)
    {
        int argumentCount = instruction.Operand2;
        int argumentStart = state.Stack.Count - argumentCount;
        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        List<(LocalBuilder Reference, LocalBuilder Cell, IlValueType Element, LocalBuilder OwnsCell)> writeBacks = [];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            IlValueType argumentType = state.Stack[argumentStart + index];
            bool isReference = index < descriptor.Parameters.Count && descriptor.Parameters[index].IsReference;
            if (isReference && argumentType.IsManagedReference)
            {
                LocalBuilder reference = il.DeclareLocal(argumentType.ClrType);
                il.Emit(OpCodes.Stloc, reference);
                LocalBuilder cell = il.DeclareLocal(typeof(FletReferenceCell));
                LocalBuilder ownsCell = il.DeclareLocal(typeof(bool));
                Label cellReady = il.DefineLabel();
                foreach (var previous in writeBacks.Where(item => item.Element == argumentType.ElementType))
                {
                    Label nextCandidate = il.DefineLabel();
                    il.Emit(OpCodes.Ldloc, reference);
                    il.Emit(OpCodes.Ldloc, previous.Reference);
                    il.Emit(
                        OpCodes.Call,
                        typeof(IlNativeCallOperations)
                            .GetMethod(nameof(IlNativeCallOperations.AreManagedReferencesSame))!
                            .MakeGenericMethod(argumentType.ElementType.ClrType));
                    il.Emit(OpCodes.Brfalse, nextCandidate);
                    il.Emit(OpCodes.Ldloc, previous.Cell);
                    il.Emit(OpCodes.Stloc, cell);
                    il.Emit(OpCodes.Ldc_I4_0);
                    il.Emit(OpCodes.Stloc, ownsCell);
                    il.Emit(OpCodes.Br, cellReady);
                    il.MarkLabel(nextCandidate);
                }
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Ldobj, argumentType.ElementType.ClrType);
                EmitConversion(il, argumentType.ElementType, IlValueType.Dynamic);
                il.Emit(OpCodes.Newobj, typeof(FletReferenceCell).GetConstructor(new[] { typeof(FletValue) })!);
                il.Emit(OpCodes.Stloc, cell);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Stloc, ownsCell);
                il.MarkLabel(cellReady);
                il.Emit(OpCodes.Ldloc, cell);
                il.Emit(OpCodes.Call, typeof(FletValue).GetMethod(nameof(FletValue.FromReferenceCell))!);
                LocalBuilder bridgedReference = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, bridgedReference);
                arguments[index] = bridgedReference;
                writeBacks.Add((reference, cell, argumentType.ElementType, ownsCell));
                continue;
            }

            LocalBuilder argument = il.DeclareLocal(typeof(FletValue));
            if (!argumentType.IsDynamicReference)
                EmitConversion(il, argumentType, IlValueType.Dynamic);
            il.Emit(OpCodes.Stloc, argument);
            arguments[index] = argument;
        }

        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        IlValueType receiverType = state.Stack[argumentStart - 1];
        EmitConversion(il, receiverType, IlValueType.Dynamic);
        il.Emit(OpCodes.Stloc, receiver);
        LocalBuilder argumentArray = il.DeclareLocal(typeof(FletValue[]));
        il.Emit(OpCodes.Ldc_I4, argumentCount);
        il.Emit(OpCodes.Newarr, typeof(FletValue));
        il.Emit(OpCodes.Stloc, argumentArray);
        for (int index = 0; index < arguments.Length; index++)
        {
            il.Emit(OpCodes.Ldloc, argumentArray);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, arguments[index]);
            il.Emit(OpCodes.Stelem, typeof(FletValue));
        }

        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
        il.Emit(OpCodes.Ldloc, argumentArray);
        EmitSourceLocation(il, instruction);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallNativeMethod)));
        LocalBuilder result = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, result);

        foreach ((LocalBuilder reference, LocalBuilder cell, IlValueType element, LocalBuilder ownsCell) in writeBacks)
        {
            Label skipWriteBack = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, ownsCell);
            il.Emit(OpCodes.Brfalse, skipWriteBack);
            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Ldloc, cell);
            il.Emit(OpCodes.Callvirt, typeof(FletReferenceCell).GetProperty(nameof(FletReferenceCell.Value))!
                .GetMethod!);
            EmitConversion(il, IlValueType.Dynamic, element);
            il.Emit(OpCodes.Stobj, element.ClrType);
            il.MarkLabel(skipWriteBack);
        }
        il.Emit(OpCodes.Ldloc, result);
    }

    /// <summary>
    /// Builds an enum value. The payload, if any, is gathered into an array first, so a data-carrying
    /// variant takes the same path as one without a payload.
    /// </summary>
    private static void EmitMakeEnum(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField,
        BytecodeModule module)
    {
        int payloadCount = module.Enums[instruction.Operand].Variants[instruction.Operand2].PayloadTypes.Count;
        EmitDynamicArray(il, state, payloadCount);
        LocalBuilder payload = il.DeclareLocal(typeof(FletValue[]));
        il.Emit(OpCodes.Stloc, payload);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
        il.Emit(OpCodes.Ldloc, payload);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeEnum)));
    }

    /// <summary>
    /// The four record operations. Each one hands the runtime helper what the virtual machine would have on
    /// its stack, in the same order, and the helper applies the same checks.
    /// </summary>
    private static void EmitRecordOperation(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField)
    {
        switch (instruction.OpCode)
        {
            case FletOpCode.MakeRecord:
            {
                EmitDynamicArray(il, state, instruction.Operand2);
                LocalBuilder fields = il.DeclareLocal(typeof(FletValue[]));
                il.Emit(OpCodes.Stloc, fields);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldloc, fields);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeRecord)));
                return;
            }
            case FletOpCode.CopyRecord:
            {
                LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, receiver);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldloc, receiver);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CopyRecord)));
                return;
            }
            case FletOpCode.GetRecordField:
            {
                LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, receiver);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldloc, receiver);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.GetRecordField)));
                return;
            }
            default:
            {
                // The updated value may still carry a concrete IL type, so it is widened before it crosses
                // into the helper; the receiver is already dynamic by the lowerer's own rule.
                EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
                LocalBuilder value = il.DeclareLocal(typeof(FletValue));
                LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, value);
                il.Emit(OpCodes.Stloc, receiver);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand2);
                il.Emit(OpCodes.Ldc_I4, instruction.Operand);
                il.Emit(OpCodes.Ldloc, receiver);
                il.Emit(OpCodes.Ldloc, value);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.UpdateRecordField)));
                return;
            }
        }
    }

    /// <summary>
    /// Calls a function value and converts its result to <paramref name="resultType"/>. A value this module built
    /// from a function whose parameters take the arguments as they are is called directly, by its id: the method
    /// <see cref="IlDynamicOperations.IlExecutionContext.CallFunctionValue"/> would reach, with the arguments and the
    /// result converted as it converts them. Anything else goes through that helper, which refuses a value that
    /// does not belong to this module.
    /// </summary>
    private void EmitFunctionValueCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType resultType,
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods,
        FieldBuilder contextField)
    {
        int count = instruction.Operand2;
        int start = state.Stack.Count - count;
        IlValueType[] argumentTypes = state.Stack.Skip(start).Take(count).ToArray();
        List<int> candidates = ClosureTargets(functions, methods)
            .Where(functionId => TakesArgumentsDirectly(functions[functionId], argumentTypes))
            .Take(MaximumDirectValueCalls)
            .ToList();
        if (candidates.Count == 0)
        {
            EmitDynamicArray(il, state, count);
            LocalBuilder arguments = il.DeclareLocal(typeof(FletValue[]));
            LocalBuilder target = il.DeclareLocal(typeof(FletValue));
            il.Emit(OpCodes.Stloc, arguments);
            il.Emit(OpCodes.Stloc, target);
            EmitGeneralValueCall(il, target, arguments, contextField);
            EmitConversion(il, IlValueType.Dynamic, resultType);
            return;
        }

        LocalBuilder[] typedArguments = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            typedArguments[index] = il.DeclareLocal(ToSystemType(argumentTypes[index]));
            il.Emit(OpCodes.Stloc, typedArguments[index]);
        }
        LocalBuilder callee = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, callee);
        LocalBuilder functionId = il.DeclareLocal(typeof(int));
        il.Emit(OpCodes.Ldloc, callee);
        il.Emit(OpCodes.Ldsfld, FunctionsField());
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.OwnFunctionId)));
        il.Emit(OpCodes.Stloc, functionId);
        Label general = il.DefineLabel();
        Label done = il.DefineLabel();
        Label[] cases = candidates.Select(_ => il.DefineLabel()).ToArray();
        for (int index = 0; index < candidates.Count; index++)
        {
            il.Emit(OpCodes.Ldloc, functionId);
            il.Emit(OpCodes.Ldc_I4, candidates[index]);
            il.Emit(OpCodes.Beq, cases[index]);
        }
        il.Emit(OpCodes.Br, general);
        for (int index = 0; index < candidates.Count; index++)
        {
            il.MarkLabel(cases[index]);
            TypedFunction candidate = functions[candidates[index]];
            for (int argument = 0; argument < count; argument++)
            {
                il.Emit(OpCodes.Ldloc, typedArguments[argument]);
                if (candidate.ParameterTypes[argument].IsDynamic)
                    EmitConversion(il, argumentTypes[argument], IlValueType.Dynamic);
            }
            if (candidate.Function.Captures.Count != 0)
            {
                il.Emit(OpCodes.Ldloc, callee);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.ClosureCells)));
            }
            il.Emit(OpCodes.Call, methods[candidates[index]]);
            // The result as CallFunctionValue hands it back (a FletValue), then as the call site wants it; a result
            // of the very type wanted is the same value either way.
            if (candidate.ReturnType.IsVoid)
                il.Emit(OpCodes.Call, typeof(FletValue).GetProperty(nameof(FletValue.Null))!.GetMethod!);
            else if (candidate.ReturnType != resultType)
                EmitConversion(il, candidate.ReturnType, IlValueType.Dynamic);
            if (candidate.ReturnType != resultType)
                EmitConversion(il, IlValueType.Dynamic, resultType);
            il.Emit(OpCodes.Br, done);
        }

        il.MarkLabel(general);
        il.Emit(OpCodes.Ldc_I4, count);
        il.Emit(OpCodes.Newarr, typeof(FletValue));
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, typedArguments[index]);
            EmitConversion(il, argumentTypes[index], IlValueType.Dynamic);
            il.Emit(OpCodes.Stelem, typeof(FletValue));
        }
        LocalBuilder argumentArray = il.DeclareLocal(typeof(FletValue[]));
        il.Emit(OpCodes.Stloc, argumentArray);
        EmitGeneralValueCall(il, callee, argumentArray, contextField);
        EmitConversion(il, IlValueType.Dynamic, resultType);
        il.MarkLabel(done);
    }

    private static void EmitGeneralValueCall(
        ILGenerator il,
        LocalBuilder target,
        LocalBuilder arguments,
        FieldBuilder contextField)
    {
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldloc, target);
        il.Emit(OpCodes.Ldloc, arguments);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallFunctionValue)));
    }

    /// <summary>The most functions one call site of a function value tests for before the general path.</summary>
    private const int MaximumDirectValueCalls = 8;

    private List<int>? _closureTargets;

    /// <summary>
    /// The functions this module builds function values of (MakeClosure) that a call site may call by id: emitted
    /// here, with a uniform signature (no generated type, no reference parameter) and a parameter per argument, as
    /// <see cref="IlDynamicOperations.IlExecutionContext.CallFunctionValue"/> requires to call one without reflection.
    /// </summary>
    private List<int> ClosureTargets(
        IReadOnlyDictionary<int, TypedFunction> functions,
        IReadOnlyDictionary<int, MethodBuilder> methods) =>
        _closureTargets ??= module.Instructions
            .Where(instruction => instruction.OpCode == FletOpCode.MakeClosure)
            .Select(instruction => instruction.Operand)
            .Distinct()
            .Where(functionId => functions.TryGetValue(functionId, out TypedFunction? target) &&
                methods.ContainsKey(functionId) &&
                !HasNominalSignature(target) &&
                target.ParameterTypes.Length == target.Function.ParameterCount &&
                target.ParameterTypes.All(type => !type.IsReference) &&
                IsDirectValueType(target.ReturnType, allowVoid: true))
            .Order()
            .ToList();

    /// <summary>
    /// Whether each argument reaches <paramref name="target"/>'s parameter as CallFunctionValue would hand it over
    /// without a conversion that could fail: as a FletValue to a dynamic parameter, or as the very type of a
    /// parameter whose round trip through a FletValue gives the argument back.
    /// </summary>
    private static bool TakesArgumentsDirectly(TypedFunction target, IlValueType[] argumentTypes)
    {
        if (target.ParameterTypes.Length != argumentTypes.Length)
            return false;
        for (int index = 0; index < argumentTypes.Length; index++)
        {
            IlValueType parameter = target.ParameterTypes[index];
            IlValueType argument = argumentTypes[index];
            if (argument.IsReference || !IsDirectValueType(parameter, allowVoid: false))
                return false;
            if (parameter.IsDynamic)
                continue;
            bool same = argument.IsNumeric
                ? parameter.IsNumeric && parameter.NumericType == argument.NumericType
                : argument.ClrType == parameter.ClrType && (argument.IsBoolean || argument.IsString);
            if (!same)
                return false;
        }
        return true;
    }

    /// <summary>A parameter or result type a direct call passes as CallFunctionValue converts it, failures included.</summary>
    private static bool IsDirectValueType(IlValueType type, bool allowVoid) =>
        (allowVoid && type.IsVoid) ||
        type.IsBoolean ||
        type.IsString ||
        (type.IsDynamic && type.Nominal is null) ||
        (type.IsNumeric && type.ClrType != typeof(ulong));

    private FieldBuilder? _functionsField;

    /// <summary>The module's functions by id, the table OwnFunctionId compares a function value with.</summary>
    private FieldBuilder FunctionsField() =>
        _functionsField ??= _moduleTypeBuilder!.DefineField(
            "Functions", typeof(FletFunction[]), FieldAttributes.Private | FieldAttributes.Static);

    private void EmitObjectMethodCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state)
    {
        EmitDynamicArray(il, state, instruction.Operand2);
        LocalBuilder arguments = il.DeclareLocal(typeof(FletValue[]));
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, arguments);
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Ldstr, module.Constants[instruction.Operand].AsString());
        il.Emit(OpCodes.Ldloc, arguments);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallObjectMethod)));
    }

    private void EmitSourceLocation(ILGenerator il, Instruction instruction)
    {
        il.Emit(OpCodes.Ldstr, module.Sources[instruction.SourceIndex].FilePath);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Start);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Length);
    }

    /// <summary>Gathers the Ints on top of the stack into a <c>long[]</c>, the first one at index 0.</summary>
    private static void EmitIntegerArray(ILGenerator il, int count)
    {
        LocalBuilder[] values = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            values[index] = il.DeclareLocal(typeof(long));
            il.Emit(OpCodes.Stloc, values[index]);
        }
        il.Emit(OpCodes.Ldc_I4, count);
        il.Emit(OpCodes.Newarr, typeof(long));
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, values[index]);
            il.Emit(OpCodes.Stelem_I8);
        }
    }

    private static void EmitDynamicArray(ILGenerator il, FlowState state, int count)
    {
        int start = state.Stack.Count - count;
        LocalBuilder[] values = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            EmitConversion(il, state.Stack[start + index], IlValueType.Dynamic);
            values[index] = il.DeclareLocal(typeof(FletValue));
            il.Emit(OpCodes.Stloc, values[index]);
        }
        il.Emit(OpCodes.Ldc_I4, count);
        il.Emit(OpCodes.Newarr, typeof(FletValue));
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, values[index]);
            il.Emit(OpCodes.Stelem, typeof(FletValue));
        }
    }

    private static void EmitSwapTwo(ILGenerator il, Type firstType, Type secondType)
    {
        LocalBuilder second = il.DeclareLocal(secondType);
        LocalBuilder first = il.DeclareLocal(firstType);
        il.Emit(OpCodes.Stloc, second);
        il.Emit(OpCodes.Stloc, first);
        il.Emit(OpCodes.Ldloc, second);
        il.Emit(OpCodes.Ldloc, first);
    }

    /// <summary>
    /// Calls an extern. A signature of scalars is called directly — every argument converted to its exact C
    /// type and the address passed to <c>calli unmanaged cdecl</c>, which is what a C#
    /// <c>delegate* unmanaged[Cdecl]</c> call compiles to — so a typed function calling <c>cos</c> pays for
    /// the call and nothing else. A signature with a list or a record goes through the virtual machine's
    /// marshalling, which copies a list into a native buffer and back and lays a record out as its C struct;
    /// it is shared rather than repeated so the two backends cannot disagree on what either looks like natively.
    /// </summary>
    private void EmitExternCall(ILGenerator il, Instruction instruction, FlowState state, FieldBuilder contextField)
    {
        FletExternFunction declaration = module.Externs[instruction.Operand];
        int count = instruction.Operand2;
        int start = state.Stack.Count - count;
        if (declaration.Parameters.Any(parameter => parameter.IsReference))
        {
            EmitExternCallWithReferences(il, instruction, state, contextField, declaration);
            return;
        }
        if (declaration.Parameters.Any(parameter => !parameter.IsPlainScalar) ||
            !declaration.ReturnType.IsPlainScalar)
        {
            EmitDynamicArray(il, state, count);
            LocalBuilder arguments = il.DeclareLocal(typeof(FletValue[]));
            il.Emit(OpCodes.Stloc, arguments);
            il.Emit(OpCodes.Ldsfld, contextField);
            il.Emit(OpCodes.Ldc_I4, instruction.Operand);
            il.Emit(OpCodes.Ldloc, arguments);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallExtern)));
            EmitConversion(il, IlValueType.Dynamic, TypedBytecodeLowerer.MapExternResult(declaration.ReturnType));
            return;
        }

        LocalBuilder[] spilled = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            spilled[index] = il.DeclareLocal(ToSystemType(state.Stack[start + index]));
            il.Emit(OpCodes.Stloc, spilled[index]);
        }
        Type[] parameterTypes = new Type[count];
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Ldloc, spilled[index]);
            FletExternType parameter = declaration.Parameters[index];
            // A Bool on the evaluation stack is 0 or 1, which is exactly the one byte C expects.
            EmitConversion(il, state.Stack[start + index], TypedBytecodeLowerer.MapExternResult(parameter));
            parameterTypes[index] = parameter.ClrScalarType;
        }

        FieldBuilder addressField = _externAddressFields[instruction.Operand];
        Label resolved = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, addressField);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brtrue, resolved);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.ResolveExtern)));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stsfld, addressField);
        il.MarkLabel(resolved);
        il.EmitCalli(
            OpCodes.Calli,
            System.Runtime.InteropServices.CallingConvention.Cdecl,
            declaration.ReturnType.ClrScalarType,
            parameterTypes);

        switch (declaration.ReturnType.Scalar)
        {
            case FletExternScalar.Void:
                il.Emit(OpCodes.Ldnull);
                break;
            case FletExternScalar.Bool:
                // C promises 0 or 1; any non-zero byte is read as true, as the virtual machine reads it.
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Cgt_Un);
                break;
        }
    }

    /// <summary>
    /// An extern with <c>ref</c> parameters, through the shared marshalling: each managed reference is kept in a
    /// local, the variable's value goes into the argument array, and what the library left in a scalar or a
    /// pointer comes back in the same slot, stored through the reference once the call has returned — as the
    /// virtual machine stores it. A ref list is the list itself: its elements are written back into it.
    /// </summary>
    private static void EmitExternCallWithReferences(ILGenerator il, Instruction instruction, FlowState state,
        FieldBuilder contextField, FletExternFunction declaration)
    {
        int count = instruction.Operand2;
        int start = state.Stack.Count - count;
        LocalBuilder[] spilled = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            spilled[index] = il.DeclareLocal(state.Stack[start + index].ClrType);
            il.Emit(OpCodes.Stloc, spilled[index]);
        }

        LocalBuilder arguments = il.DeclareLocal(typeof(FletValue[]));
        il.Emit(OpCodes.Ldc_I4, count);
        il.Emit(OpCodes.Newarr, typeof(FletValue));
        il.Emit(OpCodes.Stloc, arguments);
        for (int index = 0; index < count; index++)
        {
            IlValueType type = state.Stack[start + index];
            il.Emit(OpCodes.Ldloc, arguments);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, spilled[index]);
            if (declaration.Parameters[index].IsReference)
            {
                il.Emit(OpCodes.Ldobj, type.ElementType.ClrType);
                EmitConversion(il, type.ElementType, IlValueType.Dynamic);
            }
            else
            {
                EmitConversion(il, type, IlValueType.Dynamic);
            }
            il.Emit(OpCodes.Stelem, typeof(FletValue));
        }

        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldloc, arguments);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CallExternWithReferences)));
        LocalBuilder result = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, result);

        for (int index = 0; index < count; index++)
        {
            if (declaration.Parameters[index] is not { IsReference: true, IsList: false })
                continue;
            IlValueType element = state.Stack[start + index].ElementType;
            il.Emit(OpCodes.Ldloc, spilled[index]);
            il.Emit(OpCodes.Ldloc, arguments);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldelem, typeof(FletValue));
            EmitConversion(il, IlValueType.Dynamic, element);
            il.Emit(OpCodes.Stobj, element.ClrType);
        }

        il.Emit(OpCodes.Ldloc, result);
        EmitConversion(il, IlValueType.Dynamic, TypedBytecodeLowerer.MapExternResult(declaration.ReturnType));
    }

    private void EmitNativeCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder hostField,
        FieldBuilder contextField)
    {
        NativeFunctionDescriptor descriptor = host!.GetFunction(instruction.Operand);
        if (descriptor.StandardFunction != FletStandardFunction.None &&
            TryEmitStandardCall(il, instruction, state, contextField, descriptor))
        {
            return;
        }
        if (TryEmitTypedStringify(il, instruction, state, descriptor))
            return;
        if (descriptor.Parameters.Any(parameter => parameter.IsReference))
        {
            EmitNativeCallWithReferences(il, instruction, state, hostField, contextField, descriptor);
            return;
        }
        if (instruction.Operand2 is >= 0 and <= IlNativeCallOperations.DirectArgumentLimit &&
            TypedBytecodeLowerer.TryMapType(descriptor.ReturnTypeName, out IlValueType directReturn) &&
            (directReturn.IsVoid || directReturn.IsDynamic || directReturn.IsBoolean || directReturn.IsString ||
             (directReturn.IsNumeric && directReturn.NumericType!.BitWidth == 64)))
        {
            EmitDirectNativeCall(il, instruction, state, hostField, directReturn);
            return;
        }
        int argumentCount = instruction.Operand2;
        int argumentStart = state.Stack.Count - argumentCount;
        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            IlValueType argumentType = state.Stack[argumentStart + index];
            arguments[index] = EmitBoxedArgument(il, argumentType);
        }

        EmitBoxedNativeInvoke(il, instruction, hostField, descriptor, arguments);

        TypedBytecodeLowerer.TryMapType(descriptor.ReturnTypeName, out IlValueType returnType);
        if (returnType.IsVoid)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldnull);
        }
        else if (returnType.ClrType.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, returnType.ClrType);
        }
        else
        {
            il.Emit(OpCodes.Castclass, returnType.ClrType);
        }
    }

    /// <summary>The value on top of the stack, boxed into a new object local.</summary>
    private static LocalBuilder EmitBoxedArgument(ILGenerator il, IlValueType argumentType)
    {
        LocalBuilder boxedArgument = il.DeclareLocal(typeof(object));
        if (argumentType.ClrType.IsValueType)
            il.Emit(OpCodes.Box, argumentType.ClrType);
        il.Emit(OpCodes.Stloc, boxedArgument);
        return boxedArgument;
    }

    /// <summary>
    /// A call through <see cref="IlNativeCallOperations.Invoke"/>: the boxed <paramref name="arguments"/> in an
    /// object array, the call site, and the result as an object left on the stack.
    /// </summary>
    private void EmitBoxedNativeInvoke(
        ILGenerator il,
        Instruction instruction,
        FieldBuilder hostField,
        NativeFunctionDescriptor descriptor,
        LocalBuilder[] arguments)
    {
        LocalBuilder argumentArray = il.DeclareLocal(typeof(object[]));
        il.Emit(OpCodes.Ldc_I4, arguments.Length);
        il.Emit(OpCodes.Newarr, typeof(object));
        il.Emit(OpCodes.Stloc, argumentArray);
        for (int index = 0; index < arguments.Length; index++)
        {
            il.Emit(OpCodes.Ldloc, argumentArray);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldloc, arguments[index]);
            il.Emit(OpCodes.Stelem_Ref);
        }

        il.Emit(OpCodes.Ldsfld, hostField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldstr, module.Sources[instruction.SourceIndex].FilePath);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Start);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Length);
        il.Emit(OpCodes.Ldstr, descriptor.ReturnTypeName ?? FletTypeFacts.Any);
        il.Emit(OpCodes.Ldloc, argumentArray);
        il.Emit(OpCodes.Ldsfld, _contextObjectField!);
        il.Emit(OpCodes.Call, typeof(IlNativeCallOperations).GetMethod(nameof(IlNativeCallOperations.Invoke))!);
    }

    /// <summary>
    /// A native function of one to three arguments called through a stack buffer instead of an object array:
    /// each argument boxed into a Froglet value as <see cref="IlNativeCallOperations.ToFletValue"/> would, and
    /// the result converted as <see cref="IlNativeCallOperations.ToClrValue"/> would.
    /// </summary>
    private void EmitDirectNativeCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder hostField,
        IlValueType returnType)
    {
        int count = instruction.Operand2;
        int start = state.Stack.Count - count;
        LocalBuilder[] arguments = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            EmitConversion(il, state.Stack[start + index], IlValueType.Dynamic);
            arguments[index] = il.DeclareLocal(typeof(FletValue));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        il.Emit(OpCodes.Ldsfld, hostField);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldstr, module.Sources[instruction.SourceIndex].FilePath);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Start);
        il.Emit(OpCodes.Ldc_I4, instruction.Span.Length);
        foreach (LocalBuilder argument in arguments)
            il.Emit(OpCodes.Ldloc, argument);
        il.Emit(OpCodes.Ldsfld, _contextObjectField!);
        il.Emit(OpCodes.Call, typeof(IlNativeCallOperations).GetMethod($"Invoke{count}")!);
        if (returnType.IsVoid)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldnull);
            return;
        }
        EmitConversion(il, IlValueType.Dynamic, returnType);
    }

    private void EmitNativeCallWithReferences(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder hostField,
        FieldBuilder contextField,
        NativeFunctionDescriptor descriptor)
    {
        int argumentCount = instruction.Operand2;
        int argumentStart = state.Stack.Count - argumentCount;
        LocalBuilder[] arguments = new LocalBuilder[argumentCount];
        List<(
            LocalBuilder Reference,
            LocalBuilder Cell,
            IlValueType Element,
            bool IsDynamic,
            LocalBuilder OwnsCell)> writeBacks = [];
        for (int index = argumentCount - 1; index >= 0; index--)
        {
            IlValueType argumentType = state.Stack[argumentStart + index];
            bool isReference = index < descriptor.Parameters.Count && descriptor.Parameters[index].IsReference;
            if (!isReference)
            {
                arguments[index] = EmitBoxedArgument(il, argumentType);
                continue;
            }

            LocalBuilder reference = il.DeclareLocal(argumentType.ClrType);
            il.Emit(OpCodes.Stloc, reference);
            LocalBuilder cell = il.DeclareLocal(typeof(FletReferenceCell));
            LocalBuilder ownsCell = il.DeclareLocal(typeof(bool));
            Label cellReady = il.DefineLabel();
            foreach (var previous in writeBacks.Where(item =>
                         item.IsDynamic == argumentType.IsDynamicReference &&
                         item.Element == argumentType.ElementType))
            {
                Label nextCandidate = il.DefineLabel();
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Ldloc, previous.Reference);
                if (argumentType.IsDynamicReference)
                {
                    il.Emit(
                        OpCodes.Call,
                        typeof(IlNativeCallOperations)
                            .GetMethod(nameof(IlNativeCallOperations.AreDynamicReferencesSame))!);
                }
                else
                {
                    il.Emit(
                        OpCodes.Call,
                        typeof(IlNativeCallOperations)
                            .GetMethod(nameof(IlNativeCallOperations.AreManagedReferencesSame))!
                            .MakeGenericMethod(argumentType.ElementType.ClrType));
                }
                il.Emit(OpCodes.Brfalse, nextCandidate);
                il.Emit(OpCodes.Ldloc, previous.Cell);
                il.Emit(OpCodes.Stloc, cell);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Stloc, ownsCell);
                il.Emit(OpCodes.Br, cellReady);
                il.MarkLabel(nextCandidate);
            }
            if (argumentType.IsDynamicReference)
            {
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.LoadReference)));
            }
            else
            {
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Ldobj, argumentType.ElementType.ClrType);
                EmitConversion(il, argumentType.ElementType, IlValueType.Dynamic);
            }
            il.Emit(OpCodes.Newobj, typeof(FletReferenceCell).GetConstructor(new[] { typeof(FletValue) })!);
            il.Emit(OpCodes.Stloc, cell);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stloc, ownsCell);
            il.MarkLabel(cellReady);

            il.Emit(OpCodes.Ldloc, cell);
            il.Emit(OpCodes.Call, typeof(FletValue).GetMethod(nameof(FletValue.FromReferenceCell))!);
            il.Emit(OpCodes.Box, typeof(FletValue));
            LocalBuilder boxedReference = il.DeclareLocal(typeof(object));
            il.Emit(OpCodes.Stloc, boxedReference);
            arguments[index] = boxedReference;
            writeBacks.Add((
                reference,
                cell,
                argumentType.ElementType,
                argumentType.IsDynamicReference,
                ownsCell));
        }

        EmitBoxedNativeInvoke(il, instruction, hostField, descriptor, arguments);
        LocalBuilder result = il.DeclareLocal(typeof(object));
        il.Emit(OpCodes.Stloc, result);

        foreach ((
                     LocalBuilder reference,
                     LocalBuilder cell,
                     IlValueType element,
                     bool isDynamic,
                     LocalBuilder ownsCell) in writeBacks)
        {
            Label skipWriteBack = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, ownsCell);
            il.Emit(OpCodes.Brfalse, skipWriteBack);
            if (isDynamic)
            {
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Ldloc, reference);
                il.Emit(OpCodes.Ldloc, cell);
                il.Emit(OpCodes.Callvirt, typeof(FletReferenceCell).GetProperty(nameof(FletReferenceCell.Value))!
                    .GetMethod!);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.StoreReference)));
                il.Emit(OpCodes.Pop);
                il.MarkLabel(skipWriteBack);
                continue;
            }

            il.Emit(OpCodes.Ldloc, reference);
            il.Emit(OpCodes.Ldloc, cell);
            il.Emit(OpCodes.Callvirt, typeof(FletReferenceCell).GetProperty(nameof(FletReferenceCell.Value))!
                .GetMethod!);
            EmitConversion(il, IlValueType.Dynamic, element);
            il.Emit(OpCodes.Stobj, element.ClrType);
            il.MarkLabel(skipWriteBack);
        }

        il.Emit(OpCodes.Ldloc, result);
        TypedBytecodeLowerer.TryMapType(descriptor.ReturnTypeName, out IlValueType returnType);
        if (returnType.IsVoid)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldnull);
        }
        else if (returnType.ClrType.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, returnType.ClrType);
        }
        else
        {
            il.Emit(OpCodes.Castclass, returnType.ClrType);
        }
    }

    private void EmitTypeCheckConversion(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField)
    {
        string expectedName = module.Constants[instruction.Operand].AsString();
        if (types is not null && types.TryResolve(expectedName, out IlValueType nominalType))
        {
            EmitCheckedToNominal(il, state.Stack[^1], nominalType, generator =>
            {
                generator.Emit(OpCodes.Ldstr, expectedName);
                generator.Emit(OpCodes.Ldsfld, contextField);
                generator.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CheckType)));
                generator.Emit(OpCodes.Pop);
            });
            return;
        }
        if (types is not null && (IlNullableScalarType.TryResolve(expectedName, out IlValueType nullableType) ||
                                  IlNullableScalarType.Is(state.Stack[^1], out _)))
        {
            void EmitGeneralCheck(ILGenerator generator)
            {
                generator.Emit(OpCodes.Ldstr, expectedName);
                generator.Emit(OpCodes.Ldsfld, contextField);
                generator.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CheckType)));
                generator.Emit(OpCodes.Pop);
            }
            // Either into a nullable scalar, or (the lowerer kept the operand unboxed) out of one into its scalar.
            if (IlNullableScalarType.Is(state.Stack[^1], out IlNullableScalarType? narrowed) &&
                !IlNullableScalarType.Is(nullableType, out _))
                EmitNullableScalarToUnderlying(il, narrowed, expectedName, contextField);
            else
                EmitCheckedToNominal(il, state.Stack[^1], nullableType, EmitGeneralCheck);
            return;
        }
        if (!TypedBytecodeLowerer.TryMapType(expectedName, out IlValueType expectedType))
            throw new InvalidOperationException($"Typed IL accepted unsupported type check '{expectedName}'.");
        if (expectedType.IsVoid)
            expectedType = IlValueType.Null;
        // A record contract is nominal and no IL type can prove it, so the check is kept even when the
        // value already has a concrete IL type: such a value can never satisfy a record type, and the
        // virtual machine refuses it. Any other contract is only checked on a dynamic value, as before.
        if (state.Stack[^1].IsDynamic || TypedBytecodeLowerer.ContainsRecordRuntimeType(module, expectedName))
        {
            EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
            Label accepted = il.DefineLabel();
            if (TryEmitInlineContract(il, expectedName))
                il.Emit(OpCodes.Brtrue, accepted);
            if (_moduleTypeBuilder is null)
            {
                il.Emit(OpCodes.Ldstr, expectedName);
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.CheckType)));
            }
            else
            {
                // As many IL bytes as the name would take: a frame near the bound must not grow past it.
                il.Emit(OpCodes.Ldsfld, TypeCheckerField(expectedName));
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, CheckTypeWithMethod);
            }
            il.MarkLabel(accepted);
            EmitConversion(il, IlValueType.Dynamic, expectedType);
            return;
        }
        EmitConversion(il, state.Stack[^1], expectedType);
    }

    private readonly Dictionary<string, FieldBuilder> _typeCheckerFields = new(StringComparer.Ordinal);

    private static readonly MethodInfo CheckTypeWithMethod = typeof(IlDynamicOperations).GetMethod(
        nameof(IlDynamicOperations.CheckTypeWith), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>A static field of the module holding the checker of a contract, set once the module is built.</summary>
    private FieldBuilder TypeCheckerField(string typeName)
    {
        if (!_typeCheckerFields.TryGetValue(typeName, out FieldBuilder? field))
        {
            field = _moduleTypeBuilder!.DefineField(
                $"TypeChecker_{_typeCheckerFields.Count}",
                typeof(FletTypeChecker),
                FieldAttributes.Private | FieldAttributes.Static);
            _typeCheckerFields.Add(typeName, field);
        }
        return field;
    }

    /// <summary>
    /// For a contract that reduces to a kind test, pushes whether the dynamic value on top of the stack meets
    /// it, leaving the value beneath; the general check, with its error, still runs when it does not.
    /// </summary>
    private bool TryEmitInlineContract(ILGenerator il, string typeName)
    {
        if (TryEmitInlineResultContract(il, typeName) || TryEmitInlineEnumContract(il, typeName))
            return true;
        FletRuntimeTypeCheck contract = module.GetRuntimeTypeCheck(typeName);
        int nullable = contract.Nullable ? 1 : 0;
        switch (contract.Shape)
        {
            case FletRuntimeTypeCheck.Kind.ExactKind:
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, (int)contract.ValueKind);
                il.Emit(OpCodes.Ldc_I4, nullable);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsKind)));
                return true;
            case FletRuntimeTypeCheck.Kind.Numeric when contract.Numeric is { IsInteger: true, BitWidth: 64, IsSigned: true }:
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, (int)FletValueKind.Integer);
                il.Emit(OpCodes.Ldc_I4, nullable);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsKind)));
                return true;
            case FletRuntimeTypeCheck.Kind.Numeric when contract.Numeric is { IsFloatingPoint: true, BitWidth: 64 }:
            case FletRuntimeTypeCheck.Kind.Number:
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, nullable);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsNumber)));
                return true;
            case FletRuntimeTypeCheck.Kind.Any:
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, nullable);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.AcceptsAny)));
                return true;
            default:
                return false;
        }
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
            if (opCode is FletOpCode.Divide or FletOpCode.Remainder)
            {
                string methodName = (opCode, resultType.NumericType.BitWidth) switch
                {
                    (FletOpCode.Divide, 32) => nameof(IlScalarOperations.DivideFloat32),
                    (FletOpCode.Divide, 64) => nameof(IlScalarOperations.DivideFloat64),
                    (FletOpCode.Remainder, 32) => nameof(IlScalarOperations.RemainderFloat32),
                    (FletOpCode.Remainder, 64) => nameof(IlScalarOperations.RemainderFloat64),
                    _ => throw new InvalidOperationException($"Unsupported floating-point operation '{opCode}'.")
                };
                il.Emit(OpCodes.Call, typeof(IlScalarOperations).GetMethod(methodName)!);
                return;
            }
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
        EmitConversion(il, IntegerStackType(type), type, Narrowing.Overflow);
    }

    private static void EmitEquality(
        ILGenerator il,
        FletOpCode opCode,
        FlowState state,
        IReadOnlyDictionary<IlValueType, LocalBuilder> numericScratches)
    {
        IlValueType left = state.Stack[^2];
        IlValueType right = state.Stack[^1];
        // A nullable scalar compared with the null literal is a presence test.
        if ((right.IsNull && IlNullableScalarType.Is(left, out IlNullableScalarType? nullable)) ||
            (left.IsNull && IlNullableScalarType.Is(right, out nullable)))
        {
            if (right.IsNull)
            {
                il.Emit(OpCodes.Pop);
            }
            else
            {
                LocalBuilder present = il.DeclareLocal(nullable.SlotType);
                il.Emit(OpCodes.Stloc, present);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldloc, present);
            }
            il.Emit(OpCodes.Call, IlValueConversions.NullableGenericMethod(
                nameof(IlValueConversions.HasValue), nullable.Underlying.ClrType));
            if (opCode == FletOpCode.Equal)
                EmitBooleanNot(il);
            return;
        }
        // A comparison with the null literal is a kind test.
        if ((left.IsDynamic && right.IsNull) || (left.IsNull && right.IsDynamic))
        {
            if (right.IsNull)
            {
                il.Emit(OpCodes.Pop);
            }
            else
            {
                LocalBuilder dynamicValue = il.DeclareLocal(typeof(FletValue));
                il.Emit(OpCodes.Stloc, dynamicValue);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldloc, dynamicValue);
            }
            il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.IsNull)));
            if (opCode == FletOpCode.NotEqual)
                EmitBooleanNot(il);
            return;
        }
        if (left.IsDynamic || right.IsDynamic)
        {
            LocalBuilder rightValue = il.DeclareLocal(typeof(FletValue));
            EmitConversion(il, right, IlValueType.Dynamic);
            il.Emit(OpCodes.Stloc, rightValue);
            EmitConversion(il, left, IlValueType.Dynamic);
            il.Emit(OpCodes.Ldloc, rightValue);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.Equals)));
            if (opCode == FletOpCode.NotEqual)
                EmitBooleanNot(il);
            return;
        }
        if (left.IsNumeric && right.IsNumeric)
        {
            IlValueType equalityType = PrepareNumericPair(il, state, numericScratches);
            if (equalityType.NumericType!.IsFloatingPoint)
            {
                string methodName = equalityType.NumericType.BitWidth == 32
                    ? nameof(IlScalarOperations.Float32Equals)
                    : nameof(IlScalarOperations.Float64Equals);
                il.Emit(OpCodes.Call, typeof(IlScalarOperations).GetMethod(methodName)!);
                if (opCode == FletOpCode.NotEqual)
                    EmitBooleanNot(il);
                return;
            }
        }
        else if (left.IsString && right.IsString)
        {
            il.Emit(OpCodes.Call, typeof(IlScalarOperations).GetMethod(nameof(IlScalarOperations.StringEquals))!);
            if (opCode == FletOpCode.NotEqual)
                EmitBooleanNot(il);
            return;
        }
        else if (left.IsNull && right.IsNull)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldc_I4_1);
            if (opCode == FletOpCode.NotEqual)
                EmitBooleanNot(il);
            return;
        }
        else if (left != right)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldc_I4_0);
            if (opCode == FletOpCode.NotEqual)
                EmitBooleanNot(il);
            return;
        }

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
        if (state.Stack[^2].IsDynamic || state.Stack[^1].IsDynamic)
        {
            LocalBuilder right = il.DeclareLocal(typeof(FletValue));
            EmitConversion(il, state.Stack[^1], IlValueType.Dynamic);
            il.Emit(OpCodes.Stloc, right);
            EmitConversion(il, state.Stack[^2], IlValueType.Dynamic);
            il.Emit(OpCodes.Ldc_I4, (int)opCode);
            EmitSwapTwo(il, typeof(FletValue), typeof(int));
            il.Emit(OpCodes.Ldloc, right);
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.Compare)));
            return;
        }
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

    /// <summary>
    /// Converts the top of the stack between IL types. A value that does not fit fails as the virtual machine's
    /// type check fails, which is what most conversions are: the value meeting a slot of exact width. The
    /// sites whose contract is a different one — a parameter, a return, an arithmetic result — say so.
    /// </summary>
    internal static void EmitConversion(ILGenerator il, IlValueType source, IlValueType target) =>
        EmitConversion(il, source, target, Narrowing.TypeContract);

    private static void EmitConversion(ILGenerator il, IlValueType source, IlValueType target, Narrowing narrowing)
    {
        if (source == target)
            return;
        // Into a scalar, a nullable scalar meets the scalar's contract as the dynamic value it stands for.
        if (IlNullableScalarType.Is(source, out IlNullableScalarType? nullable) && !target.IsNominal &&
            !target.IsDynamic)
        {
            EmitBox(il, nullable);
            EmitConversion(il, IlValueType.Dynamic, target, narrowing);
            return;
        }
        if (source.IsNominal || target.IsNominal || source.IsNominalReference || source.IsElementReference)
        {
            EmitNominalConversion(il, source, target);
            return;
        }
        if (source.IsDynamic && target.IsDynamic)
            return;
        if (target.IsDynamic)
        {
            if (source.IsNull)
            {
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Call, typeof(FletValue).GetProperty(nameof(FletValue.Null))!.GetMethod!);
                return;
            }
            string boxMethod = source switch
            {
                { IsBoolean: true } => nameof(IlDynamicOperations.BoxBoolean),
                { IsString: true } => nameof(IlDynamicOperations.BoxString),
                { NumericType.ClrType: Type type } when type == typeof(sbyte) => nameof(IlDynamicOperations.BoxInt8),
                { NumericType.ClrType: Type type } when type == typeof(short) => nameof(IlDynamicOperations.BoxInt16),
                { NumericType.ClrType: Type type } when type == typeof(int) => nameof(IlDynamicOperations.BoxInt32),
                { NumericType.ClrType: Type type } when type == typeof(long) => nameof(IlDynamicOperations.BoxInt64),
                { NumericType.ClrType: Type type } when type == typeof(byte) => nameof(IlDynamicOperations.BoxUInt8),
                { NumericType.ClrType: Type type } when type == typeof(ushort) => nameof(IlDynamicOperations.BoxUInt16),
                { NumericType.ClrType: Type type } when type == typeof(uint) => nameof(IlDynamicOperations.BoxUInt32),
                { NumericType.ClrType: Type type } when type == typeof(ulong) => nameof(IlDynamicOperations.BoxUInt64),
                { NumericType.ClrType: Type type } when type == typeof(float) => nameof(IlDynamicOperations.BoxFloat32),
                { NumericType.ClrType: Type type } when type == typeof(double) =>
                    nameof(IlDynamicOperations.BoxFloat64),
                _ => throw new InvalidOperationException(
                    $"Cannot box IL type '{source.DisplayName}' as a Froglet value.")
            };
            il.Emit(OpCodes.Call, DynamicMethod(boxMethod));
            return;
        }
        if (source.IsDynamic)
        {
            // A dynamic value meeting an exact width is a contract like a typed one: it is read at the width the
            // virtual machine holds it in, then narrowed by the same test, so it fails with the same error.
            if (!narrowing.IsOverflow && target.NumericType is { } exact && IsExactWidth(exact))
            {
                IlValueType held = exact.IsFloatingPoint ? FloatType() : IntType();
                EmitConversion(il, source, held, narrowing);
                EmitConversion(il, held, target, narrowing);
                return;
            }
            if (narrowing.Returned is { } returned && narrowing.DeferredFailure is null)
                EmitReturnKindGuard(il, target, returned.Function, returned.DeclaredType);
            string unboxMethod = target switch
            {
                { IsBoolean: true } => nameof(IlDynamicOperations.UnboxBoolean),
                { IsString: true } => nameof(IlDynamicOperations.UnboxString),
                { IsNull: true } => nameof(IlDynamicOperations.UnboxNull),
                { NumericType.ClrType: Type type } when type == typeof(sbyte) => nameof(IlDynamicOperations.UnboxInt8),
                { NumericType.ClrType: Type type } when type == typeof(short) => nameof(IlDynamicOperations.UnboxInt16),
                { NumericType.ClrType: Type type } when type == typeof(int) => nameof(IlDynamicOperations.UnboxInt32),
                { NumericType.ClrType: Type type } when type == typeof(long) => nameof(IlDynamicOperations.UnboxInt64),
                { NumericType.ClrType: Type type } when type == typeof(byte) => nameof(IlDynamicOperations.UnboxUInt8),
                { NumericType.ClrType: Type type } when type == typeof(ushort) =>
                    nameof(IlDynamicOperations.UnboxUInt16),
                { NumericType.ClrType: Type type } when type == typeof(uint) => nameof(IlDynamicOperations.UnboxUInt32),
                { NumericType.ClrType: Type type } when type == typeof(ulong) =>
                    nameof(IlDynamicOperations.UnboxUInt64),
                { NumericType.ClrType: Type type } when type == typeof(float) =>
                    nameof(IlDynamicOperations.UnboxFloat32),
                { NumericType.ClrType: Type type } when type == typeof(double) =>
                    nameof(IlDynamicOperations.UnboxFloat64),
                _ => throw new InvalidOperationException(
                    $"Cannot unbox Froglet value as IL type '{target.DisplayName}'.")
            };
            il.Emit(OpCodes.Call, DynamicMethod(unboxMethod));
            return;
        }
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
                if (narrowing.IsOverflow)
                {
                    il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.ToFloat32Checked)));
                    return;
                }
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.FitsFloat32)));
                EmitNarrowingOutcome(il, target, narrowing);
                il.Emit(OpCodes.Conv_R4);
                return;
            }
            if (sourceNumeric.IsUnsigned)
                il.Emit(OpCodes.Conv_R_Un);
            il.Emit(targetNumeric.BitWidth == 32 ? OpCodes.Conv_R4 : OpCodes.Conv_R8);
            return;
        }

        // A conversion that keeps every value cannot fail, and an arithmetic result is checked as overflow;
        // both stay one checked instruction. So does a float becoming an integer, which no contract performs.
        if (narrowing.IsOverflow || sourceNumeric.IsFloatingPoint || IsLosslessInteger(sourceNumeric, targetNumeric))
        {
            il.Emit(GetCheckedIntegerConversion(targetNumeric, sourceNumeric.IsUnsigned));
            return;
        }
        EmitIntegerContractNarrowing(il, sourceNumeric, target, narrowing);
    }

    /// <summary>
    /// Narrows an integer at a contract. The value is widened to 64 bits, tested against the target's range,
    /// and only then cut to the target's width, which loses nothing once the test has passed. A UInt64 is
    /// tested as unsigned, since above Int64's range it has no signed view.
    /// </summary>
    private static void EmitIntegerContractNarrowing(
        ILGenerator il,
        FletNumericType source,
        IlValueType target,
        Narrowing narrowing)
    {
        FletNumericType targetNumeric = target.NumericType!;
        decimal maximum = targetNumeric.MaximumIntegerValue!.Value;
        if (source.IsUnsigned && source.BitWidth == 64)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I8, unchecked((long)(ulong)maximum));
            il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.FitsUnsigned)));
        }
        else
        {
            if (source.BitWidth < 64)
                il.Emit(source.IsUnsigned ? OpCodes.Conv_U8 : OpCodes.Conv_I8);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I8, (long)targetNumeric.MinimumIntegerValue!.Value);
            il.Emit(OpCodes.Ldc_I8, (long)Math.Min(maximum, long.MaxValue));
            il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.FitsSigned)));
        }
        EmitNarrowingOutcome(il, target, narrowing);

        System.Reflection.Emit.OpCode? cut = targetNumeric.ClrType switch
        {
            Type type when type == typeof(sbyte) => OpCodes.Conv_I1,
            Type type when type == typeof(byte) => OpCodes.Conv_U1,
            Type type when type == typeof(short) => OpCodes.Conv_I2,
            Type type when type == typeof(ushort) => OpCodes.Conv_U2,
            Type type when type == typeof(int) => OpCodes.Conv_I4,
            Type type when type == typeof(uint) => OpCodes.Conv_U4,
            // A 64-bit target is the 64 bits already on the stack.
            _ => null
        };
        if (cut is { } instruction)
            il.Emit(instruction);
    }

    /// <summary>
    /// Consumes the range test left on top of the value: throws the contract's error when it failed, or, for
    /// a return inside a <c>try</c>, records the failure for the function's exit to raise.
    /// </summary>
    private static void EmitNarrowingOutcome(ILGenerator il, IlValueType target, Narrowing narrowing)
    {
        if (narrowing.DeferredFailure is { } failed)
        {
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ceq);
            il.Emit(OpCodes.Stloc, failed);
            return;
        }
        Label fits = il.DefineLabel();
        il.Emit(OpCodes.Brtrue, fits);
        il.Emit(OpCodes.Ldstr, narrowing.Describe(target));
        il.Emit(OpCodes.Call, NumericConversion(nameof(IlNumericConversions.FailContract)));
        il.MarkLabel(fits);
    }

    /// <summary>
    /// A returned dynamic value of a kind the scalar return type cannot read fails the return's contract (FLET2006),
    /// as the virtual machine checks it, rather than the unboxing's type contract. The value stays on the stack.
    /// </summary>
    private static void EmitReturnKindGuard(ILGenerator il, IlValueType target, string function, string declaredType)
    {
        FletValueKind[] accepted = target switch
        {
            { IsBoolean: true } => [FletValueKind.Bool],
            { IsString: true } => [FletValueKind.String, FletValueKind.Null],
            { IsNull: true } => [FletValueKind.Null],
            { NumericType.IsFloatingPoint: true } => [FletValueKind.Float, FletValueKind.Integer],
            { IsNumeric: true } => [FletValueKind.Integer],
            _ => []
        };
        if (accepted.Length == 0)
            return;
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        Label fits = il.DefineLabel();
        il.Emit(OpCodes.Stloc, value);
        foreach (FletValueKind kind in accepted)
        {
            il.Emit(OpCodes.Ldloca, value);
            il.Emit(OpCodes.Call, FletValueKindGetter);
            il.Emit(OpCodes.Ldc_I4, (int)kind);
            il.Emit(OpCodes.Beq, fits);
        }
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Ldstr, function);
        il.Emit(OpCodes.Ldstr, declaredType);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.FailReturnType)));
        il.MarkLabel(fits);
        il.Emit(OpCodes.Ldloc, value);
    }

    /// <summary>Whether every value of <paramref name="source"/> is a value of <paramref name="target"/>.</summary>
    private static bool IsLosslessInteger(FletNumericType source, FletNumericType target) =>
        source.IsSigned == target.IsSigned
            ? target.BitWidth >= source.BitWidth
            : source.IsUnsigned && target.IsSigned && target.BitWidth > source.BitWidth;

    /// <summary>
    /// Whether a numeric type is narrower than the virtual machine holds its kind — Int64 for integers, Float64
    /// for floats — so that a value can fail to fit it.
    /// </summary>
    private static bool IsExactWidth(FletNumericType type) =>
        type.IsFloatingPoint ? type.BitWidth == 32 : type.BitWidth < 64 || type.IsUnsigned;

    private static MethodInfo NumericConversion(string name) => typeof(IlNumericConversions).GetMethod(name)!;

    /// <summary>The narrowing of a function's return value, as the virtual machine reports it.</summary>
    private static Narrowing ReturnNarrowing(TypedFunction function, LocalBuilder? deferredFailure = null) =>
        Narrowing.Return(
            function.Function.Name,
            function.Function.ReturnTypeName ?? function.ReturnType.DisplayName,
            deferredFailure);

    /// <summary>
    /// What a numeric conversion does with a value that does not fit its target. The virtual machine holds
    /// every integer in 64 bits and every float in 64, so a value only meets an exact width at a contract and
    /// fails with that contract's error — FLET2005, or FLET2006 for a return — which is what generated code
    /// must report too. Overflow, FLET2003, belongs to arithmetic, whose result is checked as it is computed.
    /// </summary>
    private sealed class Narrowing
    {
        private readonly Func<string, string, string>? _describe;

        private Narrowing(
            Func<string, string, string>? describe,
            LocalBuilder? deferredFailure,
            (string Function, string DeclaredType)? returned = null)
        {
            _describe = describe;
            DeferredFailure = deferredFailure;
            Returned = returned;
        }

        /// <summary>The function and declared type of a return's contract; null for any other narrowing.</summary>
        public (string Function, string DeclaredType)? Returned { get; }

        /// <summary>An arithmetic result outside its own type: overflow, as <c>checked</c> reports it.</summary>
        public static Narrowing Overflow { get; } = new(null, null);

        /// <summary>
        /// The virtual machine's type check: a typed local or global, an assignment, a record field, a store
        /// through a reference — any slot of exact width a value is put in.
        /// </summary>
        public static Narrowing TypeContract { get; } = new(
            (type, found) => $"FLET2005: Expected a value of type '{type}', found '{found}'.",
            null);

        /// <summary>A parameter's contract, which the virtual machine checks as it enters the call.</summary>
        public static Narrowing Parameter(string name, string declaredType) => new(
            (_, found) => $"FLET2005: Parameter '{name}' expects '{declaredType}', but received '{found}'.",
            null);

        /// <summary>
        /// A return value's contract, which the virtual machine checks once the frame is gone. Inside a
        /// <c>try</c> the outcome goes to <paramref name="deferredFailure"/> and is raised at the function's
        /// shared exit, outside every region, so the function's own handler cannot catch it.
        /// </summary>
        public static Narrowing Return(string functionName, string declaredType, LocalBuilder? deferredFailure) =>
            new(
                (_, found) => $"FLET2006: Function '{functionName}' expects return type '{declaredType}', " +
                    $"but returned '{found}'.",
                deferredFailure,
                (functionName, declaredType));

        public bool IsOverflow => _describe is null;

        /// <summary>Where a failure is recorded instead of thrown, for a return inside a <c>try</c>.</summary>
        public LocalBuilder? DeferredFailure { get; }

        /// <summary>
        /// The error for a value that does not fit <paramref name="target"/>. The value is named as the virtual
        /// machine names it — Int or Float — since that is the only width it ever holds one at.
        /// </summary>
        public string Describe(IlValueType target) => _describe!(
            target.DisplayName,
            target.NumericType!.IsFloatingPoint ? FletTypeFacts.Float : FletTypeFacts.Int);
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

    private static LocalBuilder?[] DeclareLocals(ILGenerator il, TypedFunction function)
    {
        IlValueType?[] localTypes = function.LocalTypes;
        LocalBuilder?[] locals = new LocalBuilder?[localTypes.Length];
        for (int index = 0; index < localTypes.Length; index++)
        {
            if (localTypes[index] is not IlValueType type)
                continue;
            // A captured slot is the cell itself, not the value: the closure and the frame share it, and it
            // outlives the frame. The slot's declared IL type stays dynamic, which is what the cell holds.
            locals[index] = il.DeclareLocal(
                IsCapturedLocal(function, index) ? typeof(FletReferenceCell) : ToSystemType(type));
        }
        return locals;
    }

    /// <summary>
    /// The generated signature of a Froglet function: its own parameters, then the captured environment
    /// when it has one. The environment is last so every parameter keeps the argument index it already had,
    /// and a function with captures is unreachable through a direct call, only through a function value.
    /// </summary>
    private static Type[] ToMethodParameterTypes(TypedFunction function)
    {
        Type[] parameterTypes = function.ParameterTypes.Select(ToSystemType).ToArray();
        return function.Function.Captures.Count == 0
            ? parameterTypes
            : [.. parameterTypes, typeof(FletReferenceCell[])];
    }

    /// <summary>
    /// Whether the fresh cell of a loop local made at <paramref name="instructionIndex"/> is filled at once by the
    /// next instruction, a store into the same slot whose conversion to the cell's dynamic value cannot fail.
    /// </summary>
    private bool IsOverwrittenAtOnce(TypedFunction function, int instructionIndex)
    {
        int slot = module.Instructions[instructionIndex].Operand;
        int next = instructionIndex + 1;
        // A budget check at the store could fail between the two and leave the cell empty.
        if (options.BudgetMode != FletIlBudgetMode.Off || next >= function.EndPoint ||
            module.Instructions[next] is not { OpCode: FletOpCode.StoreLocal } store || store.Operand != slot ||
            function.States[next - function.Function.EntryPoint] is not { Stack.Count: > 0 } state ||
            function.LocalTypes[slot] is not { IsDynamic: true, Nominal: null })
        {
            return false;
        }
        IlValueType stored = state.Stack[^1];
        return !stored.IsReference && !stored.IsManagedReference && !stored.IsNominalReference &&
            !stored.IsElementReference;
    }

    private static bool IsCapturedLocal(TypedFunction function, int slot) =>
        function.Function.CapturedLocals.Contains(slot);

    private static bool IsGlobalCell(FieldBuilder? field) =>
        field is not null && field.FieldType == typeof(FletReferenceCell);

    private static void EmitLoadUpvalueCell(ILGenerator il, TypedFunction function, int slot)
    {
        il.Emit(OpCodes.Ldarg, function.ParameterTypes.Length);
        il.Emit(OpCodes.Ldc_I4, slot);
        il.Emit(OpCodes.Ldelem_Ref);
    }

    /// <summary>
    /// Writes the dynamic value on top of the stack into a cell the given emitter pushes. The value is
    /// parked in a local first, because the cell has to be under it when the setter is called.
    /// </summary>
    private static void EmitCellStore(ILGenerator il, Action emitCell)
    {
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, value);
        emitCell();
        il.Emit(OpCodes.Ldloc, value);
        il.Emit(OpCodes.Callvirt, CellValueSetter);
    }

    /// <summary>
    /// Builds a function value that carries the cells it captures, taken by reference from this function's
    /// own storage: a captured global's static cell, a captured local cell of this frame, or one of this
    /// function's upvalues. This is the array the virtual machine assembles in ExecuteMakeClosure.
    /// </summary>
    private void EmitMakeClosure(
        ILGenerator il,
        Instruction instruction,
        TypedFunction function,
        LocalBuilder?[] locals,
        FieldBuilder?[] globalFields)
    {
        FletFunction target = module.Functions[instruction.Operand];
        // What MakeFunctionValue checks is decided here: the function and its count of cells are this instruction's
        // own, checked when it was lowered, and every cell is storage this frame holds, never null.
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldsfld, FunctionsField());
        il.Emit(OpCodes.Ldc_I4, instruction.Operand);
        il.Emit(OpCodes.Ldelem_Ref);
        if (target.Captures.Count == 0)
        {
            il.Emit(OpCodes.Call, EmptyCells);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I4, target.Captures.Count);
            il.Emit(OpCodes.Newarr, typeof(FletReferenceCell));
        }
        for (int index = 0; index < target.Captures.Count; index++)
        {
            FletCapture capture = target.Captures[index];
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            switch (capture.Source)
            {
                case FletCaptureSource.Global:
                    il.Emit(OpCodes.Ldsfld, globalFields[capture.Slot]!);
                    break;
                case FletCaptureSource.Local:
                    il.Emit(OpCodes.Ldloc, locals[capture.Slot]!);
                    break;
                default:
                    EmitLoadUpvalueCell(il, function, capture.Slot);
                    break;
            }
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Newobj, ClosureConstructor);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.NewClosureValue)));
    }

    private static readonly ConstructorInfo ClosureConstructor = typeof(FletClosure).GetConstructor(
        [typeof(FletVirtualMachine), typeof(int), typeof(FletFunction), typeof(FletReferenceCell[])])!;

    private static readonly MethodInfo EmptyCells =
        typeof(Array).GetMethod(nameof(Array.Empty))!.MakeGenericMethod(typeof(FletReferenceCell));

    private static void EmitFreshCell(ILGenerator il)
    {
        il.Emit(OpCodes.Callvirt, CellValueGetter);
        il.Emit(OpCodes.Newobj, CellConstructor);
    }

    private static readonly ConstructorInfo CellConstructor =
        typeof(FletReferenceCell).GetConstructor([typeof(FletValue)])!;

    private static readonly MethodInfo CellValueGetter =
        typeof(FletReferenceCell).GetProperty(nameof(FletReferenceCell.Value))!.GetMethod!;

    private static readonly MethodInfo CellValueSetter =
        typeof(FletReferenceCell).GetProperty(nameof(FletReferenceCell.Value))!.SetMethod!;

    private static Dictionary<IlValueType, LocalBuilder> DeclareNumericScratches(ILGenerator il) =>
        FletTypeFacts.NumericTypes.ToDictionary(
            IlValueType.FromNumeric,
            numericType => il.DeclareLocal(numericType.ClrType));

    private void CopyParametersToLocals(
        ILGenerator il,
        TypedFunction function,
        LocalBuilder?[] locals,
        FieldBuilder contextField)
    {
        for (int index = 0; index < function.ParameterTypes.Length; index++)
        {
            EmitParameterContractCheck(il, function, index, contextField);
            il.Emit(OpCodes.Ldarg, index);
            if (IsCapturedLocal(function, index))
            {
                EmitConversion(il, function.ParameterTypes[index], IlValueType.Dynamic);
                il.Emit(OpCodes.Newobj, CellConstructor);
            }
            else if (function.LocalTypes[index] is IlValueType localType)
            {
                // A refined lowering may keep a nominal parameter's slot uniform; the argument is boxed once.
                EmitConversion(il, function.ParameterTypes[index], localType);
            }
            il.Emit(OpCodes.Stloc, locals[index]!);
        }

        // The virtual machine gives every captured slot of a frame a fresh cell when it enters the call,
        // argument slots from the argument and the rest from Null. The prologue does the same here.
        foreach (int slot in function.Function.CapturedLocals)
        {
            if (slot < function.ParameterTypes.Length || locals[slot] is null)
                continue;
            il.Emit(OpCodes.Call, typeof(FletValue).GetProperty(nameof(FletValue.Null))!.GetMethod!);
            il.Emit(OpCodes.Newobj, CellConstructor);
            il.Emit(OpCodes.Stloc, locals[slot]!);
        }
    }

    /// <summary>
    /// The virtual machine checks an argument against its parameter's runtime type when it enters a call;
    /// no IL type can carry a record's nominal identity, so typed IL repeats that check in the prologue,
    /// where it covers a call from generated IL and a call from a host alike.
    /// </summary>
    private void EmitParameterContractCheck(
        ILGenerator il,
        TypedFunction function,
        int index,
        FieldBuilder contextField)
    {
        if (index >= function.Function.Parameters.Count)
            return;
        FletParameterInfo parameter = function.Function.Parameters[index];
        string? runtimeTypeName = parameter.RuntimeTypeName ?? parameter.TypeName;
        if (runtimeTypeName is null || !RequiresRuntimeContract(runtimeTypeName))
            return;

        IlValueType parameterType = function.ParameterTypes[index];
        if (parameterType.IsManagedReference)
        {
            if (!parameterType.ElementType.IsDynamic)
                return;
            il.Emit(OpCodes.Ldarg, index);
            il.Emit(OpCodes.Ldobj, typeof(FletValue));
        }
        else if (parameterType.IsDynamic)
        {
            if (FletTypeFacts.IsFunctionType(runtimeTypeName) &&
                FunctionsAccepting(runtimeTypeName) is { Length: > 0 } accepted)
            {
                // A function value this module built from a function the contract accepts meets it: the answer
                // depends on that function alone, and was asked of the same rule when this code was generated.
                Label met = il.DefineLabel();
                LocalBuilder functionId = il.DeclareLocal(typeof(int));
                il.Emit(OpCodes.Ldarg, index);
                il.Emit(OpCodes.Ldsfld, FunctionsField());
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.OwnFunctionId)));
                il.Emit(OpCodes.Stloc, functionId);
                foreach (int acceptedId in accepted)
                {
                    il.Emit(OpCodes.Ldloc, functionId);
                    il.Emit(OpCodes.Ldc_I4, acceptedId);
                    il.Emit(OpCodes.Beq, met);
                }
                il.Emit(OpCodes.Ldarg, index);
                EmitParameterContractCall(il, parameter, runtimeTypeName, contextField);
                il.MarkLabel(met);
                return;
            }
            il.Emit(OpCodes.Ldarg, index);
        }
        else
        {
            return;
        }

        EmitParameterContractCall(il, parameter, runtimeTypeName, contextField);
    }

    private readonly Dictionary<string, int[]> _functionsAccepting = new(StringComparer.Ordinal);

    /// <summary>
    /// The functions this module builds function values of (MakeClosure) whose values meet the function contract
    /// <paramref name="contract"/>, by the rule EnsureParameterType applies: a function value of this module is
    /// checked through the function it points at, so the answer for each is known before the code runs.
    /// </summary>
    private int[] FunctionsAccepting(string contract)
    {
        if (_functionsAccepting.TryGetValue(contract, out int[]? accepted))
            return accepted;
        IlDynamicOperations.IlExecutionContext context = IlDynamicOperations.GetContext(_contextId);
        accepted = module.Instructions
            .Where(instruction => instruction.OpCode == FletOpCode.MakeClosure)
            .Select(instruction => instruction.Operand)
            .Distinct()
            .Where(functionId => (uint)functionId < (uint)module.Functions.Count &&
                context.IsRuntimeValueAssignableTo(
                    FletValue.FromClosure(new FletClosure(null, functionId, module.Functions[functionId], [])),
                    contract))
            .Order()
            .Take(MaximumAcceptedFunctions)
            .ToArray();
        _functionsAccepting.Add(contract, accepted);
        return accepted;
    }

    /// <summary>The most functions a prologue's function contract tests for before the general check.</summary>
    private const int MaximumAcceptedFunctions = 16;

    /// <summary>
    /// Says whether a declared runtime type carries something no IL type can prove, so that the contract
    /// has to be checked at runtime the way the virtual machine checks it. Two such types: a record, whose
    /// identity is nominal and belongs to one module, and a function type, whose contract carries an arity
    /// and the module that owns the value.
    /// </summary>
    private bool RequiresRuntimeContract(string runtimeTypeName) =>
        TypedBytecodeLowerer.ContainsRecordRuntimeType(module, runtimeTypeName) ||
        runtimeTypeName.Contains("fun(", StringComparison.Ordinal);

    /// <summary>Repeats the virtual machine's contract for a return value no IL type can prove.</summary>
    private void EmitReturnContractCheck(ILGenerator il, TypedFunction function, FieldBuilder contextField)
    {
        FletFunction source = function.Function;
        string? runtimeTypeName = source.RuntimeReturnTypeName ?? source.ReturnTypeName;
        if (runtimeTypeName is null || !function.ReturnType.IsDynamic ||
            !RequiresRuntimeContract(runtimeTypeName))
        {
            return;
        }

        il.Emit(OpCodes.Ldstr, runtimeTypeName);
        il.Emit(OpCodes.Ldstr, source.Name);
        il.Emit(OpCodes.Ldstr, source.ReturnTypeName ?? runtimeTypeName);
        il.Emit(OpCodes.Ldsfld, contextField);
        il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.EnsureReturnType)));
    }

    private static MethodBuilder DefineBudgetEntryMethod(
        TypeBuilder typeBuilder,
        TypedFunction rootFunction,
        MethodBuilder bodyMethod,
        FieldBuilder budgetField,
        int functionId)
    {
        Type[] parameterTypes = rootFunction.ParameterTypes.Select(type => ToSystemType(type.Widen())).ToArray();
        MethodBuilder entryMethod = typeBuilder.DefineMethod(
            $"FrogletEntry_{functionId}_{SanitizeName(rootFunction.Function.Name)}",
            MethodAttributes.Public | MethodAttributes.Static,
            ToSystemType(rootFunction.ReturnType.Widen()),
            parameterTypes);
        ILGenerator il = entryMethod.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, budgetField);
        il.Emit(OpCodes.Callvirt, typeof(FletIlInstructionBudget).GetMethod(
            nameof(FletIlInstructionBudget.Reset))!);
        for (int index = 0; index < parameterTypes.Length; index++)
            il.Emit(OpCodes.Ldarg, index);
        il.Emit(OpCodes.Call, bodyMethod);
        il.Emit(OpCodes.Ret);
        return entryMethod;
    }

    private Dictionary<int, int> CalculateBasicBlockCosts(TypedFunction function)
    {
        int entryPoint = function.Function.EntryPoint;
        SortedSet<int> leaders = [entryPoint];
        for (int instructionIndex = entryPoint; instructionIndex < function.EndPoint; instructionIndex++)
        {
            if (function.States[instructionIndex - entryPoint] is null)
                continue;

            Instruction instruction = module.Instructions[instructionIndex];
            if (instruction.OpCode is FletOpCode.Jump or FletOpCode.JumpIfFalse &&
                instruction.Operand >= entryPoint &&
                instruction.Operand < function.EndPoint)
            {
                leaders.Add(instruction.Operand);
            }
            if (instruction.OpCode is FletOpCode.Jump or FletOpCode.JumpIfFalse or
                FletOpCode.Return or FletOpCode.Halt &&
                instructionIndex + 1 < function.EndPoint &&
                function.States[instructionIndex + 1 - entryPoint] is not null)
            {
                leaders.Add(instructionIndex + 1);
            }
        }

        int[] orderedLeaders = leaders
            .Where(index => function.States[index - entryPoint] is not null)
            .ToArray();
        Dictionary<int, int> costs = [];
        for (int leaderIndex = 0; leaderIndex < orderedLeaders.Length; leaderIndex++)
        {
            int leader = orderedLeaders[leaderIndex];
            int blockEnd = leaderIndex + 1 < orderedLeaders.Length
                ? orderedLeaders[leaderIndex + 1]
                : function.EndPoint;
            int instructionCount = 0;
            for (int instructionIndex = leader; instructionIndex < blockEnd; instructionIndex++)
            {
                if (function.States[instructionIndex - entryPoint] is not null)
                    instructionCount++;
            }
            if (instructionCount > 0)
                costs.Add(leader, instructionCount);
        }
        return costs;
    }

    private static void EmitBudgetConsumption(
        ILGenerator il,
        FieldBuilder budgetField,
        int instructionCount)
    {
        il.Emit(OpCodes.Ldsfld, budgetField);
        il.Emit(OpCodes.Ldc_I4, instructionCount);
        il.Emit(OpCodes.Callvirt, typeof(FletIlInstructionBudget).GetMethod(
            nameof(FletIlInstructionBudget.Consume))!);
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
            case FletValueKind.String:
                il.Emit(OpCodes.Ldstr, value.AsString());
                break;
            case FletValueKind.Null:
                il.Emit(OpCodes.Ldnull);
                break;
            case FletValueKind.Length:
            {
                Length length = value.AsLength();
                il.Emit(OpCodes.Ldc_R8, length.Value);
                il.Emit(OpCodes.Ldc_I4, (int)length.Unit);
                il.Emit(OpCodes.Conv_U1);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeLength)));
                break;
            }
            case FletValueKind.LengthUnit:
                il.Emit(OpCodes.Ldc_I4, (int)value.AsLengthUnit());
                il.Emit(OpCodes.Conv_U1);
                il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.MakeLengthUnit)));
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

    private static void EmitTruthiness(ILGenerator il, IlValueType type)
    {
        if (type.IsDynamic)
        {
            il.Emit(OpCodes.Call, DynamicMethod(nameof(IlDynamicOperations.IsTruthy)));
            return;
        }
        if (type.IsBoolean)
            return;
        if (type.IsString)
        {
            il.Emit(
                OpCodes.Call,
                typeof(IlScalarOperations).GetMethod(nameof(IlScalarOperations.StringIsTruthy))!);
            return;
        }
        if (type.IsNull)
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldc_I4_0);
            return;
        }
        if (type.IsNumeric)
        {
            if (type.NumericType!.IsFloatingPoint)
            {
                if (type.NumericType.BitWidth == 32)
                    il.Emit(OpCodes.Ldc_R4, 0.0f);
                else
                    il.Emit(OpCodes.Ldc_R8, 0.0);
            }
            else if (type.NumericType.BitWidth == 64)
                il.Emit(OpCodes.Ldc_I8, 0L);
            else
                il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ceq);
            EmitBooleanNot(il);
            return;
        }

        throw new InvalidOperationException($"Unsupported truthiness type '{type.DisplayName}'.");
    }

    private static IlValueType?[] MergeGlobalTypes(IEnumerable<TypedFunction> functions)
    {
        TypedFunction[] values = functions.ToArray();
        int count = values.Length == 0 ? 0 : values.Max(function => function.GlobalTypes.Length);
        IlValueType?[] result = new IlValueType?[count];
        foreach (TypedFunction function in values)
        {
            for (int index = 0; index < function.GlobalTypes.Length; index++)
            {
                if (function.GlobalTypes[index] is not IlValueType type)
                    continue;
                if (result[index] is IlValueType existing && existing != type)
                {
                    throw new InvalidOperationException(
                        $"Generated functions disagree about global slot {index} IL type.");
                }
                result[index] = type;
            }
        }
        return result;
    }

    private static Label GetLabel(int instructionIndex, int entryPoint, Label?[] labels) =>
        labels[instructionIndex - entryPoint] ??
        throw new InvalidOperationException("Typed IL branch target was not lowered.");

    private static Type ToSystemType(IlValueType type) => type.ClrType;

    private static MethodInfo DynamicMethod(string name) =>
        typeof(IlDynamicOperations).GetMethod(name, BindingFlags.Public | BindingFlags.Static) ??
        throw new MissingMethodException(typeof(IlDynamicOperations).FullName, name);

    private static IlValueType IntType()
    {
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Int, out FletNumericType? type);
        return IlValueType.FromNumeric(type!);
    }

    private static IlValueType FloatType()
    {
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Float, out FletNumericType? type);
        return IlValueType.FromNumeric(type!);
    }

    private static IlValueType FromSystemType(Type type)
    {
        if (type == typeof(FletValue))
            return IlValueType.Dynamic;
        if (type == typeof(bool))
            return IlValueType.Boolean;
        if (type == typeof(string))
            return IlValueType.String;
        FletNumericType? numericType = FletTypeFacts.NumericTypes
            .FirstOrDefault(candidate => candidate.ClrType == type);
        return numericType is not null
            ? IlValueType.FromNumeric(numericType)
            : throw new InvalidOperationException($"Unsupported generated CLR type '{type.Name}'.");
    }

    /// <summary>
    /// Converts the top of the stack to the type the merge target recorded, when a widening happened there.
    /// Does nothing when the depths disagree or no widening applies, so it is inert on every path the
    /// lowerer did not widen.
    /// </summary>
    private static void EmitMergeConversion(
        ILGenerator il,
        TypedFunction function,
        int target,
        FlowState state)
    {
        int index = target - function.Function.EntryPoint;
        if ((uint)index >= (uint)function.States.Length ||
            function.States[index] is not FlowState merged ||
            merged.Stack.Count == 0 ||
            state.Stack.Count != merged.Stack.Count)
        {
            return;
        }

        IlValueType source = state.Stack[^1];
        IlValueType destination = merged.Stack[^1];
        if (source != destination)
            EmitConversion(il, source, destination);
    }

    private static IlValueType GetNextStackType(TypedFunction function, int instructionIndex)
    {
        int nextState = instructionIndex - function.Function.EntryPoint + 1;
        if ((uint)nextState >= (uint)function.States.Length ||
            function.States[nextState] is not FlowState state || state.Stack.Count == 0)
        {
            throw new InvalidOperationException(
                $"Opcode at {instructionIndex} has no lowered result stack inside '{function.Function.Name}'.");
        }
        return state.Stack[^1];
    }

    internal static string SanitizeName(string name) =>
        new(name.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());
}
