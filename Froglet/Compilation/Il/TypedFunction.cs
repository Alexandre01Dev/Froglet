using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

internal readonly record struct IlValueType(
    Type ClrType,
    FletNumericType? NumericType,
    string? DynamicTypeName = null,
    bool IsDynamicReference = false)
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
        return new IlValueType(elementType.ClrType.MakeByRefType(), elementType.NumericType);
    }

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
            return new IlValueType(elementClrType, NumericType);
        }
    }

    public string DisplayName => IsReference
        ? $"Ref<{ElementType.DisplayName}>"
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

internal sealed record TypedFunction(
    FletFunction Function,
    int EndPoint,
    IlValueType[] ParameterTypes,
    IlValueType ReturnType,
    IlValueType?[] LocalTypes,
    IlValueType?[] GlobalTypes,
    FlowState?[] States);

internal sealed class FlowState
{
    public FlowState(
        IlValueType?[] locals,
        IlValueType?[] globals,
        IReadOnlyList<IlValueType> stack)
    {
        Locals = (IlValueType?[])locals.Clone();
        Globals = (IlValueType?[])globals.Clone();
        Stack = [.. stack];
    }

    public IlValueType?[] Locals { get; }

    public IlValueType?[] Globals { get; }

    public List<IlValueType> Stack { get; }

    public FlowState Clone() => new(Locals, Globals, Stack);
}
