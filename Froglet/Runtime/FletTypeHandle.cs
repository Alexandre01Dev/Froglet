using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Provides C# access to the static contract of one exported Froglet type.</summary>
public sealed class FletTypeHandle
{
    internal FletTypeHandle(IFletRuntimeHandleOwner runtime, FletClass definition, long generation)
    {
        Runtime = runtime;
        Definition = definition;
        Generation = generation;
    }

    internal IFletRuntimeHandleOwner Runtime { get; }

    internal FletClass Definition { get; }

    internal long Generation { get; }

    /// <summary>Gets the Froglet type name.</summary>
    public string Name => Definition.Name;

    /// <summary>Gets whether the declaration has Froglet value semantics.</summary>
    public bool IsStruct => Definition.IsStruct;

    /// <summary>Gets whether this handle still targets the initialized runtime generation.</summary>
    public bool IsValid => Runtime.IsHandleValid(Generation);

    /// <summary>Gets an accessible static field by name.</summary>
    public FletStaticFieldHandle GetStaticField(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureValid();
        foreach (FletStaticField field in Definition.StaticFields)
        {
            if (string.Equals(field.Name, name, StringComparison.Ordinal) && !field.IsPrivate)
                return new FletStaticFieldHandle(this, field);
        }

        throw new MissingMemberException(Name, name);
    }

    /// <summary>Gets an accessible static method by name.</summary>
    public FletStaticMethodHandle GetStaticMethod(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureValid();
        FletMethod? method = Definition.FindStaticMethod(name);
        return method is null
            ? throw new MissingMethodException(Name, name)
            : new FletStaticMethodHandle(this, method);
    }

    internal void EnsureValid()
    {
        Runtime.EnsureHandleAccess(Generation);
    }
}
