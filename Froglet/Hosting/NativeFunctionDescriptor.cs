namespace Froglet.Hosting;

public sealed class NativeFunctionDescriptor
{
    internal NativeFunctionDescriptor(
        int id,
        string moduleName,
        string name,
        string qualifiedName,
        int minimumArguments,
        int maximumArguments,
        bool realTimeSafe,
        bool mayAllocate,
        FletNativeFunctionInterface? functionInterface,
        FletNativeFunction implementation)
    {
        Id = id;
        ModuleName = moduleName;
        Name = name;
        QualifiedName = qualifiedName;
        MinimumArguments = minimumArguments;
        MaximumArguments = maximumArguments;
        RealTimeSafe = realTimeSafe;
        MayAllocate = mayAllocate;
        Interface = functionInterface;
        Implementation = implementation;
    }

    public int Id { get; }

    public string ModuleName { get; }

    public string Name { get; }

    public string QualifiedName { get; }

    public int MinimumArguments { get; }

    public int MaximumArguments { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }

    public FletNativeFunctionInterface? Interface { get; }

    public string? Summary => Interface?.Summary;

    public string? ReturnTypeName => Interface?.ReturnTypeName;

    public IReadOnlyList<FletNativeParameterInfo> Parameters =>
        Interface?.Parameters ?? Array.Empty<FletNativeParameterInfo>();

    public string Signature => Interface?.FormatSignature(Name) ?? $"{Name}(...)";

    internal FletNativeFunction Implementation { get; }
}
