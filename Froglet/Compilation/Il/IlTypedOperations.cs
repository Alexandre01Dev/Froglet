using System.Reflection;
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
        typeof(IlTypedOperations).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) ??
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
}
