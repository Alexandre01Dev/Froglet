using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// The .NET types one IL compilation generates for the user-defined types of its module, and the dynamic
/// assembly they live in, which the generated functions share.
/// </summary>
/// <remarks>
/// <para>
/// A record is held in two shapes. In a slot — a local, an argument, a stack value — it is a .NET struct of its
/// typed fields (<see cref="IlRecordLayout.ValueType"/>), so building one, copying one with <c>with</c> or
/// passing one to a function allocates nothing. When it has to become a <see cref="FletValue"/> — stored in a
/// list, handed to a native function, returned to the host — it is boxed into a sealed subclass of
/// <see cref="FletRecordValue"/> (<see cref="IlRecordLayout.BoxType"/>) that holds the same struct. That box is
/// a real runtime record: the virtual machine, the host and every dynamic operation read it through the
/// abstract contract and never copy it, and a box coming back is unboxed by reading one field.
/// </para>
/// <para>
/// The assembly carries <see cref="IgnoresAccessChecksToAttribute"/> for Froglet, which is what lets the
/// generated box derive from the internal record type and read a <see cref="FletValue"/>'s reference directly.
/// </para>
/// </remarks>
internal sealed class IlGeneratedTypes
{
    private static int _nextAssemblyId;

    private readonly BytecodeModule _module;
    private readonly IlRecordLayout?[] _records;
    private readonly bool[] _recordResolved;
    private readonly bool[] _recordInProgress;
    private bool _created;

    private IlGeneratedTypes(BytecodeModule module)
    {
        _module = module;
        AssemblyId = Interlocked.Increment(ref _nextAssemblyId);
        AssemblyName assemblyName = new($"Froglet.DynamicIl.{AssemblyId}");
        Assembly = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.RunAndCollect);
        Assembly.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(IgnoresAccessChecksToAttribute).GetConstructor([typeof(string)])!,
            [typeof(FletValue).Assembly.GetName().Name!]));
        Module = Assembly.DefineDynamicModule(assemblyName.Name!);
        _records = new IlRecordLayout?[module.Records.Count];
        _recordResolved = new bool[module.Records.Count];
        _recordInProgress = new bool[module.Records.Count];
        _classes = new IlClassLayout?[module.Classes.Count];
        _classResolved = new bool[module.Classes.Count];
    }

    private readonly IlClassLayout?[] _classes;
    private readonly bool[] _classResolved;
    private readonly Dictionary<int, IlStructLayout> _structs = [];
    private readonly Dictionary<int, IlEnumLayout> _enums = [];

    /// <summary>The generated types of an enum: an abstract base and one sealed class per variant.</summary>
    public IlEnumLayout? GetEnum(int enumId)
    {
        if ((uint)enumId >= (uint)_module.Enums.Count)
            return null;
        if (_enums.TryGetValue(enumId, out IlEnumLayout? existing))
            return existing;
        if (_created)
            return null;
        IlEnumLayout layout = DefineEnum(_module.Enums[enumId]);
        _enums.Add(enumId, layout);
        return layout;
    }

    private IlEnumLayout DefineEnum(FletEnumDefinition definition)
    {
        string suffix = $"{definition.Id}_{DynamicMethodEmitter.SanitizeName(definition.Name)}";
        TypeBuilder baseType = Module.DefineType(
            $"FrogletEnum_{suffix}",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            typeof(FletEnumValue));
        FieldBuilder enumName = baseType.DefineField(
            "EnumNameValue", typeof(string), FieldAttributes.Public | FieldAttributes.Static);
        ConstructorBuilder baseConstructor = baseType.DefineConstructor(
            MethodAttributes.Family | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            Type.EmptyTypes);
        ILGenerator il = baseConstructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(FletEnumValue).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!);
        il.Emit(OpCodes.Ret);
        OverrideOpen(baseType, typeof(FletEnumValue).GetProperty(nameof(FletEnumValue.EnumName))!.GetMethod!, body =>
        {
            body.Emit(OpCodes.Ldsfld, enumName);
            body.Emit(OpCodes.Ret);
        });

        MethodBuilder isBoxed = baseType.DefineMethod(
            "IsBoxed",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            typeof(bool),
            [typeof(FletValue)]);
        ILGenerator test = isBoxed.GetILGenerator();
        test.Emit(OpCodes.Ldarga_S, (byte)0);
        test.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        test.Emit(OpCodes.Isinst, baseType);
        test.Emit(OpCodes.Ldnull);
        test.Emit(OpCodes.Cgt_Un);
        test.Emit(OpCodes.Ret);

        IlEnumLayout layout = new(definition, baseType, enumName)
        {
            IsBoxedMethod = isBoxed,
            BaseConstructor = baseConstructor
        };
        layout.Variants = definition.Variants
            .Select((variant, index) => DefineVariant(layout, variant, index, null))
            .ToArray();
        return layout;
    }

    /// <summary>
    /// A second class for a variant whose one payload is dynamic — <c>Ok</c>, <c>Err</c>, a generic payload — that
    /// holds a payload of a scalar IL type as that scalar: an <c>Ok(Int)</c> is then one object with a long, where
    /// the general class wraps a <see cref="FletValue"/>. It is the same variant to everything that reads it through
    /// <see cref="FletEnumValue"/>. Only the lowering asks for one, before any code is emitted, so every test the
    /// emitter writes knows every class a variant has.
    /// </summary>
    public IlEnumVariantLayout? GetSpecializedVariant(int enumId, int variantIndex, IlValueType payloadType)
    {
        if (GetEnum(enumId) is not { } layout || (uint)variantIndex >= (uint)layout.Variants.Length)
            return null;
        IlEnumVariantLayout general = layout.Variants[variantIndex];
        if (general.PayloadTypes is not [{ IsDynamic: true }] ||
            !IlEnumLayout.TryGetSpecializedPayload(payloadType, out IlValueType held))
        {
            return null;
        }
        if (layout.FindSpecialization(variantIndex, held) is { } existing)
            return existing;
        if (_created)
            return null;
        IlEnumVariantLayout specialized = DefineVariant(layout, general.Definition, variantIndex, held);
        layout.Specializations.Add(specialized);
        return specialized;
    }

    private readonly Dictionary<string, IlEnumType> _enumTypes = new(StringComparer.Ordinal);

    /// <summary>
    /// The nominal type of a value of an enum proven to meet the contract <paramref name="typeName"/>: the enum's
    /// own name, or an instantiation of <c>Result</c>. One instance per name, so reference equality is type identity.
    /// </summary>
    public IlEnumType? GetEnumType(int enumId, string typeName)
    {
        if (_enumTypes.TryGetValue(typeName, out IlEnumType? existing))
            return existing;
        if (GetEnum(enumId) is not { } layout)
            return null;
        IlEnumType created = new(layout, typeName);
        _enumTypes.Add(typeName, created);
        return created;
    }

    /// <summary>
    /// An enum's name, or an instantiation of <c>Result</c>, when that enum is the only type of the module with the
    /// name: the runtime matches an enum value by its name alone, so a name two types share proves nothing.
    /// </summary>
    private bool TryResolveEnum(string typeName, out IlValueType type)
    {
        type = default;
        string enumName = FletTypeFacts.TryGetResultTypes(typeName, out _, out _) ? FletTypeFacts.Result : typeName;
        int match = -1;
        for (int index = 0; index < _module.Enums.Count; index++)
        {
            if (!string.Equals(_module.Enums[index].Name, enumName, StringComparison.Ordinal))
                continue;
            if (match >= 0)
                return false;
            match = index;
        }
        if (match < 0 ||
            _module.Records.Any(record => string.Equals(record.Name, enumName, StringComparison.Ordinal)) ||
            _module.Classes.Any(candidate => string.Equals(candidate.Name, enumName, StringComparison.Ordinal)) ||
            GetEnumType(match, typeName) is not { } enumType)
        {
            return false;
        }
        type = IlValueType.FromNominal(enumType);
        return true;
    }

    private IlEnumVariantLayout DefineVariant(
        IlEnumLayout layout,
        FletEnumVariantDefinition variant,
        int index,
        IlValueType? specializedPayload)
    {
        TypeBuilder type = Module.DefineType(
            $"FrogletEnum_{layout.Definition.Id}_{DynamicMethodEmitter.SanitizeName(layout.Definition.Name)}_" +
            $"{index}_{DynamicMethodEmitter.SanitizeName(variant.Name)}" +
            (specializedPayload is { } held ? "_" + DynamicMethodEmitter.SanitizeName(held.DisplayName) : ""),
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            layout.BaseType);
        IlValueType[] payloadTypes = specializedPayload is { } payloadOverride
            ? [payloadOverride]
            : variant.PayloadTypes
                .Select((declared, payload) => MapPayloadType(variant.RuntimePayloadTypes?[payload] ?? declared))
                .ToArray();
        FieldBuilder[] fields = payloadTypes
            .Select((payloadType, payload) => type.DefineField($"P{payload}", payloadType.ClrType, FieldAttributes.Public))
            .ToArray();
        FieldBuilder variantName = type.DefineField(
            "VariantNameValue", typeof(string), FieldAttributes.Public | FieldAttributes.Static);
        FieldBuilder? singleton = fields.Length == 0
            ? type.DefineField("Instance", type, FieldAttributes.Public | FieldAttributes.Static)
            : null;

        ConstructorBuilder constructor = type.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            payloadTypes.Select(payloadType => payloadType.ClrType).ToArray());
        ILGenerator il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, layout.BaseConstructor);
        for (int payload = 0; payload < fields.Length; payload++)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg, payload + 1);
            il.Emit(OpCodes.Stfld, fields[payload]);
        }
        il.Emit(OpCodes.Ret);

        Override(type, typeof(FletEnumValue).GetProperty(nameof(FletEnumValue.VariantName))!.GetMethod!, body =>
        {
            body.Emit(OpCodes.Ldsfld, variantName);
            body.Emit(OpCodes.Ret);
        });
        Override(type, typeof(FletEnumValue).GetProperty(nameof(FletEnumValue.Payload))!.GetMethod!, body =>
        {
            body.Emit(OpCodes.Ldc_I4, fields.Length);
            body.Emit(OpCodes.Newarr, typeof(FletValue));
            for (int payload = 0; payload < fields.Length; payload++)
            {
                body.Emit(OpCodes.Dup);
                body.Emit(OpCodes.Ldc_I4, payload);
                body.Emit(OpCodes.Ldarg_0);
                body.Emit(OpCodes.Ldfld, fields[payload]);
                DynamicMethodEmitter.EmitConversion(body, payloadTypes[payload], IlValueType.Dynamic);
                body.Emit(OpCodes.Stelem, typeof(FletValue));
            }
            body.Emit(OpCodes.Ret);
        });

        return new IlEnumVariantLayout(variant, index, type, fields, payloadTypes, constructor, variantName, singleton);
    }

    /// <summary>A payload is typed by its contract when that is a scalar, which the construction checks.</summary>
    private static IlValueType MapPayloadType(string typeName) =>
        TypedBytecodeLowerer.TryMapType(typeName, out IlValueType scalar) &&
        (scalar.IsNumeric || scalar.IsBoolean || scalar.IsString)
            ? scalar
            : IlValueType.Dynamic;

    /// <summary>An override a generated subclass may override again.</summary>
    private static void OverrideOpen(TypeBuilder type, MethodInfo baseMethod, Action<ILGenerator> body)
    {
        MethodAttributes visibility = baseMethod.IsPublic ? MethodAttributes.Public : MethodAttributes.Assembly;
        MethodBuilder method = type.DefineMethod(
            baseMethod.Name,
            visibility | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            baseMethod.ReturnType,
            baseMethod.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
        body(method.GetILGenerator());
        type.DefineMethodOverride(method, baseMethod);
    }
    private readonly HashSet<int> _valueStructIds = [];

    /// <summary>
    /// Makes a struct a .NET value type for the rest of this compilation. Only the struct analysis calls it,
    /// once it has proven that no code can observe the difference from the shared object the virtual machine
    /// holds.
    /// </summary>
    public void EnableValueStructs(IEnumerable<int> classIds) => _valueStructIds.UnionWith(classIds);

    /// <summary>Returns every struct to the object form, for a value-struct compilation that did not lower.</summary>
    public void DisableValueStructs() => _valueStructIds.Clear();

    public bool HasValueStructs => _valueStructIds.Count > 0;

    /// <summary>The value layout of a struct the analysis enabled, or null.</summary>
    public IlStructLayout? GetStruct(int classId)
    {
        if (!_valueStructIds.Contains(classId))
            return null;
        if (_structs.TryGetValue(classId, out IlStructLayout? existing))
            return existing;
        if (_created)
            return null;
        IlStructLayout layout = DefineStruct(_module.Classes[classId]);
        _structs.Add(classId, layout);
        return layout;
    }

    public AssemblyBuilder Assembly { get; }

    public ModuleBuilder Module { get; }

    public int AssemblyId { get; }

    /// <summary>Starts a generated type set for a module. No type is defined until something asks for it.</summary>
    public static IlGeneratedTypes Create(BytecodeModule module) => new(module);

    /// <summary>The layout of a record, or null when it is kept as a dynamic value.</summary>
    public IlRecordLayout? GetRecord(int recordId)
    {
        if ((uint)recordId >= (uint)_records.Length)
            return null;
        if (_recordResolved[recordId])
            return _records[recordId];
        if (_created)
            return null;

        // A record reached again while its own layout is being built holds itself, directly or through other
        // records. A struct cannot contain itself, so the field that closes the cycle stays a dynamic value
        // (null is returned to it here) and the records on the cycle keep a finite layout.
        if (_recordInProgress[recordId])
            return null;
        IlRecordLayout layout;
        _recordInProgress[recordId] = true;
        try
        {
            layout = DefineRecord(_module.Records[recordId]);
        }
        finally
        {
            _recordInProgress[recordId] = false;
        }
        _records[recordId] = layout;
        _recordResolved[recordId] = true;
        return layout;
    }

    /// <summary>
    /// Resolves a written type name to the nominal type the generated code carries it in. Only a name that
    /// denotes exactly one record — its runtime key, or a display name no other record shares — resolves, then a
    /// class, then an enum; a nullable name never does, since a struct cannot hold null.
    /// </summary>
    public bool TryResolve(string? typeName, out IlValueType type)
    {
        type = default;
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return false;

        if (_module.TryGetRecordDefinition(typeName, out FletRecordDefinition? byKey) &&
            byKey!.RuntimeTypeKey.Length > 0)
        {
            return TryRecordType(byKey.Id, out type);
        }

        int classMatch = -1;
        for (int index = 0; index < _module.Classes.Count; index++)
        {
            if (!string.Equals(_module.Classes[index].Name, typeName, StringComparison.Ordinal))
                continue;
            if (classMatch >= 0)
                return false;
            classMatch = index;
        }
        if (classMatch >= 0)
        {
            if (_module.Records.Any(record => string.Equals(record.Name, typeName, StringComparison.Ordinal)))
                return false;
            if (GetStruct(classMatch) is { } structLayout)
            {
                type = IlValueType.FromNominal(structLayout);
                return true;
            }
            if (GetClass(classMatch) is not { } classLayout)
                return false;
            type = IlValueType.FromNominal(classLayout);
            return true;
        }

        int match = -1;
        for (int index = 0; index < _module.Records.Count; index++)
        {
            if (!string.Equals(_module.Records[index].Name, typeName, StringComparison.Ordinal))
                continue;
            if (match >= 0)
                return false;
            match = index;
        }
        if (match < 0)
            return TryResolveEnum(typeName, out type);
        if (_module.Classes.Any(candidate => string.Equals(candidate.Name, typeName, StringComparison.Ordinal)))
            return false;
        return TryRecordType(match, out type);
    }

    private bool TryRecordType(int recordId, out IlValueType type)
    {
        IlRecordLayout? layout = GetRecord(recordId);
        type = layout is null ? default : IlValueType.FromNominal(layout);
        return layout is not null;
    }

    /// <summary>
    /// Finishes every type that was defined, in an order the runtime can load: a struct before any struct that
    /// embeds it, every struct before the boxes, and the boxes before the module's functions run.
    /// </summary>
    public void CreateTypes()
    {
        if (_created)
            return;
        _created = true;

        HashSet<IlRecordLayout> createdValues = [];
        foreach (IlRecordLayout? layout in _records)
        {
            if (layout is not null)
                CreateValueType(layout, createdValues);
        }

        foreach (IlRecordLayout? layout in _records)
        {
            if (layout is null)
                continue;
            layout.CreatedBoxType = layout.BoxType.CreateType()!;
            layout.CreatedBoxType
                .GetField(IlRecordLayout.DefinitionFieldName, BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, layout.Definition);
        }

        foreach (IlClassLayout? layout in _classes)
        {
            if (layout is not null)
                CreateClassType(layout);
        }

        foreach (IlEnumLayout layout in _enums.Values)
        {
            Type createdBase = layout.BaseType.CreateType()!;
            createdBase.GetField("EnumNameValue", BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, layout.Definition.Name);
            foreach (IlEnumVariantLayout variant in layout.Classes)
            {
                Type created = variant.Type.CreateType()!;
                created.GetField("VariantNameValue", BindingFlags.Public | BindingFlags.Static)!
                    .SetValue(null, variant.Definition.Name);
                if (variant.SingletonField is not null)
                {
                    created.GetField("Instance", BindingFlags.Public | BindingFlags.Static)!
                        .SetValue(null, Activator.CreateInstance(created));
                }
            }
        }

        foreach (IlStructLayout layout in _structs.Values)
        {
            layout.CreatedValueType = layout.ValueType.CreateType()!;
            layout.CreatedBoxType = layout.BoxType.CreateType()!;
            layout.CreatedBoxType
                .GetField(IlStructLayout.DefinitionFieldName, BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, layout.Definition);
        }
    }

    private static void CreateClassType(IlClassLayout layout)
    {
        if (layout.CreatedType is not null)
            return;
        if (layout.Base is not null)
            CreateClassType(layout.Base);
        layout.CreatedType = layout.Type.CreateType()!;
        layout.CreatedType
            .GetField(IlClassLayout.DefinitionFieldName, BindingFlags.Public | BindingFlags.Static)!
            .SetValue(null, layout.Definition);
    }

    /// <summary>Gives every generated class its owner: the execution context its objects belong to.</summary>
    public void AttachContext(IlDynamicOperations.IlExecutionContext owner)
    {
        foreach (IlClassLayout? layout in _classes)
        {
            layout?.CreatedType!
                .GetField(IlClassLayout.OwnerFieldName, BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, owner);
        }
        foreach (IlStructLayout layout in _structs.Values)
        {
            layout.CreatedBoxType!
                .GetField(IlStructLayout.OwnerFieldName, BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, owner);
        }
    }

    /// <summary>
    /// The layout of a class, or null when its objects stay the virtual machine's array form: an interface, a
    /// class extending the built-in Error, or a class whose base has no layout. A struct is a class here too:
    /// its objects are copied where the virtual machine copies them, by the generated <c>Copy</c>. A class with a layout derives from its base's generated class, so a field of the base is one
    /// .NET field for the whole hierarchy.
    /// </summary>
    public IlClassLayout? GetClass(int classId)
    {
        if ((uint)classId >= (uint)_classes.Length || _valueStructIds.Contains(classId))
            return null;
        if (_classResolved[classId])
            return _classes[classId];
        if (_created)
            return null;
        _classResolved[classId] = true;

        FletClass definition = _module.Classes[classId];
        if (definition.IsInterface ||
            definition.AssignableTypeNames.Contains(FletTypeFacts.Error, StringComparer.Ordinal))
        {
            return null;
        }
        IlClassLayout? baseLayout = null;
        if (definition.BaseClassId is int baseId)
        {
            baseLayout = GetClass(baseId);
            if (baseLayout is null)
                return null;
        }

        IlClassLayout layout = DefineClass(definition, baseLayout);
        _classes[classId] = layout;
        return layout;
    }

    private IlClassLayout DefineClass(FletClass definition, IlClassLayout? baseLayout)
    {
        TypeAttributes attributes = TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.BeforeFieldInit;
        if (definition.IsAbstract)
            attributes |= TypeAttributes.Abstract;
        else if (!_module.Classes.Any(candidate => candidate.BaseClassId == definition.Id))
            attributes |= TypeAttributes.Sealed;
        TypeBuilder type = Module.DefineType(
            $"FrogletObject_{definition.Id}_{DynamicMethodEmitter.SanitizeName(definition.Name)}",
            attributes,
            baseLayout?.Type ?? typeof(FletObject));
        IlClassLayout layout = new(definition, type, baseLayout);

        int inherited = baseLayout?.Fields.Length ?? 0;
        FieldBuilder[] fields = new FieldBuilder[definition.Fields.Count];
        IlValueType[] fieldTypes = new IlValueType[definition.Fields.Count];
        for (int slot = 0; slot < fields.Length; slot++)
        {
            if (slot < inherited)
            {
                fields[slot] = baseLayout!.Fields[slot];
                fieldTypes[slot] = baseLayout.FieldTypes[slot];
                continue;
            }
            fieldTypes[slot] = MapObjectFieldType(definition.Fields[slot]);
            fields[slot] = type.DefineField(
                $"F{slot}_{DynamicMethodEmitter.SanitizeName(definition.Fields[slot].Name)}",
                fieldTypes[slot].ClrType,
                FieldAttributes.Public);
        }
        layout.Fields = fields;
        layout.FieldTypes = fieldTypes;
        layout.DefinitionField = type.DefineField(
            IlClassLayout.DefinitionFieldName, typeof(FletClass), FieldAttributes.Public | FieldAttributes.Static);
        layout.OwnerField = type.DefineField(
            IlClassLayout.OwnerFieldName, typeof(IFletObjectRuntime), FieldAttributes.Public | FieldAttributes.Static);

        DefineClassMembers(layout, inherited);
        return layout;
    }

    /// <summary>
    /// A field is typed when its contract is a scalar and its default already is a value of that scalar, so
    /// the typed field starts with exactly what the virtual machine's field starts with. A default that is not
    /// — a field initialised by <c>init</c>, starting as Null — keeps the field dynamic, as does every other
    /// contract.
    /// </summary>
    private static IlValueType MapObjectFieldType(FletField field)
    {
        if (field.DefaultKind != FletFieldDefaultKind.Value || field.TypeName is null ||
            !TypedBytecodeLowerer.TryMapType(field.RuntimeTypeName ?? field.TypeName, out IlValueType scalar))
        {
            return IlValueType.Dynamic;
        }
        FletValue initial = field.DefaultValue;
        bool fits = scalar switch
        {
            { IsBoolean: true } => initial.Kind == FletValueKind.Bool,
            { IsString: true } => initial.Kind == FletValueKind.String,
            { NumericType: { IsInteger: true } numeric } => initial.Kind == FletValueKind.Integer &&
                numeric.Contains(initial.AsInteger()),
            { NumericType: { IsFloatingPoint: true } numeric } =>
                initial.Kind == FletValueKind.Float && numeric.Contains(initial.AsFloat()) ||
                initial.Kind == FletValueKind.Integer,
            _ => false
        };
        return fits ? scalar : IlValueType.Dynamic;
    }

    private static void DefineClassMembers(IlClassLayout layout, int inherited)
    {
        TypeBuilder type = layout.Type;
        ConstructorInfo baseConstructor = layout.Base?.Constructor ?? typeof(FletObject).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, [typeof(long)])!;
        ConstructorBuilder constructor = type.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            [typeof(long)]);
        ILGenerator il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, baseConstructor);
        // The fields start in slot order, a base's first, so a default collection draws its identity at the
        // point the virtual machine draws it.
        for (int slot = inherited; slot < layout.Fields.Length; slot++)
        {
            il.Emit(OpCodes.Ldarg_0);
            IlValueType fieldType = layout.FieldTypes[slot];
            if (fieldType.IsDynamic)
            {
                il.Emit(OpCodes.Ldsfld, layout.OwnerField);
                il.Emit(OpCodes.Ldsfld, layout.DefinitionField);
                il.Emit(OpCodes.Ldc_I4, slot);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.FieldDefault)));
            }
            else
            {
                EmitScalarDefault(il, fieldType, layout.Definition.Fields[slot].DefaultValue);
            }
            il.Emit(OpCodes.Stfld, layout.Fields[slot]);
        }
        il.Emit(OpCodes.Ret);
        layout.Constructor = constructor;

        MethodBuilder isBoxed = type.DefineMethod(
            "IsBoxed",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            typeof(bool),
            [typeof(FletValue)]);
        ILGenerator test = isBoxed.GetILGenerator();
        test.Emit(OpCodes.Ldarga_S, (byte)0);
        test.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        test.Emit(OpCodes.Isinst, type);
        test.Emit(OpCodes.Ldnull);
        test.Emit(OpCodes.Cgt_Un);
        test.Emit(OpCodes.Ret);
        layout.IsBoxedMethod = isBoxed;

        MethodBuilder unbox = type.DefineMethod(
            "Unbox",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            type,
            [typeof(FletValue)]);
        ILGenerator cast = unbox.GetILGenerator();
        cast.Emit(OpCodes.Ldarga_S, (byte)0);
        cast.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        cast.Emit(OpCodes.Castclass, type);
        cast.Emit(OpCodes.Ret);
        layout.UnboxMethod = unbox;

        if (layout.Definition.IsAbstract)
            return;

        OverrideDefinitionAndOwner(type, layout.DefinitionField, layout.OwnerField);
        Override(type, typeof(FletObject).GetMethod(nameof(FletObject.GetField))!, body =>
            EmitFieldSlotSwitch(body, layout.Fields.Length, slot =>
            {
                body.Emit(OpCodes.Ldarg_0);
                body.Emit(OpCodes.Ldfld, layout.Fields[slot]);
                DynamicMethodEmitter.EmitConversion(body, layout.FieldTypes[slot], IlValueType.Dynamic);
                body.Emit(OpCodes.Ret);
            }));
        Override(type, typeof(FletObject).GetMethod(nameof(FletObject.SetField))!, body =>
            EmitFieldSlotSwitch(body, layout.Fields.Length, slot =>
            {
                body.Emit(OpCodes.Ldarg_0);
                body.Emit(OpCodes.Ldarg_2);
                DynamicMethodEmitter.EmitConversion(body, IlValueType.Dynamic, layout.FieldTypes[slot]);
                body.Emit(OpCodes.Stfld, layout.Fields[slot]);
                body.Emit(OpCodes.Ret);
            }));
        Override(type, typeof(FletObject).GetMethod(nameof(FletObject.Copy))!, body =>
        {
            LocalBuilder copy = body.DeclareLocal(type);
            body.Emit(OpCodes.Ldarg_1);
            body.Emit(OpCodes.Newobj, constructor);
            body.Emit(OpCodes.Stloc, copy);
            for (int slot = 0; slot < layout.Fields.Length; slot++)
            {
                body.Emit(OpCodes.Ldloc, copy);
                if (layout.FieldTypes[slot].IsDynamic)
                {
                    body.Emit(OpCodes.Ldsfld, layout.OwnerField);
                    body.Emit(OpCodes.Ldarg_0);
                    body.Emit(OpCodes.Ldfld, layout.Fields[slot]);
                    body.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.CopyFieldValue)));
                }
                else
                {
                    body.Emit(OpCodes.Ldarg_0);
                    body.Emit(OpCodes.Ldfld, layout.Fields[slot]);
                }
                body.Emit(OpCodes.Stfld, layout.Fields[slot]);
            }
            body.Emit(OpCodes.Ldloc, copy);
            body.Emit(OpCodes.Ret);
        });

    }

    /// <summary>
    /// A struct as a .NET value type of typed fields, and the <see cref="FletObject"/> it is boxed into when it
    /// has to become a dynamic value. The box is the heap object the virtual machine would hold, so a dynamic
    /// path — a list element, an interface receiver — mutates it in place exactly as the VM mutates its object.
    /// </summary>
    private IlStructLayout DefineStruct(FletClass definition)
    {
        string suffix = $"{definition.Id}_{DynamicMethodEmitter.SanitizeName(definition.Name)}";
        TypeBuilder valueType = Module.DefineType(
            $"FrogletStruct_{suffix}",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout |
            TypeAttributes.BeforeFieldInit,
            typeof(ValueType));
        TypeBuilder boxType = Module.DefineType(
            $"FrogletStructBox_{suffix}",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            typeof(FletObject));
        IlStructLayout layout = new(definition, valueType, boxType);
        layout.FieldTypes = definition.Fields.Select(MapObjectFieldType).ToArray();
        layout.Fields = definition.Fields
            .Select((field, slot) => valueType.DefineField(
                $"F{slot}_{DynamicMethodEmitter.SanitizeName(field.Name)}",
                layout.FieldTypes[slot].ClrType,
                FieldAttributes.Public))
            .ToArray();
        layout.BoxValueField = boxType.DefineField(
            IlStructLayout.ValueFieldName, valueType, FieldAttributes.Public);
        layout.DefinitionField = boxType.DefineField(
            IlStructLayout.DefinitionFieldName, typeof(FletClass), FieldAttributes.Public | FieldAttributes.Static);
        layout.OwnerField = boxType.DefineField(
            IlStructLayout.OwnerFieldName,
            typeof(IlDynamicOperations.IlExecutionContext),
            FieldAttributes.Public | FieldAttributes.Static);
        DefineStructMembers(layout);
        return layout;
    }

    private static void DefineStructMembers(IlStructLayout layout)
    {
        TypeBuilder box = layout.BoxType;
        Type context = typeof(IlDynamicOperations.IlExecutionContext);
        ConstructorBuilder constructor = box.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            [typeof(long), layout.ValueType]);
        ILGenerator il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(FletObject).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, [typeof(long)])!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Stfld, layout.BoxValueField);
        il.Emit(OpCodes.Ret);

        // New: the struct CreateObject builds — an identity drawn, then every field at its default in slot
        // order, a default collection drawing its own identity, as the virtual machine's constructor does.
        MethodBuilder create = box.DefineMethod(
            "New", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            layout.ValueType, Type.EmptyTypes);
        il = create.GetILGenerator();
        LocalBuilder created = il.DeclareLocal(layout.ValueType);
        il.Emit(OpCodes.Ldsfld, layout.OwnerField);
        il.Emit(OpCodes.Call, context.GetMethod(nameof(IlDynamicOperations.IlExecutionContext.NextIdentity))!);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldloca, created);
        il.Emit(OpCodes.Initobj, layout.ValueType);
        for (int slot = 0; slot < layout.Fields.Length; slot++)
        {
            il.Emit(OpCodes.Ldloca, created);
            if (layout.FieldTypes[slot].IsDynamic)
            {
                il.Emit(OpCodes.Ldsfld, layout.OwnerField);
                il.Emit(OpCodes.Ldsfld, layout.DefinitionField);
                il.Emit(OpCodes.Ldc_I4, slot);
                il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.FieldDefault)));
            }
            else
            {
                EmitScalarDefault(il, layout.FieldTypes[slot], layout.Definition.Fields[slot].DefaultValue);
            }
            il.Emit(OpCodes.Stfld, layout.Fields[slot]);
        }
        il.Emit(OpCodes.Ldloc, created);
        il.Emit(OpCodes.Ret);
        layout.NewMethod = create;

        // CopyOf: what CopyValue makes of a struct. The virtual machine draws an identity, builds an object
        // whose default collections each draw one and are then dropped, and copies every field, a nested
        // struct object copying itself in turn. The identities are drawn here without the throwaway objects.
        int defaultCollections = layout.Definition.Fields.Count(field => field.DefaultKind != FletFieldDefaultKind.Value);
        MethodBuilder copyOf = box.DefineMethod(
            "CopyOf", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            layout.ValueType, [layout.ValueType]);
        il = copyOf.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, layout.OwnerField);
        il.Emit(OpCodes.Ldc_I4, 1 + defaultCollections);
        il.Emit(OpCodes.Call, context.GetMethod(nameof(IlDynamicOperations.IlExecutionContext.AdvanceIdentity))!);
        EmitCopyDynamicFields(il, layout, () => il.Emit(OpCodes.Ldarga_S, (byte)0));
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ret);
        layout.CopyOfMethod = copyOf;

        MethodBuilder boxValue = box.DefineMethod(
            "Box", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            typeof(FletValue), [layout.ValueType]);
        il = boxValue.GetILGenerator();
        il.Emit(OpCodes.Ldc_I8, 0L);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Newobj, constructor);
        il.Emit(OpCodes.Call, IlTypedOperations.FromObjectMethod);
        il.Emit(OpCodes.Ret);
        layout.BoxMethod = boxValue;

        MethodBuilder isBoxed = box.DefineMethod(
            "IsBoxed", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            typeof(bool), [typeof(FletValue)]);
        il = isBoxed.GetILGenerator();
        il.Emit(OpCodes.Ldarga_S, (byte)0);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Isinst, box);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Cgt_Un);
        il.Emit(OpCodes.Ret);
        layout.IsBoxedMethod = isBoxed;

        // Unbox: the struct held by a box, or one read field by field from the virtual machine's object form.
        MethodBuilder unbox = box.DefineMethod(
            "Unbox", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            layout.ValueType, [typeof(FletValue)]);
        il = unbox.GetILGenerator();
        Label slow = il.DefineLabel();
        LocalBuilder read = il.DeclareLocal(layout.ValueType);
        LocalBuilder source = il.DeclareLocal(typeof(FletObject));
        il.Emit(OpCodes.Ldarga_S, (byte)0);
        il.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        il.Emit(OpCodes.Isinst, box);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brfalse, slow);
        il.Emit(OpCodes.Ldfld, layout.BoxValueField);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldsfld, layout.DefinitionField);
        il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.ExpectObject)));
        il.Emit(OpCodes.Stloc, source);
        il.Emit(OpCodes.Ldloca, read);
        il.Emit(OpCodes.Initobj, layout.ValueType);
        for (int slot = 0; slot < layout.Fields.Length; slot++)
        {
            il.Emit(OpCodes.Ldloca, read);
            il.Emit(OpCodes.Ldloc, source);
            il.Emit(OpCodes.Ldc_I4, slot);
            il.Emit(OpCodes.Callvirt, typeof(FletObject).GetMethod(nameof(FletObject.GetField))!);
            DynamicMethodEmitter.EmitConversion(il, IlValueType.Dynamic, layout.FieldTypes[slot]);
            il.Emit(OpCodes.Stfld, layout.Fields[slot]);
        }
        il.Emit(OpCodes.Ldloc, read);
        il.Emit(OpCodes.Ret);
        layout.UnboxMethod = unbox;

        OverrideDefinitionAndOwner(box, layout.DefinitionField, layout.OwnerField);
        Override(box, typeof(FletObject).GetMethod(nameof(FletObject.GetField))!, body =>
            EmitFieldSlotSwitch(body, layout.Fields.Length, slot =>
            {
                body.Emit(OpCodes.Ldarg_0);
                body.Emit(OpCodes.Ldflda, layout.BoxValueField);
                body.Emit(OpCodes.Ldfld, layout.Fields[slot]);
                DynamicMethodEmitter.EmitConversion(body, layout.FieldTypes[slot], IlValueType.Dynamic);
                body.Emit(OpCodes.Ret);
            }));
        Override(box, typeof(FletObject).GetMethod(nameof(FletObject.SetField))!, body =>
            EmitFieldSlotSwitch(body, layout.Fields.Length, slot =>
            {
                body.Emit(OpCodes.Ldarg_0);
                body.Emit(OpCodes.Ldflda, layout.BoxValueField);
                body.Emit(OpCodes.Ldarg_2);
                DynamicMethodEmitter.EmitConversion(body, IlValueType.Dynamic, layout.FieldTypes[slot]);
                body.Emit(OpCodes.Stfld, layout.Fields[slot]);
                body.Emit(OpCodes.Ret);
            }));
        // Copy: the runtime's CopyValue on a boxed struct, which has drawn the identity already.
        Override(box, typeof(FletObject).GetMethod(nameof(FletObject.Copy))!, body =>
        {
            LocalBuilder value = body.DeclareLocal(layout.ValueType);
            body.Emit(OpCodes.Ldsfld, layout.OwnerField);
            body.Emit(OpCodes.Ldc_I4, defaultCollections);
            body.Emit(OpCodes.Call, context.GetMethod(nameof(IlDynamicOperations.IlExecutionContext.AdvanceIdentity))!);
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldfld, layout.BoxValueField);
            body.Emit(OpCodes.Stloc, value);
            EmitCopyDynamicFields(body, layout, () => body.Emit(OpCodes.Ldloca, value));
            body.Emit(OpCodes.Ldarg_1);
            body.Emit(OpCodes.Ldloc, value);
            body.Emit(OpCodes.Newobj, constructor);
            body.Emit(OpCodes.Ret);
        });
    }

    /// <summary>Replaces every dynamic field of the struct at the address pushed by its own copy.</summary>
    private static void EmitCopyDynamicFields(ILGenerator il, IlStructLayout layout, Action loadAddress)
    {
        for (int slot = 0; slot < layout.Fields.Length; slot++)
        {
            if (!layout.FieldTypes[slot].IsDynamic)
                continue;
            loadAddress();
            il.Emit(OpCodes.Ldsfld, layout.OwnerField);
            loadAddress();
            il.Emit(OpCodes.Ldfld, layout.Fields[slot]);
            il.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.CopyFieldValue)));
            il.Emit(OpCodes.Stfld, layout.Fields[slot]);
        }
    }

    private static void EmitScalarDefault(ILGenerator il, IlValueType type, FletValue value)
    {
        if (type.IsBoolean)
        {
            il.Emit(value.AsBoolean() ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            return;
        }
        if (type.IsString)
        {
            il.Emit(OpCodes.Ldstr, value.AsString());
            return;
        }
        FletNumericType numeric = type.NumericType!;
        if (numeric.IsFloatingPoint)
        {
            if (numeric.BitWidth == 32)
                il.Emit(OpCodes.Ldc_R4, (float)value.AsFloat());
            else
                il.Emit(OpCodes.Ldc_R8, value.AsFloat());
            return;
        }
        if (numeric.BitWidth == 64)
            il.Emit(OpCodes.Ldc_I8, value.AsInteger());
        else
            il.Emit(OpCodes.Ldc_I4, unchecked((int)value.AsInteger()));
    }

    private static void CreateValueType(IlRecordLayout layout, HashSet<IlRecordLayout> created)
    {
        if (!created.Add(layout))
            return;
        foreach (IlValueType fieldType in layout.FieldTypes)
        {
            if (fieldType.Nominal is IlRecordLayout nested)
                CreateValueType(nested, created);
        }
        layout.CreatedValueType = layout.ValueType.CreateType()!;
    }

    private IlRecordLayout DefineRecord(FletRecordDefinition definition)
    {
        string suffix = $"{definition.Id}_{DynamicMethodEmitter.SanitizeName(definition.Name)}";
        TypeBuilder valueType = Module.DefineType(
            $"FrogletRecord_{suffix}",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout |
            TypeAttributes.BeforeFieldInit,
            typeof(ValueType));
        TypeBuilder boxType = Module.DefineType(
            $"FrogletRecordBox_{suffix}",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            typeof(FletRecordValue));
        IlRecordLayout layout = new(definition, valueType, boxType);

        IlValueType[] fieldTypes = new IlValueType[definition.Fields.Count];
        FieldBuilder[] fields = new FieldBuilder[definition.Fields.Count];
        for (int index = 0; index < definition.Fields.Count; index++)
        {
            FletRecordFieldDefinition field = definition.Fields[index];
            fieldTypes[index] = MapFieldType(field);
            fields[index] = valueType.DefineField(
                $"F{index}_{DynamicMethodEmitter.SanitizeName(field.Name)}",
                fieldTypes[index].ClrType,
                FieldAttributes.Public);
        }
        layout.FieldTypes = fieldTypes;
        layout.Fields = fields;

        ConstructorBuilder valueConstructor = valueType.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            fieldTypes.Select(fieldType => fieldType.ClrType).ToArray());
        ILGenerator constructor = valueConstructor.GetILGenerator();
        for (int index = 0; index < fields.Length; index++)
        {
            constructor.Emit(OpCodes.Ldarg_0);
            constructor.Emit(OpCodes.Ldarg, index + 1);
            constructor.Emit(OpCodes.Stfld, fields[index]);
        }
        constructor.Emit(OpCodes.Ret);
        layout.ValueConstructor = valueConstructor;

        DefineBox(layout);
        return layout;
    }

    /// <summary>
    /// A field is typed by its contract, which the record's construction checks: a scalar contract becomes the
    /// scalar, a record contract the record's struct, anything else — nullable, a class, a collection, Any —
    /// stays a dynamic value.
    /// </summary>
    private IlValueType MapFieldType(FletRecordFieldDefinition field)
    {
        string typeName = field.RuntimeTypeName ?? field.TypeName;
        if (TypedBytecodeLowerer.TryMapType(typeName, out IlValueType scalar) &&
            (scalar.IsNumeric || scalar.IsBoolean || scalar.IsString))
        {
            return scalar;
        }
        if (!typeName.EndsWith('?') &&
            _module.TryGetRecordDefinition(typeName, out FletRecordDefinition? nested) &&
            GetRecord(nested!.Id) is { } nestedLayout)
        {
            return IlValueType.FromNominal(nestedLayout);
        }
        return IlValueType.Dynamic;
    }

    private static void DefineBox(IlRecordLayout layout)
    {
        TypeBuilder box = layout.BoxType;
        FieldBuilder valueField = box.DefineField(IlRecordLayout.ValueFieldName, layout.ValueType, FieldAttributes.Public);
        FieldBuilder definitionField = box.DefineField(
            IlRecordLayout.DefinitionFieldName,
            typeof(FletRecordDefinition),
            FieldAttributes.Public | FieldAttributes.Static);
        layout.BoxValueField = valueField;
        layout.DefinitionField = definitionField;

        ConstructorBuilder constructor = box.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName,
            CallingConventions.Standard,
            [layout.ValueType]);
        ILGenerator il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(FletRecordValue).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, valueField);
        il.Emit(OpCodes.Ret);
        layout.BoxConstructor = constructor;

        Override(box, typeof(FletRecordValue).GetProperty(nameof(FletRecordValue.Definition))!.GetMethod!, il =>
        {
            il.Emit(OpCodes.Ldsfld, definitionField);
            il.Emit(OpCodes.Ret);
        });
        Override(box, typeof(FletRecordValue).GetProperty(nameof(FletRecordValue.Count))!.GetMethod!, il =>
        {
            il.Emit(OpCodes.Ldc_I4, layout.Fields.Length);
            il.Emit(OpCodes.Ret);
        });
        Override(box, typeof(FletRecordValue).GetMethod(
            "Duplicate", BindingFlags.NonPublic | BindingFlags.Instance)!, il =>
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, valueField);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Ret);
        });
        Override(box, typeof(FletRecordValue).GetMethod(nameof(FletRecordValue.GetField))!, il =>
        {
            Label[] cases = layout.Fields.Select(_ => il.DefineLabel()).ToArray();
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Switch, cases);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, typeof(IlTypedOperations).GetMethod(
                nameof(IlTypedOperations.RecordFieldIndexOutOfRange), BindingFlags.NonPublic | BindingFlags.Static)!);
            il.Emit(OpCodes.Throw);
            for (int index = 0; index < cases.Length; index++)
            {
                il.MarkLabel(cases[index]);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldflda, valueField);
                il.Emit(OpCodes.Ldfld, layout.Fields[index]);
                DynamicMethodEmitter.EmitConversion(il, layout.FieldTypes[index], IlValueType.Dynamic);
                il.Emit(OpCodes.Ret);
            }
        });

        // Unbox: one type test on the value's reference for a record this module built, and the definition
        // check plus a field-by-field read for one that arrived from elsewhere.
        MethodBuilder slowUnbox = box.DefineMethod(
            "UnboxSlow",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            layout.ValueType,
            [typeof(FletValue)]);
        ILGenerator slow = slowUnbox.GetILGenerator();
        LocalBuilder record = slow.DeclareLocal(typeof(FletRecordValue));
        slow.Emit(OpCodes.Ldarg_0);
        slow.Emit(OpCodes.Ldsfld, definitionField);
        slow.Emit(OpCodes.Call, typeof(IlTypedOperations).GetMethod(
            nameof(IlTypedOperations.ExpectRecord), BindingFlags.NonPublic | BindingFlags.Static)!);
        slow.Emit(OpCodes.Stloc, record);
        for (int index = 0; index < layout.Fields.Length; index++)
        {
            slow.Emit(OpCodes.Ldloc, record);
            slow.Emit(OpCodes.Ldc_I4, index);
            slow.Emit(OpCodes.Callvirt, typeof(FletRecordValue).GetMethod(nameof(FletRecordValue.GetField))!);
            DynamicMethodEmitter.EmitConversion(slow, IlValueType.Dynamic, layout.FieldTypes[index]);
        }
        slow.Emit(OpCodes.Newobj, layout.ValueConstructor);
        slow.Emit(OpCodes.Ret);

        MethodBuilder unbox = box.DefineMethod(
            "Unbox",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            layout.ValueType,
            [typeof(FletValue)]);
        ILGenerator fast = unbox.GetILGenerator();
        Label slowPath = fast.DefineLabel();
        fast.Emit(OpCodes.Ldarga_S, (byte)0);
        fast.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        fast.Emit(OpCodes.Isinst, box);
        fast.Emit(OpCodes.Dup);
        fast.Emit(OpCodes.Brfalse_S, slowPath);
        fast.Emit(OpCodes.Ldfld, valueField);
        fast.Emit(OpCodes.Ret);
        fast.MarkLabel(slowPath);
        fast.Emit(OpCodes.Pop);
        fast.Emit(OpCodes.Ldarg_0);
        fast.Emit(OpCodes.Call, slowUnbox);
        fast.Emit(OpCodes.Ret);
        layout.UnboxMethod = unbox;

        // Is: whether a dynamic value already is a box of this record, the test a checked conversion makes
        // before it pays for the full contract.
        MethodBuilder isBoxed = box.DefineMethod(
            "IsBoxed",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            typeof(bool),
            [typeof(FletValue)]);
        ILGenerator test = isBoxed.GetILGenerator();
        test.Emit(OpCodes.Ldarga_S, (byte)0);
        test.Emit(OpCodes.Ldfld, IlTypedOperations.FletValueReferenceField);
        test.Emit(OpCodes.Isinst, box);
        test.Emit(OpCodes.Ldnull);
        test.Emit(OpCodes.Cgt_Un);
        test.Emit(OpCodes.Ret);
        layout.IsBoxedMethod = isBoxed;
    }

    /// <summary>
    /// The body of <see cref="FletObject.GetField"/> or <see cref="FletObject.SetField"/>: a switch on the slot
    /// (argument 1) that refuses an index past the fields, and <paramref name="emitSlot"/> for each field's case,
    /// which ends with its own return.
    /// </summary>
    private static void EmitFieldSlotSwitch(ILGenerator body, int fieldCount, Action<int> emitSlot)
    {
        Label[] cases = Enumerable.Range(0, fieldCount).Select(_ => body.DefineLabel()).ToArray();
        body.Emit(OpCodes.Ldarg_1);
        body.Emit(OpCodes.Switch, cases);
        body.Emit(OpCodes.Ldarg_1);
        body.Emit(OpCodes.Call, IlTypedOperations.Method(nameof(IlTypedOperations.ObjectFieldIndexOutOfRange)));
        body.Emit(OpCodes.Throw);
        for (int slot = 0; slot < cases.Length; slot++)
        {
            body.MarkLabel(cases[slot]);
            emitSlot(slot);
        }
    }

    /// <summary>The class definition and the owner a generated object answers: two static fields of its type.</summary>
    private static void OverrideDefinitionAndOwner(TypeBuilder type, FieldInfo definitionField, FieldInfo ownerField)
    {
        Override(type, typeof(FletObject).GetProperty(nameof(FletObject.ClassDefinition))!.GetMethod!, body =>
        {
            body.Emit(OpCodes.Ldsfld, definitionField);
            body.Emit(OpCodes.Ret);
        });
        Override(type, typeof(FletObject).GetProperty(nameof(FletObject.Owner))!.GetMethod!, body =>
        {
            body.Emit(OpCodes.Ldsfld, ownerField);
            body.Emit(OpCodes.Ret);
        });
    }

    private static void Override(TypeBuilder type, MethodInfo baseMethod, Action<ILGenerator> body)
    {
        MethodAttributes visibility = baseMethod.IsPublic ? MethodAttributes.Public : MethodAttributes.Assembly;
        // A class some other generated class derives from overrides again below it, so only a sealed type's
        // override may be final.
        MethodAttributes final = type.IsSealed ? MethodAttributes.Final : 0;
        MethodBuilder method = type.DefineMethod(
            baseMethod.Name,
            visibility | MethodAttributes.Virtual | MethodAttributes.HideBySig | final,
            baseMethod.ReturnType,
            baseMethod.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
        body(method.GetILGenerator());
        type.DefineMethodOverride(method, baseMethod);
    }
}

/// <summary>How the generated module holds one record type.</summary>
internal sealed class IlRecordLayout(FletRecordDefinition definition, TypeBuilder valueType, TypeBuilder boxType)
    : IlNominalType(definition.Name)
{
    internal const string ValueFieldName = "Value";
    internal const string DefinitionFieldName = "Definition";

    public FletRecordDefinition Definition { get; } = definition;

    /// <summary>The struct of typed fields a slot holds.</summary>
    public TypeBuilder ValueType { get; } = valueType;

    /// <summary>The <see cref="FletRecordValue"/> subclass the struct is boxed into to become dynamic.</summary>
    public TypeBuilder BoxType { get; } = boxType;

    public override Type SlotType => ValueType;

    public IlValueType[] FieldTypes { get; set; } = [];

    public FieldBuilder[] Fields { get; set; } = [];

    public ConstructorBuilder ValueConstructor { get; set; } = null!;

    public ConstructorBuilder BoxConstructor { get; set; } = null!;

    public FieldBuilder BoxValueField { get; set; } = null!;

    public FieldBuilder DefinitionField { get; set; } = null!;

    /// <summary><c>static Value Unbox(FletValue)</c>: the struct of a record of this definition, or FLET2005.</summary>
    public MethodBuilder UnboxMethod { get; set; } = null!;

    /// <summary><c>static bool IsBoxed(FletValue)</c>: whether the value already is this record's box.</summary>
    public MethodBuilder IsBoxedMethod { get; set; } = null!;

    public Type? CreatedValueType { get; set; }

    public Type? CreatedBoxType { get; set; }

    /// <summary>Boxes the struct on top of the stack into a dynamic value.</summary>
    public void EmitBox(ILGenerator il)
    {
        il.Emit(OpCodes.Newobj, BoxConstructor);
        il.Emit(OpCodes.Call, IlTypedOperations.FromRecordValueMethod);
    }

    /// <summary>Unboxes the dynamic value on top of the stack, refusing a value of any other type.</summary>
    public void EmitUnbox(ILGenerator il) => il.Emit(OpCodes.Call, UnboxMethod);
}

/// <summary>How the generated module holds one class: a subclass of <see cref="FletObject"/> with typed fields.</summary>
internal sealed class IlClassLayout(FletClass definition, TypeBuilder type, IlClassLayout? baseLayout)
    : IlNominalType(definition.Name)
{
    internal const string DefinitionFieldName = "Definition";
    internal const string OwnerFieldName = "Owner";

    public FletClass Definition { get; } = definition;

    public TypeBuilder Type { get; } = type;

    public IlClassLayout? Base { get; } = baseLayout;

    public override Type SlotType => Type;

    /// <summary>The .NET field of every slot, inherited ones included.</summary>
    public FieldBuilder[] Fields { get; set; } = [];

    /// <summary>The IL type each slot is stored as.</summary>
    public IlValueType[] FieldTypes { get; set; } = [];

    public FieldBuilder DefinitionField { get; set; } = null!;

    public FieldBuilder OwnerField { get; set; } = null!;

    /// <summary><c>.ctor(long identity)</c>: an object with every field at its default.</summary>
    public ConstructorBuilder Constructor { get; set; } = null!;

    public MethodBuilder? IsBoxedMethod { get; set; }

    public MethodBuilder? UnboxMethod { get; set; }

    public Type? CreatedType { get; set; }

    /// <summary>Whether this class, or a class deriving from it, is <paramref name="other"/>.</summary>
    public bool DerivesFrom(IlClassLayout other)
    {
        for (IlClassLayout? current = this; current is not null; current = current.Base)
        {
            if (ReferenceEquals(current, other))
                return true;
        }
        return false;
    }
}

/// <summary>How the generated module holds a struct proven safe as a value: a .NET struct, and its box.</summary>
internal sealed class IlStructLayout(FletClass definition, TypeBuilder valueType, TypeBuilder boxType)
    : IlNominalType(definition.Name)
{
    internal const string ValueFieldName = "Value";
    internal const string DefinitionFieldName = "Definition";
    internal const string OwnerFieldName = "Owner";

    public FletClass Definition { get; } = definition;

    public TypeBuilder ValueType { get; } = valueType;

    /// <summary>The <see cref="FletObject"/> subclass the struct lives in once it is dynamic.</summary>
    public TypeBuilder BoxType { get; } = boxType;

    public override Type SlotType => ValueType;

    public FieldBuilder[] Fields { get; set; } = [];

    public IlValueType[] FieldTypes { get; set; } = [];

    public FieldBuilder BoxValueField { get; set; } = null!;

    public FieldBuilder DefinitionField { get; set; } = null!;

    public FieldBuilder OwnerField { get; set; } = null!;

    public MethodBuilder NewMethod { get; set; } = null!;

    public MethodBuilder CopyOfMethod { get; set; } = null!;

    public MethodBuilder BoxMethod { get; set; } = null!;

    public MethodBuilder IsBoxedMethod { get; set; } = null!;

    public MethodBuilder UnboxMethod { get; set; } = null!;

    public Type? CreatedValueType { get; set; }

    public Type? CreatedBoxType { get; set; }
}

/// <summary>How the generated module holds an enum's values.</summary>
internal sealed class IlEnumLayout(FletEnumDefinition definition, TypeBuilder baseType, FieldBuilder enumNameField)
{
    public FletEnumDefinition Definition { get; } = definition;

    /// <summary>The abstract <see cref="FletEnumValue"/> subclass every variant of this enum derives from.</summary>
    public TypeBuilder BaseType { get; } = baseType;

    public FieldBuilder EnumNameField { get; } = enumNameField;

    public IlEnumVariantLayout[] Variants { get; set; } = [];

    /// <summary><c>static bool IsBoxed(FletValue)</c>: whether the value is one of this enum's generated classes.</summary>
    public MethodBuilder IsBoxedMethod { get; init; } = null!;

    public ConstructorBuilder BaseConstructor { get; init; } = null!;

    /// <summary>The second classes of variants holding a scalar payload as that scalar; see <c>GetSpecializedVariant</c>.</summary>
    public List<IlEnumVariantLayout> Specializations { get; } = [];

    /// <summary>
    /// Every generated class of the enum, the specialized ones first: typed code builds those whenever it can, so
    /// they are the likelier answer to a type test.
    /// </summary>
    public IEnumerable<IlEnumVariantLayout> Classes => Specializations.Concat(Variants);

    /// <summary>The classes of one variant, its specialized ones first.</summary>
    public IEnumerable<IlEnumVariantLayout> ClassesOf(int variantIndex) =>
        Classes.Where(variant => variant.Index == variantIndex);

    public IlEnumVariantLayout? FindSpecialization(int variantIndex, IlValueType payloadType) =>
        TryGetSpecializedPayload(payloadType, out IlValueType held)
            ? Specializations.FirstOrDefault(variant => variant.Index == variantIndex && variant.PayloadTypes[0] == held)
            : null;

    /// <summary>
    /// The scalar a specialized payload holds for a value of <paramref name="type"/>: exactly Int, Float, Bool or
    /// String, whose box is always one kind.
    /// </summary>
    public static bool TryGetSpecializedPayload(IlValueType type, out IlValueType held)
    {
        held = type switch
        {
            { IsBoolean: true } => IlValueType.Boolean,
            { IsString: true } => IlValueType.String,
            { IsNumeric: true, NumericType.CanonicalName: FletTypeFacts.Int64 or FletTypeFacts.Float64 } =>
                IlValueType.FromNumeric(type.NumericType!),
            _ => default
        };
        return held.ClrType is not null;
    }
}

/// <summary>
/// An enum value in the refined lowering: the runtime's enum object itself, a <see cref="FletEnumValue"/>
/// reference where the uniform lowering holds a <see cref="FletValue"/>. Any enum object fits the slot — one the
/// virtual machine, a host or another module built included — so entering it converts nothing; what the type adds
/// is the proof that the value meets the contract it is named after: the enum's own name, which every value of
/// the enum meets, or an instantiation of <c>Result</c>, whose payload contract was checked.
/// </summary>
internal sealed class IlEnumType(IlEnumLayout layout, string name) : IlNominalType(name)
{
    public IlEnumLayout Layout { get; } = layout;

    public override Type SlotType => typeof(FletEnumValue);

    /// <summary>Whether the contract is the enum's own name rather than a narrower instantiation.</summary>
    public bool IsWholeEnum => string.Equals(Name, Layout.Definition.Name, StringComparison.Ordinal);
}

/// <summary>One variant: a sealed class with a typed field per payload, or one shared instance when it has none.</summary>
internal sealed record IlEnumVariantLayout(
    FletEnumVariantDefinition Definition,
    int Index,
    TypeBuilder Type,
    FieldBuilder[] PayloadFields,
    IlValueType[] PayloadTypes,
    ConstructorBuilder Constructor,
    FieldBuilder VariantNameField,
    FieldBuilder? SingletonField);
