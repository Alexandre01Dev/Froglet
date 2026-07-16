namespace Froglet.Runtime;

public interface IFletRuntimeExports
{
    /// <summary>Tries to read an exported module global.</summary>
    bool TryGetExportedValue(string name, out FletValue value);

    /// <summary>Gets an exported object global.</summary>
    FletObjectHandle GetExportedObject(string name);

    /// <summary>Gets the per-runtime handle for an exported Froglet class or struct.</summary>
    FletTypeHandle GetExportedType(string name);
}
