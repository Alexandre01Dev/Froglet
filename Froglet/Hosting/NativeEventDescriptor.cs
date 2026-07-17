namespace Froglet.Hosting;

/// <summary>Represents an event contract owned and emitted by a native module.</summary>
public sealed class NativeEventDescriptor
{
    internal NativeEventDescriptor(string moduleName, string name, FletNativeEventInterface eventInterface)
    {
        ModuleName = moduleName;
        Name = name;
        Interface = eventInterface;
    }

    public string ModuleName { get; }

    public string Name { get; }

    public FletNativeEventInterface Interface { get; }

    public string Summary => Interface.Summary;

    public IReadOnlyList<FletNativeParameterInfo> Parameters => Interface.Parameters;

    public bool IsRealTime => Interface.IsRealTime;

    public bool MayAllocate => Interface.MayAllocate;

    public string Emitter => Interface.Emitter;

    public string Signature => Interface.FormatSignature(Name);
}
