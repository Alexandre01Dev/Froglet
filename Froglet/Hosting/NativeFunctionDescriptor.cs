using Froglet.StandardLibrary;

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
        FletNativeFunction implementation,
        string? declaringTypeName = null,
        FletStandardFunction standardFunction = FletStandardFunction.None,
        bool isGlobalValue = false)
    {
        IsGlobalValue = isGlobalValue;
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
        DeclaringTypeName = declaringTypeName;
        StandardFunction = standardFunction;
    }

    public int Id { get; }

    public string ModuleName { get; }

    public string Name { get; }

    public string QualifiedName { get; }

    public int MinimumArguments { get; }

    public int MaximumArguments { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }

    /// <summary>Gets the native type constructed by this function, when it represents a constructor.</summary>
    public string? DeclaringTypeName { get; }

    public bool IsConstructor => DeclaringTypeName is not null;

    /// <summary>
    /// Whether the function is a native global: a name read without parentheses (<c>document</c>, <c>window</c>), whose
    /// value the compiler gets by calling the function with no argument where the name is read
    /// (<see cref="FletModuleBuilder.NativeGlobal"/>).
    /// </summary>
    public bool IsGlobalValue { get; }

    public FletNativeFunctionInterface? Interface { get; }

    public string? Summary => Interface?.Summary;

    public string? ReturnTypeName => Interface?.ReturnTypeName;

    public IReadOnlyList<FletNativeParameterInfo> Parameters =>
        Interface?.Parameters ?? Array.Empty<FletNativeParameterInfo>();

    public string Signature => Interface?.FormatSignature(Name) ?? $"{Name}(...)";

    internal FletNativeFunction Implementation { get; }

    /// <summary>
    /// Which standard-library global this is, or <see cref="FletStandardFunction.None"/>. Only the standard
    /// module can set it, so a host module that registers its own <c>min</c> or <c>Int</c> is never mistaken
    /// for one: the compiler types these calls and typed IL lowers them by this tag, not by name.
    /// </summary>
    internal FletStandardFunction StandardFunction { get; }
}
