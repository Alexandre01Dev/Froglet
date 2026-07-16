namespace Froglet.Runtime;

public sealed class FletObjectHandle
{
    internal FletObjectHandle(IFletRuntimeHandleOwner runtime, FletObject value, long generation)
    {
        Runtime = runtime;
        Value = value;
        Generation = generation;
    }

    internal IFletRuntimeHandleOwner Runtime { get; }

    internal FletObject Value { get; }

    internal long Generation { get; }

    public string TypeName => Value.ClassDefinition.Name;

    public long Identity => Value.Identity;

    public bool IsValid => Runtime.IsHandleValid(Generation);

    public FletValue ToValue()
    {
        EnsureValid();
        return FletValue.FromObject(Value);
    }

    /// <summary>Creates a handle for another Froglet object owned by the same runtime.</summary>
    public FletObjectHandle CreateHandle(FletValue value)
    {
        EnsureValid();
        if (value.Kind != FletValueKind.Object)
            throw new ArgumentException("Expected a Froglet object value.", nameof(value));

        return Runtime.CreateObjectHandle(value.AsObject());
    }

    public FletFieldHandle GetField(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureValid();
        for (int slot = 0; slot < Value.ClassDefinition.Fields.Count; slot++)
        {
            if (string.Equals(Value.ClassDefinition.Fields[slot].Name, name, StringComparison.Ordinal) &&
                !Value.ClassDefinition.Fields[slot].IsPrivate)
                return new FletFieldHandle(this, slot);
        }

        throw new MissingMemberException(TypeName, name);
    }

    public FletMethodHandle GetMethod(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureValid();
        foreach (Bytecode.FletMethod method in Value.ClassDefinition.Methods)
        {
            if (string.Equals(method.Name, name, StringComparison.Ordinal))
                return new FletMethodHandle(this, method);
        }

        throw new MissingMethodException(TypeName, name);
    }

    internal void EnsureValid()
    {
        Runtime.EnsureHandleAccess(Generation);
    }
}
