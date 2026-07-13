using Froglet.Bytecode;

namespace Froglet.Runtime;

internal sealed class FletObject
{
    private readonly FletValue[] _fields;

    public FletObject(FletClass classDefinition, long identity)
    {
        ClassDefinition = classDefinition;
        Identity = identity;
        _fields = classDefinition.Fields.Select(field => field.DefaultValue).ToArray();
    }

    public FletClass ClassDefinition { get; }

    public long Identity { get; }

    public FletValue GetField(int slot) => _fields[slot];

    public void SetField(int slot, FletValue value)
    {
        _fields[slot] = value;
    }
}
