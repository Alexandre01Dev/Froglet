using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>native-objects: how classes, structs, function values and refs are held natively.</summary>
internal static partial class CValueModel
{
    /// <summary>
    /// The C type a class, an interface, a function type or a struct is held as inside a unit, or null when the
    /// name is none of these. A class instance and a function value are counted cells behind a FrogletValue; a
    /// struct of scalars is its C value struct. None crosses the entry point: a value from the host could be
    /// anything the native runtime has no layout for.
    /// </summary>
    internal static string? TryGetObjectCType(BytecodeModule module, string? typeName, bool atBoundary)
    {
        if (string.IsNullOrEmpty(typeName) || atBoundary)
            return null;
        if (FletTypeFacts.IsFunctionType(typeName))
            return "FrogletValue";
        // A nullable list or map — a field set later, say — is null or the collection, held as a dynamic value;
        // every operation on one wants the collection, which a check or the flow typing makes it first.
        if (typeName.Length > 1 && typeName.EndsWith('?') &&
            (TryGetMapLayout(module, typeName[..^1]) is not null || TryGetListElement(module, typeName[..^1]) is not null ||
             TryGetCollectionLayout(module, typeName[..^1]) is not null))
            return "FrogletValue";
        if (CObjectModel.TryResolveClass(module, typeName) is not { } definition)
            return null;
        if (!definition.IsStruct)
            return "FrogletValue";
        // A nullable struct is null or the struct boxed (CObjectModel.IsBoxedValue).
        if (typeName.EndsWith('?'))
            return CObjectModel.IsBoxedValue(module, typeName[..^1]) ? "FrogletValue" : null;
        return CObjectModel.TryGetStructFieldTypes(module, definition) is null
            ? null
            : CObjectModel.StructValueName(definition.Id);
    }

    /// <summary>
    /// A ref is a C pointer to what it refers to: `Ref&lt;Int&gt;` is an <c>int64_t *</c>, a ref to a struct a pointer
    /// to its value struct, a ref to a counted value a <c>FrogletValue *</c>. The spec forbids a ref from escaping
    /// into a value, a return, a collection or a field, so the pointer never outlives the storage it names.
    /// </summary>
    private static string? TryGetReferenceCType(BytecodeModule module, IlValueType type, bool atBoundary)
    {
        if (atBoundary)
            return null;
        IlValueType element = type.ElementType;
        if (element.IsReference || element.IsVoid)
            return null;
        string? cType = TryGetReferencedCType(module, element);
        return cType is null ? null : cType + " *";
    }

    /// <summary>
    /// The C type of the storage a reference points to. The typed lowering keeps no name for a reference to a
    /// dynamic slot — `ref end: Pointer?`, `ref x: Int?` — and a dynamic slot of no particular contract is a
    /// FrogletValue, so the reference is a pointer to one.
    /// </summary>
    internal static string? TryGetReferencedCType(BytecodeModule module, IlValueType element) =>
        element.IsDynamic && element.DynamicTypeName is null ? "FrogletValue" : TryGetCType(module, element);

    /// <summary>A list whose elements are counted references: objects, functions, nested lists, Any.</summary>
    private static ListElement? TryGetReferenceListElement(BytecodeModule module, string element)
    {
        // An empty literal is born List<Any> and typed by the check after it, which the list emitter fuses
        // into the literal: a List<Any> of references would stand in the way of that, and is not needed.
        if (element is FletTypeFacts.Any or FletTypeFacts.Any + "?")
            return null;
        // A String element is read back as a String: the list only ever holds strings, every store into it
        // having been checked, so an element needs no check of its kind on the way out.
        IlValueType elementType = element == FletTypeFacts.String ? IlValueType.String : IlValueType.FromDynamic(element);
        // An enum a local holds as a tagged struct is kept boxed in a list, as in a class field.
        bool boxed = CObjectModel.IsBoxedValue(module, element);
        if (!boxed && TryGetCType(module, elementType) != "FrogletValue")
            return null;
        System.Text.StringBuilder name = new("flet_list_value_");
        foreach (char character in element)
            name.Append(char.IsAsciiLetterOrDigit(character) ? character : '_');
        // Two element types can sanitise to the same text; their length tells most of them apart, and the
        // definition is only a name and a size, which is the same for every list of references anyway.
        name.Append('_').Append(element.Length);
        return new ListElement("FrogletValue", -1, name.ToString(), elementType) { Boxed = boxed };
    }

    /// <summary>
    /// A class or function contract as a check table: the classes assignable to the class, which the
    /// virtual machine finds with IsAssignableTo, or the interned signature text a function contract compares.
    /// </summary>
    private static bool TryRenderObjectCheck(CObjectModel? objects, string contract, out string? rendered)
    {
        rendered = null;
        if (objects is null)
            return false;
        if (FletTypeFacts.IsFunctionType(contract))
        {
            // A function contract never accepts null: IsFunctionValueAssignableTo wants a function.
            rendered = $"{{ FROGLET_CHECK_FUNCTION, 0, false, " +
                $"(const FrogletRecordDef *)(const void *){objects.Signature(contract)} }}";
            return true;
        }
        if (CObjectModel.TryResolveClass(objects.Module, contract) is not { } definition)
            return false;
        string nullable = contract.EndsWith('?') ? "true" : "false";
        rendered = $"{{ FROGLET_CHECK_CLASS, 0, {nullable}, " +
            $"(const FrogletRecordDef *)(const void *)&{objects.UseClassSet(definition)} }}";
        return true;
    }
}
