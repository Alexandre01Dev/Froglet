namespace Froglet.Runtime;

internal enum FletReferenceKind : byte
{
    Local,
    Global,
    ObjectField,
    NativeProperty,
    External
}
