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
        _recordInProgress[recordId] = true;
        IlRecordLayout layout = DefineRecord(_module.Records[recordId]);
        _recordInProgress[recordId] = false;
        _records[recordId] = layout;
        _recordResolved[recordId] = true;
        return layout;
    }

    /// <summary>
    /// Resolves a written type name to the nominal type the generated code carries it in. Only a name that
    /// denotes exactly one record — its runtime key, or a display name no other record shares — resolves; a
    /// nullable name never does, since a struct cannot hold null.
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

        int match = -1;
        for (int index = 0; index < _module.Records.Count; index++)
        {
            if (!string.Equals(_module.Records[index].Name, typeName, StringComparison.Ordinal))
                continue;
            if (match >= 0)
                return false;
            match = index;
        }
        if (match < 0 || _module.Classes.Any(candidate =>
                string.Equals(candidate.Name, typeName, StringComparison.Ordinal)))
        {
            return false;
        }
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

    private static void Override(TypeBuilder type, MethodInfo baseMethod, Action<ILGenerator> body)
    {
        MethodAttributes visibility = baseMethod.IsPublic ? MethodAttributes.Public : MethodAttributes.Assembly;
        MethodBuilder method = type.DefineMethod(
            baseMethod.Name,
            visibility | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.Final,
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
