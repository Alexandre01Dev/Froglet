using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Provides C# access to one static field owned by an exported Froglet type.</summary>
public readonly struct FletStaticFieldHandle
{
    private readonly FletTypeHandle _owner;
    private readonly FletStaticField _field;

    internal FletStaticFieldHandle(FletTypeHandle owner, FletStaticField field)
    {
        _owner = owner;
        _field = field;
    }

    /// <summary>Gets the Froglet field name.</summary>
    public string Name => _field.Name;

    /// <summary>Gets the optional declared Froglet type.</summary>
    public string? TypeName => _field.TypeName;

    /// <summary>Gets whether the field is constant.</summary>
    public bool IsConst => _field.IsConst;

    /// <summary>Gets whether C# callers may write the field.</summary>
    public bool IsReadOnly => _field.IsConst || _field.IsReadOnly;

    /// <summary>Gets whether the field is private to its Froglet declaration.</summary>
    public bool IsPrivate => _field.IsPrivate;

    /// <summary>Reads the field, copying Froglet struct values at the host boundary.</summary>
    public FletValue GetValue()
    {
        _owner.EnsureValid();
        return _owner.Runtime.GetStaticFieldValue(_field);
    }

    /// <summary>Writes the field after enforcing mutability and type contracts.</summary>
    public void SetValue(FletValue value)
    {
        _owner.EnsureValid();
        if (_field.IsConst || _field.IsReadOnly)
            throw new InvalidOperationException($"Static field '{_owner.Name}.{_field.Name}' is read-only.");
        if (_field.TypeName is not null && !_owner.Runtime.IsRuntimeValueAssignableTo(
                value, _field.RuntimeTypeName ?? _field.TypeName))
        {
            throw new ArgumentException(
                $"Static field '{_owner.Name}.{_field.Name}' expects '{_field.TypeName}', " +
                $"but received '{FletTypeFacts.GetTypeName(value)}'.",
                nameof(value));
        }

        _owner.Runtime.SetStaticFieldValue(_field, value);
    }

    /// <summary>Reads an object-valued field and returns a handle for the copied boundary value.</summary>
    public FletObjectHandle GetObject()
    {
        FletValue value = GetValue();
        if (value.Kind != FletValueKind.Object)
        {
            throw new InvalidOperationException(
                $"Static field '{_owner.Name}.{Name}' does not contain a Froglet object.");
        }

        return _owner.Runtime.CreateObjectHandle(value.AsObject());
    }
}
