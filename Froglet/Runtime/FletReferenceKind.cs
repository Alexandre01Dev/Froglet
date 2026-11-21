namespace Froglet.Runtime;

internal enum FletReferenceKind : byte
{
    Local,
    Global,
    ObjectField,
    NativeProperty,
    Index,
    External,

    /// <summary>
    /// An <see cref="Index"/> reference stored without its <see cref="FletIndexReference"/>: the collection in
    /// the reference slot, the Int index in the payload word. Only the virtual machine's fast path creates
    /// one, and only where its store consumes it (FletVirtualMachine.Fast.cs). <see cref="FletValue.ReferenceKind"/>
    /// reports it as <see cref="Index"/>, so no consumer ever sees this value.
    /// </summary>
    CompactIndex
}
