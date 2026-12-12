using System.Reflection;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// Runtime services for the generated .NET types of the typed IL tier. Internal: the generated assembly reaches
/// them through <see cref="System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute"/>, and nothing else
/// should.
/// </summary>
internal static class IlTypedOperations
{
    /// <summary>The single reference slot of a <see cref="FletValue"/>, read directly by a generated unbox.</summary>
    internal static readonly FieldInfo FletValueReferenceField =
        typeof(FletValue).GetField("_reference", BindingFlags.NonPublic | BindingFlags.Instance) ??
        throw new MissingFieldException(nameof(FletValue), "_reference");

    internal static readonly MethodInfo FromRecordValueMethod =
        typeof(FletValue).GetMethod(nameof(FletValue.FromRecordValue), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static MethodInfo Method(string name) =>
        typeof(IlTypedOperations).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ??
        throw new MissingMethodException(nameof(IlTypedOperations), name);

    internal static Exception RecordFieldIndexOutOfRange(int index) =>
        new ArgumentOutOfRangeException(nameof(index), index, "The record has no field at this index.");

    /// <summary>
    /// The record a dynamic value holds, when it is one of this definition; FLET2005 otherwise, in the words
    /// the record operations of both backends use.
    /// </summary>
    internal static FletRecordValue ExpectRecord(FletValue value, FletRecordDefinition definition)
    {
        if (value.Kind != FletValueKind.Record || !ReferenceEquals(value.AsRecord().Definition, definition))
            throw new InvalidOperationException($"FLET2005: Expected record '{definition.Name}'.");
        return value.AsRecord();
    }

    /// <summary>
    /// Checks a value about to become a record field against the field's contract, exactly as the virtual
    /// machine checks it when it builds the record, and hands it back.
    /// </summary>
    internal static FletValue CheckRecordField(FletValue value, FletRecordDefinition definition, int fieldIndex, int contextId)
    {
        FletRecordFieldDefinition field = definition.Fields[fieldIndex];
        if (IlDynamicOperations.IsAssignable(contextId, value, field.RuntimeTypeName ?? field.TypeName))
            return value;
        throw new InvalidOperationException(
            $"FLET2005: Record field '{definition.Name}.{field.Name}' expects '{field.TypeName}', " +
            $"but found '{FletTypeFacts.GetTypeName(value)}'.");
    }

    /// <summary>The enum object of a dynamic value whose enum contract was checked.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletEnumValue UnboxEnum(FletValue value) => value.AsEnum();

    /// <summary>The box test of a contract no generated class proves on its own: the contract decides.</summary>
    public static bool NeverProven(FletValue value) => false;

    internal static readonly MethodInfo FromObjectMethod =
        typeof(FletValue).GetMethod(nameof(FletValue.FromObject), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>A field's starting value when it is not held as a typed field: a default collection, Null.</summary>
    internal static FletValue FieldDefault(IFletObjectRuntime owner, FletClass definition, int slot) =>
        FletObject.CreateFieldDefault(owner, definition.Fields[slot]);

    internal static FletValue CopyFieldValue(IFletObjectRuntime owner, FletValue value) => owner.CopyValue(value);

    internal static Exception ObjectFieldIndexOutOfRange(int slot) =>
        new ArgumentOutOfRangeException(nameof(slot), slot, "The object has no field at this slot.");

    /// <summary>
    /// Checks a value about to be stored in an object field against the field's contract, as the virtual
    /// machine does on every field store, and hands it back.
    /// </summary>
    internal static FletValue CheckObjectField(FletValue value, FletClass definition, int slot, int contextId)
    {
        FletField field = definition.Fields[slot];
        if (field.TypeName is not null &&
            !IlDynamicOperations.IsAssignable(contextId, value, field.RuntimeTypeName ?? field.TypeName))
        {
            throw new InvalidOperationException(
                $"FLET2403: Field '{field.Name}' expects '{field.TypeName}', " +
                $"but received '{FletTypeFacts.GetTypeName(value)}'.");
        }
        return value;
    }

    /// <summary>The object a dynamic value holds when it is one of this class; FLET2005 otherwise.</summary>
    internal static FletObject ExpectObject(FletValue value, FletClass definition)
    {
        if (value.Kind != FletValueKind.Object || !value.AsObject().ClassDefinition.IsCompatibleWithClassId(definition.Id))
            throw new InvalidOperationException($"FLET2005: Expected a value of type '{definition.Name}'.");
        return value.AsObject();
    }

    /// <summary>
    /// Writes a struct a generated method mutated back into the object it was copied from: the virtual
    /// machine's form of a struct, reached through the runtime, which has no struct inside to take the address of.
    /// </summary>
    internal static void WriteBackStruct<TStruct>(FletValue target, TStruct value) where TStruct : struct
    {
        FletObject destination = target.AsObject();
        FletValue boxed = BoxStruct(value);
        FletObject source = boxed.AsObject();
        for (int slot = 0; slot < destination.ClassDefinition.Fields.Count; slot++)
            destination.SetField(slot, source.GetField(slot));
    }

    private static FletValue BoxStruct<TStruct>(TStruct value) where TStruct : struct =>
        (FletValue)value.GetType().Assembly
            .GetType(value.GetType().FullName!.Replace("FrogletStruct_", "FrogletStructBox_", StringComparison.Ordinal))!
            .GetMethod("Box")!
            .Invoke(null, [value])!;

    // Hot paths, public within this internal class so the JIT inlines them into generated code. Each answers
    // only the case it can answer exactly; the caller takes the general helper for everything else.

    /// <summary>Whether a dynamic value is null: what <c>x == null</c> asks of the virtual machine.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNull(FletValue value) => value.Kind == FletValueKind.Null;

    /// <summary>
    /// The contracts that reduce to a kind test, answered inline — the same answers
    /// <see cref="FletRuntimeTypeCheck"/> gives, which is what decided at compile time that they reduce.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AcceptsKind(FletValue value, int kind, bool nullable) =>
        value.Kind == (FletValueKind)kind || (nullable && value.Kind == FletValueKind.Null);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AcceptsNumber(FletValue value, bool nullable) =>
        value.Kind is FletValueKind.Integer or FletValueKind.Float || (nullable && value.Kind == FletValueKind.Null);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AcceptsAny(FletValue value, bool nullable) => nullable || value.Kind != FletValueKind.Null;

    /// <summary>
    /// <c>Int op dynamic</c> for the three operations whose Int result is the checked one: inline when the
    /// dynamic value is an Int, through the virtual machine's rule otherwise. Overflow raises the
    /// OverflowException the general helper raises.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BinaryIntDynamic(int operation, long left, FletValue right) =>
        right.Kind == FletValueKind.Integer
            ? FletValue.FromInteger(Apply(operation, left, FletValueAccess.Integer(right)))
            : IlDynamicOperations.Binary(operation, FletValue.FromInteger(left), right);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BinaryDynamicInt(int operation, FletValue left, long right) =>
        left.Kind == FletValueKind.Integer
            ? FletValue.FromInteger(Apply(operation, FletValueAccess.Integer(left), right))
            : IlDynamicOperations.Binary(operation, left, FletValue.FromInteger(right));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BinaryDynamicDynamic(int operation, FletValue left, FletValue right) =>
        left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer
            ? FletValue.FromInteger(Apply(operation, FletValueAccess.Integer(left), FletValueAccess.Integer(right)))
            : IlDynamicOperations.Binary(operation, left, right);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Apply(int operation, long left, long right) => (OpCode)operation switch
    {
        OpCode.Add => checked(left + right),
        OpCode.Subtract => checked(left - right),
        _ => checked(left * right)
    };

    /// <summary>
    /// Checks an enum payload against its variant's contract, as the virtual machine checks it when it builds
    /// the value, and hands it back.
    /// </summary>
    internal static FletValue CheckEnumPayload(
        FletValue value, FletEnumDefinition definition, int variantIndex, int payloadIndex, int contextId)
    {
        FletEnumVariantDefinition variant = definition.Variants[variantIndex];
        string expected = variant.RuntimePayloadTypes?[payloadIndex] ?? variant.PayloadTypes[payloadIndex];
        if (IlDynamicOperations.IsAssignable(contextId, value, expected))
            return value;
        throw new InvalidOperationException(
            $"FLET2005: Enum variant '{definition.Name}.{variant.Name}' expects " +
            $"'{variant.PayloadTypes[payloadIndex]}', found '{FletTypeFacts.GetTypeName(value)}'.");
    }

    /// <summary>
    /// A contract that reduces to a kind test, coded as an int for generated code: a value kind, or one of the
    /// three shapes below. <see cref="AcceptsCoded"/> answers it.
    /// </summary>
    internal const int Int64Code = -1;
    internal const int NumberCode = -2;
    internal const int AnyCode = -3;

    internal static bool TryGetContractCode(FletRuntimeTypeCheck contract, out int code)
    {
        code = contract.Shape switch
        {
            FletRuntimeTypeCheck.Kind.ExactKind => (int)contract.ValueKind,
            FletRuntimeTypeCheck.Kind.Numeric when contract.Numeric is { IsInteger: true, BitWidth: 64, IsSigned: true }
                => Int64Code,
            FletRuntimeTypeCheck.Kind.Numeric when contract.Numeric is { IsFloatingPoint: true, BitWidth: 64 }
                => NumberCode,
            FletRuntimeTypeCheck.Kind.Number => NumberCode,
            FletRuntimeTypeCheck.Kind.Any => AnyCode,
            _ => int.MinValue
        };
        return code != int.MinValue;
    }

    /// <summary>What <see cref="AcceptsCoded"/> answers for any value of one kind, known when the code is emitted.</summary>
    internal static bool CodeAcceptsKind(int code, FletValueKind kind) => code switch
    {
        Int64Code => kind == FletValueKind.Integer,
        NumberCode => kind is FletValueKind.Integer or FletValueKind.Float,
        AnyCode => true,
        _ => kind == (FletValueKind)code
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AcceptsCoded(FletValue value, int code, bool nullable)
    {
        if (value.Kind == FletValueKind.Null)
            return nullable;
        return code switch
        {
            Int64Code => value.Kind == FletValueKind.Integer,
            NumberCode => value.Kind is FletValueKind.Integer or FletValueKind.Float,
            AnyCode => true,
            _ => value.Kind == (FletValueKind)code
        };
    }
}
