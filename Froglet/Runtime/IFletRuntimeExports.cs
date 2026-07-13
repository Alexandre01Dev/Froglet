namespace Froglet.Runtime;

public interface IFletRuntimeExports
{
    bool TryGetExportedValue(string name, out FletValue value);

    FletObjectHandle GetExportedObject(string name);
}
