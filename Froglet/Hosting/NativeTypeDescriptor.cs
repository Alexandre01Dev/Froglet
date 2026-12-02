namespace Froglet.Hosting;

/// <summary>Describes one native type registered by a Froglet module.</summary>
public sealed class NativeTypeDescriptor
{
    private readonly INativeObjectTypeAdapter? _objectAdapter;

    internal NativeTypeDescriptor(
        string moduleName,
        string name,
        string? summary,
        INativeObjectTypeAdapter? objectAdapter,
        IReadOnlyList<string>? supertypes = null)
    {
        ModuleName = moduleName;
        Name = name;
        Summary = summary;
        _objectAdapter = objectAdapter;
        Supertypes = supertypes ?? [];
    }

    /// <summary>The native types whose parameters take this type's values too (std.dom's Element is a Node).</summary>
    public IReadOnlyList<string> Supertypes { get; }

    public string ModuleName { get; }

    public string Name { get; }

    public string? Summary { get; }

    /// <summary>
    /// Gets whether this type stores registered CLR object instances instead of host-defined handles.
    /// </summary>
    public bool IsObjectBacked => _objectAdapter is not null;

    internal bool AcceptsObject(object value) => _objectAdapter?.Accepts(value) == true;
}

internal interface INativeObjectTypeAdapter
{
    bool Accepts(object value);
}

internal sealed class NativeObjectTypeAdapter<T> : INativeObjectTypeAdapter where T : class
{
    public bool Accepts(object value) => value is T;
}
