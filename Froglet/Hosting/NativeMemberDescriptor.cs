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

    internal FletNativeFunction Implementation { get; }
}
