namespace System.Runtime.CompilerServices;

/// <summary>
/// Lets the assembly that carries it reach the named assembly's non-public types and members. The runtime
/// recognises it by name; the framework does not ship it, so the IL tier declares its own.
/// </summary>
/// <remarks>
/// The typed IL tier applies it to every dynamic assembly it generates, naming Froglet. That is what lets a
/// generated record subclass the internal <c>FletRecordValue</c>, so that a record built by generated code is
/// already the runtime's record and crosses into the host or the virtual machine without being copied.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
internal sealed class IgnoresAccessChecksToAttribute(string assemblyName) : Attribute
{
    public string AssemblyName { get; } = assemblyName;
}
