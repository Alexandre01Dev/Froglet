using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <remarks>
/// <c>Nominal</c> is set only by the IL tier's refined lowering: the value is a user-defined type the generated
/// module carries in a .NET type of its own (<c>ClrType</c>) rather than as a <see cref="FletValue"/>. The C
/// backend never sees one, since it lowers without refinement.
/// </remarks>
internal readonly record struct IlValueType(
    Type ClrType,
    FletNumericType? NumericType,
    string? DynamicTypeName = null,
    bool IsDynamicReference = false,
    IlNominalType? Nominal = null,
    IlFieldOrigin? FieldOrigin = null)
{
    public static IlValueType Boolean { get; } = new(typeof(bool), null);

    public static IlValueType String { get; } = new(typeof(string), null);

    public static IlValueType Null { get; } = new(typeof(object), null);

    public static IlValueType Void { get; } = new(typeof(void), null);

    public static IlValueType Dynamic { get; } = FromDynamic(FletTypeFacts.Any);

    public static IlValueType FromDynamic(string typeName) =>
        new(typeof(FletValue), null, typeName);

    public static IlValueType FromDynamicReference(IlValueType elementType) =>
        new(typeof(FletValue), null, elementType.DisplayName, true);

    public static IlValueType FromNumeric(FletNumericType numericType) =>
        new(numericType.ClrType, numericType);

    public static IlValueType FromReference(IlValueType elementType)
    {
        if (elementType.IsVoid || elementType.IsReference)
        {
            throw new ArgumentException(
                $"Cannot create a reference to '{elementType.DisplayName}'.",
                nameof(elementType));
        }
        return elementType.Nominal is null
            ? new IlValueType(elementType.ClrType.MakeByRefType(), elementType.NumericType)
            : new IlValueType(
                elementType.ClrType.MakeByRefType(), null, elementType.DynamicTypeName, false, elementType.Nominal);
    }

    /// <summary>A value of a generated .NET type standing for a user-defined Froglet type.</summary>
    public static IlValueType FromNominal(IlNominalType nominal) =>
        new(nominal.SlotType, null, nominal.Name, false, nominal);

    public bool IsNominal => Nominal is not null && !IsReference;

    /// <summary>
    /// The uniform representation of the same value: a nominal value as the dynamic value it boxes to, named
    /// by its type; anything else unchanged.
    /// </summary>
    public IlValueType Widen() => IsElementReference
        ? new IlValueType(typeof(FletValue), null, DynamicTypeName, true)
        : Nominal is not null && (IsNominal || IsManagedReference)
            ? FromDynamic(Nominal.Name)
            : this;

    /// <summary>
    /// A reference to a collection element held as its receiver and index, not yet the runtime's reference
    /// object; its element type is that of the dynamic reference it stands for.
    /// </summary>
    public static IlValueType FromElementReference(IlValueType dynamicReference) =>
        new(typeof(IlElementReference), null, dynamicReference.DynamicTypeName, true, IlElementReferenceType.Instance);

    public bool IsElementReference => Nominal is IlElementReferenceType;

    /// <summary>
    /// A managed reference to a value the generated module holds as a struct: the address of a struct local,
    /// or a struct method's <c>this</c>.
    /// </summary>
    public bool IsNominalReference => IsManagedReference && Nominal is not null;

    /// <summary>This type without the field it may point into: what a parameter of ref type is compared with.</summary>
    public IlValueType WithoutOrigin() => FieldOrigin is null ? this : this with { FieldOrigin = null };

    public bool IsReference => ClrType.IsByRef || IsDynamicReference;

    public bool IsManagedReference => ClrType.IsByRef;

    public bool IsDynamic => !IsReference && ClrType == typeof(FletValue);

    public bool IsBoolean => !IsReference && NumericType is null && ClrType == typeof(bool);

    public bool IsNumeric => !IsReference && NumericType is not null;

    public bool IsString => !IsReference && NumericType is null && ClrType == typeof(string);

    public bool IsNull => !IsReference && NumericType is null && ClrType == typeof(object);

    public bool IsVoid => !IsReference && NumericType is null && ClrType == typeof(void);

    public IlValueType ElementType
    {
        get
        {
            if (!IsReference)
                throw new InvalidOperationException($"'{DisplayName}' is not an IL reference type.");
            if (IsDynamicReference)
                return FromDynamic(DynamicTypeName ?? FletTypeFacts.Any);
            Type elementClrType = ClrType.GetElementType()!;
            return Nominal is null
                ? new IlValueType(elementClrType, NumericType)
                : new IlValueType(elementClrType, null, DynamicTypeName, false, Nominal);
        }
    }

    public string DisplayName => IsReference
        ? $"Ref<{ElementType.DisplayName}>"
        : Nominal is not null
            ? Nominal.Name
        : IsDynamic
            ? DynamicTypeName ?? FletTypeFacts.Any
            : NumericType?.CanonicalName ?? (ClrType == typeof(bool)
        ? FletTypeFacts.Bool
        : ClrType == typeof(string)
            ? FletTypeFacts.String
            : ClrType == typeof(void)
                ? FletTypeFacts.Void
                : FletTypeFacts.Null);
}

/// <summary>
/// The object field a managed reference points into, in the IL tier's refined lowering: a store through it
/// must meet the field's contract, as the virtual machine checks it on every store through a field reference.
/// </summary>
internal sealed record IlFieldOrigin(
    FletClass Definition,
    int Slot,
    System.Reflection.Emit.FieldBuilder Field,
    IlValueType Storage,
    System.Reflection.Emit.FieldBuilder DefinitionField);

/// <summary>The kind every element reference shares: it has no layout, only a .NET struct of its own.</summary>
internal sealed class IlElementReferenceType() : IlNominalType("Ref")
{
    public static IlElementReferenceType Instance { get; } = new();

    public override Type SlotType => typeof(IlElementReference);
}

/// <summary>
/// A user-defined Froglet type the IL tier represents with a .NET type it generates. One instance per type per
/// compilation, so reference equality is type identity.
/// </summary>
internal abstract class IlNominalType(string name)
{
    /// <summary>The Froglet display name, used in messages and when the value is widened.</summary>
    public string Name { get; } = name;

    /// <summary>The .NET type a slot holding such a value has.</summary>
    public abstract Type SlotType { get; }

    public override string ToString() => Name;
}

internal sealed record TypedFunction(
    FletFunction Function,
    int EndPoint,
    IlValueType[] ParameterTypes,
    IlValueType ReturnType,
    IlValueType?[] LocalTypes,
    IlValueType?[] GlobalTypes,
    FlowState?[] States);

/// <remarks>
/// The globals are shared between a state and its clones until one of them writes one (<see cref="SetGlobal"/>):
/// a module has hundreds of globals that a function seldom stores, and the inference clones a state at every
/// instruction it visits. Copying them each time was most of the IL compile of the self-hosted compiler.
/// </remarks>
internal sealed class FlowState
{
    private IlValueType?[] _globals;
    private bool _ownsGlobals;

    public FlowState(
        IlValueType?[] locals,
        IlValueType?[] globals,
        IReadOnlyList<IlValueType> stack)
    {
        Locals = (IlValueType?[])locals.Clone();
        _globals = (IlValueType?[])globals.Clone();
        _ownsGlobals = true;
        Stack = [.. stack];
    }

    private FlowState(FlowState source)
    {
        Locals = (IlValueType?[])source.Locals.Clone();
        _globals = source._globals;
        Stack = [.. source.Stack];
        // Neither may write the shared array any more: the first to write copies it.
        source._ownsGlobals = false;
    }

    public IlValueType?[] Locals { get; }

    /// <summary>The globals' types, to read: write through <see cref="SetGlobal"/>, which may share them.</summary>
    public IlValueType?[] Globals => _globals;

    public List<IlValueType> Stack { get; }

    public void SetGlobal(int slot, IlValueType? type)
    {
        if (!_ownsGlobals)
        {
            _globals = (IlValueType?[])_globals.Clone();
            _ownsGlobals = true;
        }
        _globals[slot] = type;
    }

    public FlowState Clone() => new(this);
}
