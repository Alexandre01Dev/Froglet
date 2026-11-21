using System.Runtime.CompilerServices;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// The payload of a <see cref="FletValue"/> whose kind the caller has just tested, read without testing it
/// again.
/// </summary>
/// <remarks>
/// <see cref="FletValue.AsList"/> and its siblings test the kind and throw when it is wrong, and that throwing
/// branch keeps the JIT from inlining them into the generated code the hot collection helpers are inlined into:
/// each list access paid a real call. These read the field directly instead. Only valid after the kind test,
/// which every caller makes on the line before.
/// </remarks>
internal static class FletValueAccess
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_reference")]
    private static extern ref object? ReferenceField(ref FletValue value);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_bits")]
    private static extern ref long BitsField(ref FletValue value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletList List(FletValue value) => Unsafe.As<FletList>(ReferenceField(ref value)!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletMap Map(FletValue value) => Unsafe.As<FletMap>(ReferenceField(ref value)!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string String(FletValue value) => Unsafe.As<string>(ReferenceField(ref value)!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Integer(FletValue value) => BitsField(ref value);
}
