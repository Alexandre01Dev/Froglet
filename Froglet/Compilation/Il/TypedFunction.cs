using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

internal readonly record struct IlValueType(Type ClrType, FletNumericType? NumericType)
{
    public static IlValueType Boolean { get; } = new(typeof(bool), null);

    public static IlValueType FromNumeric(FletNumericType numericType) =>
        new(numericType.ClrType, numericType);

    public bool IsBoolean => NumericType is null && ClrType == typeof(bool);

    public bool IsNumeric => NumericType is not null;

    public string DisplayName => NumericType?.CanonicalName ?? "Bool";
}

internal sealed record TypedFunction(
    FletFunction Function,
    int EndPoint,
    IlValueType[] ParameterTypes,
    IlValueType ReturnType,
    IlValueType?[] LocalTypes,
    FlowState?[] States);

internal sealed class FlowState
{
    public FlowState(IlValueType?[] locals, IReadOnlyList<IlValueType> stack)
    {
        Locals = (IlValueType?[])locals.Clone();
        Stack = [.. stack];
    }

    public IlValueType?[] Locals { get; }

    public List<IlValueType> Stack { get; }

    public FlowState Clone() => new(Locals, Stack);
}
