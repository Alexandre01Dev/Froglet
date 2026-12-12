using Froglet.Bytecode;

namespace Froglet.Runtime;

public readonly struct FletFieldHandle
{
    private readonly FletObjectHandle _owner;
    private readonly int _slot;

    internal FletFieldHandle(FletObjectHandle owner, int slot)
    {
        _owner = owner;
        _slot = slot;
    }

    private FletField Definition => _owner.Value.ClassDefinition.Fields[_slot];

    public string Name => Definition.Name;

    public string? TypeName => Definition.TypeName;

    public bool IsConst => Definition.IsConst;

    public bool IsReadOnly => Definition.IsConst || Definition.IsReadOnly;

    public bool IsPrivate => Definition.IsPrivate;

    public FletValue GetValue()
    {
        _owner.EnsureValid();
        return _owner.Runtime.CopyBoundaryValue(_owner.Value.GetField(_slot));
    }

    public void SetValue(FletValue value)
    {
        _owner.EnsureValid();
        FletField field = Definition;
        if (field.IsConst || field.IsReadOnly)
            throw new InvalidOperationException($"Field '{field.Name}' is read-only.");
        if (field.TypeName is not null && !_owner.Runtime.IsRuntimeValueAssignableTo(
                value, field.RuntimeTypeName ?? field.TypeName))
        {
            throw new ArgumentException(
                $"Field '{field.Name}' expects '{field.TypeName}', " +
                $"but received '{FletTypeFacts.GetTypeName(value)}'.",
                nameof(value));
        }
        if (field.TypeName is not null)
            value = _owner.Runtime.StoreAs(value, field.RuntimeTypeName ?? field.TypeName);

        _owner.Value.SetField(_slot, _owner.Runtime.CopyBoundaryValue(value));
    }

    public FletObjectHandle GetObject()
    {
        FletValue value = GetValue();
        if (value.Kind != FletValueKind.Object)
            throw new InvalidOperationException($"Field '{Name}' does not contain a Froglet object.");

        return _owner.Runtime.CreateObjectHandle(value.AsObject());
    }
}
