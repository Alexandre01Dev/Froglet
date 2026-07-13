namespace Froglet.Hosting;

public sealed class NativeMemberDescriptor
{
    internal NativeMemberDescriptor(
        string moduleName,
        string typeName,
        string name,
        NativeMemberKind kind,
        int minimumArguments,
        int maximumArguments,
        bool realTimeSafe,
        bool mayAllocate,
        FletNativeMemberInterface? memberInterface,
        FletNativeFunction implementation)
    {
        ModuleName = moduleName;
        TypeName = typeName;
        Name = name;
        Kind = kind;
        QualifiedName = $"{moduleName}.{typeName}.{name}";
        MinimumArguments = minimumArguments;
        MaximumArguments = maximumArguments;
        RealTimeSafe = realTimeSafe;
        MayAllocate = mayAllocate;
        Interface = memberInterface;
        Implementation = implementation;
    }

    public string ModuleName { get; }

    public string TypeName { get; }

    public string Name { get; }

    public NativeMemberKind Kind { get; }

    public string QualifiedName { get; }

    public int MinimumArguments { get; }

    public int MaximumArguments { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }

    public FletNativeMemberInterface? Interface { get; }

    public string? Summary => Interface?.Summary;

    public string? ReturnTypeName => Interface?.ReturnTypeName;

    public IReadOnlyList<FletNativeParameterInfo> Parameters => Interface?.Parameters ?? [];

    public string Signature => Interface?.FormatSignature(Name, Kind) ??
        (Kind == NativeMemberKind.Property ? Name : $"{Name}(...)");

    internal FletNativeFunction Implementation { get; }
}
