using System.Collections.Concurrent;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Runtime;

/// <summary>
/// Calls into native libraries for <c>extern</c> functions: resolving the symbol, and moving Froglet values
/// across the C ABI. Shared by the virtual machine and by the typed IL tier's list path, so the two cannot
/// marshal a value differently.
/// </summary>
/// <remarks>
/// <para>
/// <b>The call.</b> A C call's machine code depends on the exact signature — which arguments go in integer
/// registers and which in floating-point ones, how a <c>float</c> differs from a <c>double</c>, and on arm64
/// macOS how narrow arguments pack on the stack — so there is one stub per C signature, built once with
/// <c>calli unmanaged cdecl</c>: the instruction a C# <c>delegate* unmanaged[Cdecl]&lt;...&gt;</c> call compiles
/// to. Generating it rather than writing a C# function-pointer call per shape is what lets any combination of
/// the eleven scalar types work, including arguments passed on the stack.
/// </para>
/// <para>
/// <b>The marshalling.</b> Arguments are written into 64-bit slots and the stub reads each one back as its
/// exact C type: an integer is its value, a <c>double</c> its bits, a <c>float</c> its bits in the low half,
/// a list a pointer slot followed by a <c>size_t</c> slot. The result comes back the same way. Keeping the
/// conversion in C# and only the call in generated code means the conversion is ordinary, reviewable code.
/// </para>
/// <para>
/// <b>Lists</b> cross as a pointer to a native buffer holding their elements as C scalars, and the buffer is
/// copied back afterwards: what the library wrote is what the list holds, as it is natively, where the
/// pointer is the list's own storage. The copy-back is not a Froglet mutation, so it does not count as
/// changing a list that is being iterated — exactly as a native write through the pointer does not. The
/// pointer is valid for the duration of the call only, and may be null when the list is empty.
/// </para>
/// </remarks>
/// <summary>A value that does not fit the C type it is converted to: the contract error FLET2005.</summary>
internal sealed class FletExternContractException(string detail) : InvalidOperationException($"FLET2005: {detail}")
{
    /// <summary>The message without its code, for the virtual machine's own error.</summary>
    public string Detail { get; } = detail;
}

/// <summary>
/// A native function returned <c>NULL</c> — or left it in a <c>ref</c> — where its declaration promises a
/// <c>String</c> or a <c>Pointer</c>: the error FLET3105. The declaration says <c>String?</c> or <c>Pointer?</c>
/// where the library may return none.
/// </summary>
internal sealed class FletExternNullException(string detail) : InvalidOperationException($"FLET3105: {detail}")
{
    /// <summary>The message without its code, for the virtual machine's own error.</summary>
    public string Detail { get; } = detail;
}

internal static unsafe class FletExternCalls
{
    /// <summary>A per-signature call: reads its arguments from 64-bit slots and writes the result to one.</summary>
    internal delegate void Stub(nint function, ulong* arguments, ulong* result);

    private static readonly ConcurrentDictionary<string, Stub> Stubs = new(StringComparer.Ordinal);

    /// <summary>Whether this runtime can build the per-signature call stubs at all.</summary>
    internal static bool IsSupported => RuntimeFeature.IsDynamicCodeSupported;

    /// <summary>
    /// Resolves an extern's address through the host's native libraries. Failure is FLET3101 (the host does
    /// not allow native code), FLET3102 (the library cannot be loaded) or FLET3103 (it lacks the symbol).
    /// </summary>
    internal static bool TryResolve(
        FletHost? host,
        BytecodeModule module,
        FletExternFunction declaration,
        out nint address,
        out string? code,
        out string? message) =>
        TryResolve(host, module, declaration, out address, out _, out code, out message);

    /// <summary>
    /// Resolves an extern's address and, for a declaration with <c>free "release"</c>, its release function's,
    /// from the same library; a missing release function is FLET3103 too, before anything is called.
    /// </summary>
    internal static bool TryResolve(
        FletHost? host,
        BytecodeModule module,
        FletExternFunction declaration,
        out nint address,
        out nint release,
        out string? code,
        out string? message)
    {
        address = 0;
        release = 0;
        if (host?.NativeLibraries is not { } libraries)
        {
            code = "FLET3101";
            message = $"Extern function '{declaration.Name}' cannot be called: this host does not allow native " +
                "libraries (FletHostBuilder.AllowNativeLibraries).";
            return false;
        }
        if (!IsSupported)
        {
            code = "FLET3104";
            message = $"Extern function '{declaration.Name}' cannot be called: this runtime cannot generate " +
                "the native call stub (dynamic code is unavailable).";
            return false;
        }

        if (!libraries.TryResolve(
                declaration.Library,
                declaration.Symbol,
                SourceDirectory(module, declaration),
                out address,
                out code,
                out string? failure))
        {
            message = $"Extern function '{declaration.Name}': {failure}";
            return false;
        }

        if (declaration.FreeSymbol is { } freeSymbol &&
            !libraries.TryResolve(
                declaration.Library,
                freeSymbol,
                SourceDirectory(module, declaration),
                out release,
                out code,
                out failure))
        {
            address = 0;
            message = $"Extern function '{declaration.Name}' releases its result with '{freeSymbol}': {failure}";
            return false;
        }

        message = null;
        return true;
    }

    /// <summary>The directory a relative library path is resolved against: the declaring source's own.</summary>
    internal static string? SourceDirectory(BytecodeModule module, FletExternFunction declaration)
    {
        if ((uint)declaration.SourceIndex >= (uint)module.Sources.Count)
            return null;
        string path = module.Sources[declaration.SourceIndex].FilePath;
        if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
            return null;
        return Path.GetDirectoryName(path);
    }

    /// <summary>The stub for a signature, built on first use and shared by every extern with that signature.</summary>
    internal static Stub GetStub(FletExternFunction declaration) =>
        Stubs.GetOrAdd(SignatureKey(declaration), static (_, value) => BuildStub(value), declaration);

    /// <summary>
    /// Calls the extern with Froglet arguments that have already met the declaration's parameter contracts.
    /// </summary>
    /// <param name="stub">The stub for the declaration's signature.</param>
    /// <param name="function">The resolved address.</param>
    /// <param name="declaration">The extern.</param>
    /// <param name="arguments">
    /// One value per Froglet parameter. For a <c>ref</c> scalar or <c>Pointer</c>, the variable's current value
    /// (the caller reads it through the reference); for a <c>ref</c> list, the list.
    /// </param>
    /// <param name="module">The declaring module, whose definition a returned record is built from.</param>
    /// <param name="release">The release function of a <c>free</c> declaration, or 0.</param>
    /// <param name="written">
    /// When the declaration has <c>ref</c> scalars or pointers, one entry per parameter: what the library left
    /// in each, for the caller to store back through its reference. Unused entries are left as they are.
    /// </param>
    /// <exception cref="OverflowException">A <c>UInt64</c> result above <c>Int64.MaxValue</c>, which the
    /// portable value representation cannot hold (FLET2003, as for any overflow).</exception>
    /// <exception cref="FletExternContractException">An argument outside its C type (FLET2005).</exception>
    /// <exception cref="FletExternNullException">NULL where a String or a Pointer was promised (FLET3105).</exception>
    internal static FletValue Invoke(
        Stub stub,
        nint function,
        FletExternFunction declaration,
        ReadOnlySpan<FletValue> arguments,
        BytecodeModule module,
        nint release = 0,
        Span<FletValue> written = default)
    {
        IReadOnlyList<FletExternType> parameters = declaration.Parameters;
        int slotCount = 0;
        bool needsBuffers = false;
        for (int index = 0; index < parameters.Count; index++)
        {
            FletExternType parameter = parameters[index];
            slotCount += SlotCount(parameter);
            needsBuffers |= parameter.IsList || parameter.IsReference || parameter.Scalar == FletExternScalar.String;
        }

        ulong* slots = stackalloc ulong[Math.Max(1, slotCount)];
        ulong* result = stackalloc ulong[Math.Max(1, SlotCount(declaration.ReturnType))];
        if (!needsBuffers)
        {
            int next = 0;
            for (int index = 0; index < parameters.Count; index++)
                next = WriteSlots(parameters[index], arguments[index], slots, next);
            stub(function, slots, result);
            return FromResult(declaration, result, module, release);
        }

        // Every buffer handed to the library — a list's elements, a string's bytes, a ref's cell — is native
        // memory owned by this call and freed when it returns, however it returns. A list already held at the
        // parameter's C width is the exception: its own array is pinned for the call and handed over as it is.
        void*[] buffers = new void*[parameters.Count];
        GCHandle[]? pinned = null;
        try
        {
            int slot = 0;
            for (int index = 0; index < parameters.Count; index++)
            {
                FletExternType parameter = parameters[index];
                if (parameter.IsList)
                {
                    FletList list = arguments[index].AsList();
                    // A count the library takes in a narrower integer is never cut short: the call is refused.
                    if (!parameter.IsReference && list.Count > parameter.CountMaximum)
                    {
                        throw new FletExternContractException(
                            $"Extern function '{declaration.Name}' was given a '{parameter.FletTypeName}' of " +
                            $"{list.Count} elements, more than its count, a '{parameter.CountCName}', can hold.");
                    }
                    FletListForm sameWidth = SameWidthForm(parameter.Scalar);
                    // UInt64 has no list form of its own width: its general form is not a C array, so never pin it.
                    if (list.Count > 0 && sameWidth != FletListForm.General && list.Form == sameWidth)
                    {
                        // Every element is already the C scalar, so none can be out of range, and what the library
                        // writes lands in the list itself, as it does natively — with no copy either way.
                        pinned ??= new GCHandle[parameters.Count];
                        pinned[index] = GCHandle.Alloc(list.Storage, GCHandleType.Pinned);
                        slots[slot++] = (ulong)pinned[index].AddrOfPinnedObject();
                        if (!parameter.IsReference)
                            slots[slot++] = (ulong)list.Count;
                        continue;
                    }
                    void* elements = list.Count == 0
                        ? null
                        : NativeMemory.Alloc((nuint)list.Count, (nuint)parameter.ScalarSize);
                    buffers[index] = elements;
                    if (list.HoldsIntegers && IsIntegerScalar(parameter.Scalar))
                    {
                        WriteIntegerElements(declaration, parameter, list.IntegerSpan, elements);
                    }
                    else
                    {
                        for (int element = 0; element < list.Count; element++)
                        {
                            FletValue value = list[element];
                            if (!FitsElement(parameter.Scalar, value))
                            {
                                throw new FletExternContractException(
                                    $"Extern function '{declaration.Name}' was given a '{parameter.FletTypeName}' " +
                                    $"whose element {element} is {value}, outside its C type.");
                            }
                            WriteElement(parameter.Scalar, elements, element, value);
                        }
                    }
                    slots[slot++] = (ulong)(nuint)elements;
                    // A ref list is its elements alone: the function takes the count elsewhere.
                    if (!parameter.IsReference)
                        slots[slot++] = (ulong)list.Count;
                    continue;
                }
                if (parameter.IsReference)
                {
                    // One cell holding the variable's value at its C width; the library reads and writes it.
                    void* cell = NativeMemory.AllocZeroed(sizeof(ulong));
                    buffers[index] = cell;
                    WriteReferenceCell(declaration, parameter, arguments[index], cell);
                    slots[slot++] = (ulong)(nuint)cell;
                    continue;
                }
                if (parameter.Scalar == FletExternScalar.String)
                {
                    void* text = arguments[index].Kind == FletValueKind.Null && parameter.IsNullable
                        ? null
                        : AllocateUtf8(declaration, arguments[index].AsString());
                    buffers[index] = text;
                    slots[slot++] = (ulong)(nuint)text;
                    continue;
                }
                slot = WriteSlots(parameter, arguments[index], slots, slot);
            }

            stub(function, slots, result);

            for (int index = 0; index < parameters.Count; index++)
            {
                FletExternType parameter = parameters[index];
                if (pinned is not null && pinned[index].IsAllocated && parameter.Scalar == FletExternScalar.Bool)
                {
                    // A C bool the library set to any non-zero byte is true, and a .NET bool must be 0 or 1.
                    FletList list = arguments[index].AsList();
                    Span<byte> flags = MemoryMarshal.Cast<bool, byte>(((bool[])list.Storage).AsSpan(0, list.Count));
                    for (int element = 0; element < flags.Length; element++)
                        flags[element] = flags[element] != 0 ? (byte)1 : (byte)0;
                }
                if (buffers[index] is null)
                    continue;
                if (parameter.IsList)
                {
                    FletList list = arguments[index].AsList();
                    // A UInt64 above Int64.MaxValue is an overflow, which the element-by-element path reports.
                    if (list.HoldsIntegers && IsIntegerScalar(parameter.Scalar) &&
                        parameter.Scalar != FletExternScalar.UInt64)
                    {
                        ReadIntegerElements(parameter.Scalar, buffers[index], list.IntegerSpanForNative);
                        continue;
                    }
                    for (int element = 0; element < list.Count; element++)
                        list.SetFromNative(element, ReadElement(parameter.Scalar, buffers[index], element));
                }
                else if (parameter.IsReference)
                {
                    FletValue value = ReadReferenceCell(declaration, parameter, buffers[index]);
                    if (!written.IsEmpty)
                        written[index] = value;
                }
            }
            return FromResult(declaration, result, module, release);
        }
        finally
        {
            foreach (void* buffer in buffers)
            {
                if (buffer is not null)
                    NativeMemory.Free(buffer);
            }
            if (pinned is not null)
            {
                foreach (GCHandle handle in pinned)
                {
                    if (handle.IsAllocated)
                        handle.Free();
                }
            }
        }
    }

    /// <summary>
    /// The list form whose array is a C array of <paramref name="scalar"/>, or the general form when there is none:
    /// a <c>UInt64</c> list is held as signed Ints, whose sign the call must check going in and coming back.
    /// </summary>
    internal static FletListForm SameWidthForm(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => FletListForm.Bool,
        FletExternScalar.Int8 => FletListForm.Int8,
        FletExternScalar.Int16 => FletListForm.Int16,
        FletExternScalar.Int32 => FletListForm.Int32,
        FletExternScalar.Int64 => FletListForm.Int64,
        FletExternScalar.UInt8 => FletListForm.UInt8,
        FletExternScalar.UInt16 => FletListForm.UInt16,
        FletExternScalar.UInt32 => FletListForm.UInt32,
        FletExternScalar.Float32 => FletListForm.Float32,
        FletExternScalar.Float64 => FletListForm.Float64,
        _ => FletListForm.General
    };

    /// <summary>
    /// Whether a call has <c>ref</c> parameters, whose arguments are references the caller reads before the
    /// call — and, for a scalar or a pointer, writes after it.
    /// </summary>
    internal static bool HasReferenceParameters(FletExternFunction declaration)
    {
        foreach (FletExternType parameter in declaration.Parameters)
        {
            if (parameter.IsReference)
                return true;
        }
        return false;
    }

    /// <summary>
    /// A Froglet String as the NUL-terminated UTF-8 a C function reads: .NET's encoding, which writes a lone
    /// surrogate as U+FFFD exactly as the native runtime does. U+0000 cannot be in a C string — the library
    /// would see a shorter one — so it is the contract error rather than a silent truncation.
    /// </summary>
    private static void* AllocateUtf8(FletExternFunction declaration, string text)
    {
        if (text.Contains('\0'))
        {
            throw new FletExternContractException(
                $"Extern function '{declaration.Name}' was given a String containing U+0000, which a C string " +
                "cannot hold; pass the bytes as a List<UInt8> instead.");
        }
        int length = System.Text.Encoding.UTF8.GetByteCount(text);
        byte* bytes = (byte*)NativeMemory.Alloc((nuint)length + 1);
        System.Text.Encoding.UTF8.GetBytes(text, new Span<byte>(bytes, length));
        bytes[length] = 0;
        return bytes;
    }

    /// <summary>
    /// A C string read back as a Froglet String: UTF-8 decoded as .NET decodes it, each ill-formed sequence
    /// becoming one U+FFFD per maximal subpart — the rule the native runtime's decoder follows too.
    /// </summary>
    internal static string ReadUtf8(nint text)
    {
        byte* bytes = (byte*)text;
        int length = 0;
        while (bytes[length] != 0)
            length++;
        return System.Text.Encoding.UTF8.GetString(bytes, length);
    }

    private static FletValue FromResult(FletExternFunction declaration, ulong* slots, BytecodeModule module,
        nint release)
    {
        FletExternType type = declaration.ReturnType;
        if (type.IsRecord)
            return FromSlots(type, slots, module);
        if (type.Scalar == FletExternScalar.String)
        {
            nint text = (nint)slots[0];
            if (text == 0)
                return NullOrFail(declaration, type, "a String");
            try
            {
                return FletValue.FromString(ReadUtf8(text));
            }
            finally
            {
                // An owned string is released once, as soon as it is copied, whatever the copy did.
                if (release != 0)
                    ((delegate* unmanaged[Cdecl]<nint, void>)release)(text);
            }
        }
        if (type.Scalar == FletExternScalar.Pointer)
        {
            nint address = (nint)slots[0];
            return address == 0 ? NullOrFail(declaration, type, "a Pointer") : FletValue.FromInteger(address);
        }
        return FromSlot(type.Scalar, slots[0]);
    }

    private static FletValue NullOrFail(FletExternFunction declaration, FletExternType type, string what)
    {
        if (type.IsNullable)
            return FletValue.Null;
        throw new FletExternNullException(
            $"Extern function '{declaration.Name}' returned NULL where it promises {what}; declare " +
            $"'{type.FletTypeName}?' if the library may return none.");
    }

    private static void WriteReferenceCell(FletExternFunction declaration, FletExternType parameter,
        FletValue value, void* cell)
    {
        if (parameter.Scalar == FletExternScalar.Pointer)
        {
            *(nint*)cell = value.Kind == FletValueKind.Null ? 0 : (nint)value.AsInteger();
            return;
        }
        if (!FitsElement(parameter.Scalar, value))
        {
            throw new FletExternContractException(
                $"Extern function '{declaration.Name}' was given a 'ref {parameter.FletTypeName}' holding " +
                $"{value}, outside its C type.");
        }
        WriteElement(parameter.Scalar, cell, 0, value);
    }

    private static FletValue ReadReferenceCell(FletExternFunction declaration, FletExternType parameter, void* cell)
    {
        if (parameter.Scalar != FletExternScalar.Pointer)
            return ReadElement(parameter.Scalar, cell, 0);
        nint address = *(nint*)cell;
        if (address != 0)
            return FletValue.FromInteger(address);
        if (parameter.IsNullable)
            return FletValue.Null;
        throw new FletExternNullException(
            $"Extern function '{declaration.Name}' left NULL in a 'ref Pointer'; declare it 'ref Pointer?' if " +
            "the library may write none.");
    }

    /// <summary>
    /// How many 64-bit slots a value occupies: one per scalar, pointer, ref or record field, two for a list
    /// passed with its count.
    /// </summary>
    private static int SlotCount(FletExternType type) =>
        type.IsRecord ? type.RecordFields.Count : type.IsList && !type.IsReference ? 2 : 1;

    private static int WriteSlots(FletExternType type, FletValue value, ulong* slots, int next)
    {
        if (type.Scalar == FletExternScalar.Pointer && !type.IsRecord)
        {
            // A Pointer is its address; a null Pointer? is NULL.
            slots[next] = value.Kind == FletValueKind.Null ? 0UL : (ulong)value.AsInteger();
            return next + 1;
        }
        if (!type.IsRecord)
        {
            slots[next] = ToSlot(type.Scalar, value);
            return next + 1;
        }

        FletRecordValue record = value.AsRecord();
        for (int field = 0; field < type.RecordFields.Count; field++)
            slots[next + field] = ToSlot(type.RecordFields[field], record.GetField(field));
        return next + type.RecordFields.Count;
    }

    private static FletValue FromSlots(FletExternType type, ulong* slots, BytecodeModule module)
    {
        if (!type.IsRecord)
            return FromSlot(type.Scalar, slots[0]);

        FletValue[] fields = new FletValue[type.RecordFields.Count];
        for (int field = 0; field < fields.Length; field++)
            fields[field] = FromSlot(type.RecordFields[field], slots[field]);
        return FletValue.FromRecordOwning(module.Records[type.RecordId], fields);
    }

    private static ulong ToSlot(FletExternScalar scalar, FletValue value) => scalar switch
    {
        FletExternScalar.Bool => value.AsBoolean() ? 1UL : 0UL,
        FletExternScalar.Float64 => BitConverter.DoubleToUInt64Bits(value.AsFloat()),
        FletExternScalar.Float32 => BitConverter.SingleToUInt32Bits((float)value.AsFloat()),
        // The stub reads the low bytes at the C width, so an in-range integer is its own slot.
        _ => (ulong)value.AsInteger()
    };

    private static FletValue FromSlot(FletExternScalar scalar, ulong slot) => scalar switch
    {
        FletExternScalar.Void => FletValue.Null,
        FletExternScalar.Bool => FletValue.FromBoolean(slot != 0),
        FletExternScalar.Float64 => FletValue.FromFloat(BitConverter.UInt64BitsToDouble(slot)),
        FletExternScalar.Float32 => FletValue.FromFloat(BitConverter.UInt32BitsToSingle((uint)slot)),
        FletExternScalar.UInt64 => slot <= long.MaxValue
            ? FletValue.FromInteger((long)slot)
            : throw new OverflowException("A UInt64 result above Int64.MaxValue cannot be held by a dynamic value."),
        // The stub widened the result with the extension its C type calls for.
        _ => FletValue.FromInteger((long)slot)
    };

    /// <summary>
    /// Whether an element is within its C type's range. A list's <c>List&lt;T&gt;</c> contract checks the
    /// list rather than each element's width — <c>add</c> stores what it is given — so the width is checked
    /// here, where the element becomes a C scalar, exactly as a scalar argument's is: out of range is the
    /// contract error FLET2005, never a truncated value.
    /// </summary>
    private static bool FitsElement(FletExternScalar scalar, FletValue value)
    {
        if (scalar is FletExternScalar.Bool)
            return value.Kind == FletValueKind.Bool;
        if (scalar is FletExternScalar.Float32 or FletExternScalar.Float64)
        {
            if (value.Kind is not (FletValueKind.Float or FletValueKind.Integer))
                return false;
            double number = value.AsFloat();
            return scalar == FletExternScalar.Float64 || !double.IsFinite(number) || Math.Abs(number) <= float.MaxValue;
        }
        if (value.Kind != FletValueKind.Integer)
            return false;
        long integer = value.AsInteger();
        return scalar switch
        {
            FletExternScalar.Int8 => integer is >= sbyte.MinValue and <= sbyte.MaxValue,
            FletExternScalar.Int16 => integer is >= short.MinValue and <= short.MaxValue,
            FletExternScalar.Int32 => integer is >= int.MinValue and <= int.MaxValue,
            FletExternScalar.UInt8 => integer is >= 0 and <= byte.MaxValue,
            FletExternScalar.UInt16 => integer is >= 0 and <= ushort.MaxValue,
            FletExternScalar.UInt32 => integer is >= 0 and <= uint.MaxValue,
            FletExternScalar.UInt64 => integer >= 0,
            _ => true
        };
    }

    private static bool IsIntegerScalar(FletExternScalar scalar) => scalar is FletExternScalar.Int8
        or FletExternScalar.Int16 or FletExternScalar.Int32 or FletExternScalar.Int64 or FletExternScalar.UInt8
        or FletExternScalar.UInt16 or FletExternScalar.UInt32 or FletExternScalar.UInt64;

    /// <summary>
    /// The elements of an Int-form list at an integer C width, in one loop per width rather than a check and a
    /// switch per element: the same range as <see cref="FitsElement"/>, and the first element outside it is the
    /// same FLET2005, with the same index and value.
    /// </summary>
    private static void WriteIntegerElements(
        FletExternFunction declaration, FletExternType parameter, ReadOnlySpan<long> values, void* buffer)
    {
        int misfit = -1;
        switch (parameter.Scalar)
        {
            case FletExternScalar.Int8:
                misfit = Narrow(values, (sbyte*)buffer, sbyte.MinValue, sbyte.MaxValue);
                break;
            case FletExternScalar.Int16:
                misfit = Narrow(values, (short*)buffer, short.MinValue, short.MaxValue);
                break;
            case FletExternScalar.Int32:
                misfit = Narrow(values, (int*)buffer, int.MinValue, int.MaxValue);
                break;
            case FletExternScalar.UInt8:
                misfit = Narrow(values, (byte*)buffer, 0, byte.MaxValue);
                break;
            case FletExternScalar.UInt16:
                misfit = Narrow(values, (ushort*)buffer, 0, ushort.MaxValue);
                break;
            case FletExternScalar.UInt32:
                misfit = Narrow(values, (uint*)buffer, 0, uint.MaxValue);
                break;
            case FletExternScalar.UInt64:
                misfit = Narrow(values, (ulong*)buffer, 0, long.MaxValue);
                break;
            case FletExternScalar.Int64:
                values.CopyTo(new Span<long>(buffer, values.Length));
                break;
            default:
                throw new InvalidOperationException($"'{parameter.Scalar}' is not an integer C type.");
        }
        if (misfit >= 0)
        {
            throw new FletExternContractException(
                $"Extern function '{declaration.Name}' was given a '{parameter.FletTypeName}' whose " +
                $"element {misfit} is {FletValue.FromInteger(values[misfit])}, outside its C type.");
        }

        static int Narrow<T>(ReadOnlySpan<long> values, T* buffer, long minimum, long maximum)
            where T : unmanaged, System.Numerics.IBinaryInteger<T>
        {
            for (int index = 0; index < values.Length; index++)
            {
                long value = values[index];
                if (value < minimum || value > maximum)
                    return index;
                buffer[index] = T.CreateTruncating(value);
            }
            return -1;
        }
    }

    /// <summary>
    /// Reads back an integer C array the native code may have written into an Int-form list, widened as
    /// <see cref="ReadElement"/> widens each element. Not for <c>UInt64</c>, whose elements may overflow.
    /// </summary>
    private static void ReadIntegerElements(FletExternScalar scalar, void* buffer, Span<long> values)
    {
        switch (scalar)
        {
            case FletExternScalar.Int8: Widen(new ReadOnlySpan<sbyte>(buffer, values.Length), values); break;
            case FletExternScalar.Int16: Widen(new ReadOnlySpan<short>(buffer, values.Length), values); break;
            case FletExternScalar.Int32: Widen(new ReadOnlySpan<int>(buffer, values.Length), values); break;
            case FletExternScalar.Int64: new ReadOnlySpan<long>(buffer, values.Length).CopyTo(values); break;
            case FletExternScalar.UInt8: Widen(new ReadOnlySpan<byte>(buffer, values.Length), values); break;
            case FletExternScalar.UInt16: Widen(new ReadOnlySpan<ushort>(buffer, values.Length), values); break;
            case FletExternScalar.UInt32: Widen(new ReadOnlySpan<uint>(buffer, values.Length), values); break;
            default: throw new InvalidOperationException($"'{scalar}' is not read back in bulk.");
        }

        static void Widen<T>(ReadOnlySpan<T> source, Span<long> values)
            where T : unmanaged, System.Numerics.IBinaryInteger<T>
        {
            for (int index = 0; index < values.Length; index++)
                values[index] = long.CreateTruncating(source[index]);
        }
    }

    /// <summary>Writes one element at its C width; <see cref="FitsElement"/> has held, so no cast wraps.</summary>
    private static void WriteElement(FletExternScalar scalar, void* buffer, int index, FletValue value)
    {
        switch (scalar)
        {
            case FletExternScalar.Bool:
                ((byte*)buffer)[index] = value.AsBoolean() ? (byte)1 : (byte)0;
                break;
            case FletExternScalar.Int8:
                ((sbyte*)buffer)[index] = (sbyte)value.AsInteger();
                break;
            case FletExternScalar.Int16:
                ((short*)buffer)[index] = (short)value.AsInteger();
                break;
            case FletExternScalar.Int32:
                ((int*)buffer)[index] = (int)value.AsInteger();
                break;
            case FletExternScalar.Int64:
                ((long*)buffer)[index] = value.AsInteger();
                break;
            case FletExternScalar.UInt8:
                ((byte*)buffer)[index] = (byte)value.AsInteger();
                break;
            case FletExternScalar.UInt16:
                ((ushort*)buffer)[index] = (ushort)value.AsInteger();
                break;
            case FletExternScalar.UInt32:
                ((uint*)buffer)[index] = (uint)value.AsInteger();
                break;
            case FletExternScalar.UInt64:
                ((ulong*)buffer)[index] = (ulong)value.AsInteger();
                break;
            case FletExternScalar.Float32:
                ((float*)buffer)[index] = (float)value.AsFloat();
                break;
            case FletExternScalar.Float64:
                ((double*)buffer)[index] = value.AsFloat();
                break;
            default:
                throw new InvalidOperationException($"Lists of '{scalar}' do not cross the C ABI.");
        }
    }

    /// <summary>Reads back one element the native code may have written, widened as its C type says.</summary>
    /// <exception cref="OverflowException">A <c>UInt64</c> above <c>Int64.MaxValue</c> (FLET2003).</exception>
    private static FletValue ReadElement(FletExternScalar scalar, void* buffer, int index) => scalar switch
    {
        FletExternScalar.Bool => FletValue.FromBoolean(((byte*)buffer)[index] != 0),
        FletExternScalar.Int8 => FletValue.FromInteger(((sbyte*)buffer)[index]),
        FletExternScalar.Int16 => FletValue.FromInteger(((short*)buffer)[index]),
        FletExternScalar.Int32 => FletValue.FromInteger(((int*)buffer)[index]),
        FletExternScalar.Int64 => FletValue.FromInteger(((long*)buffer)[index]),
        FletExternScalar.UInt8 => FletValue.FromInteger(((byte*)buffer)[index]),
        FletExternScalar.UInt16 => FletValue.FromInteger(((ushort*)buffer)[index]),
        FletExternScalar.UInt32 => FletValue.FromInteger(((uint*)buffer)[index]),
        FletExternScalar.UInt64 => FromSlot(FletExternScalar.UInt64, ((ulong*)buffer)[index]),
        FletExternScalar.Float32 => FletValue.FromFloat(((float*)buffer)[index]),
        FletExternScalar.Float64 => FletValue.FromFloat(((double*)buffer)[index]),
        _ => throw new InvalidOperationException($"Lists of '{scalar}' do not cross the C ABI.")
    };

    private static string SignatureKey(FletExternFunction declaration) =>
        $"{LayoutKey(declaration.ReturnType)}({string.Join(",", declaration.Parameters.Select(LayoutKey))})";

    /// <summary>A type as the ABI sees it: a record by its field layout, never by its name.</summary>
    private static string LayoutKey(FletExternType type) =>
        type.IsRecord ? $"{{{string.Join(",", type.RecordFields)}}}" : type.ToString();

    private static readonly object StructGate = new();
    private static readonly Dictionary<string, Type> StructTypes = new(StringComparer.Ordinal);
    private static ModuleBuilder? _structModule;

    /// <summary>
    /// A blittable CLR struct with the record's layout — sequential fields of the C scalars, a C <c>bool</c>
    /// as a byte — so the JIT passes and returns it by the platform's own struct rules: in floating-point
    /// registers for a homogeneous aggregate on arm64, by eightbyte class on x64 System V, through a hidden
    /// copy on Windows. One type per layout, kept for the process, as the stubs that use it are.
    /// </summary>
    private static Type GetStructType(IReadOnlyList<FletExternScalar> fields)
    {
        string key = string.Join(",", fields);
        lock (StructGate)
        {
            if (StructTypes.TryGetValue(key, out Type? existing))
                return existing;
            _structModule ??= AssemblyBuilder
                .DefineDynamicAssembly(new System.Reflection.AssemblyName("Froglet.ExternStructs"),
                    AssemblyBuilderAccess.Run)
                .DefineDynamicModule("Froglet.ExternStructs");
            TypeBuilder builder = _structModule.DefineType(
                $"FrogletExternStruct{StructTypes.Count}",
                System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Sealed |
                System.Reflection.TypeAttributes.SequentialLayout,
                typeof(ValueType));
            for (int index = 0; index < fields.Count; index++)
            {
                builder.DefineField($"f{index}", new FletExternType(fields[index]).ClrScalarType,
                    System.Reflection.FieldAttributes.Public);
            }
            Type created = builder.CreateType();
            StructTypes.Add(key, created);
            return created;
        }
    }

    private static Stub BuildStub(FletExternFunction declaration)
    {
        DynamicMethod method = new(
            $"FrogletExtern_{declaration.Symbol}",
            typeof(void),
            [typeof(nint), typeof(ulong*), typeof(ulong*)],
            typeof(FletExternCalls).Module,
            skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        FletExternType returnType = declaration.ReturnType;
        FletExternScalar returnScalar = returnType.Scalar;
        bool scalarResult = !returnType.IsRecord && returnScalar != FletExternScalar.Void;
        if (scalarResult)
            il.Emit(OpCodes.Ldarg_2);

        List<Type> nativeParameters = [];
        int slot = 0;
        foreach (FletExternType parameter in declaration.Parameters)
        {
            if (parameter.IsRecord)
            {
                // The struct is assembled in a local from one slot per field, then passed by value.
                Type structType = GetStructType(parameter.RecordFields);
                LocalBuilder value = il.DeclareLocal(structType);
                for (int field = 0; field < parameter.RecordFields.Count; field++)
                {
                    il.Emit(OpCodes.Ldloca, value);
                    EmitSlotAddress(il, OpCodes.Ldarg_1, slot++);
                    Type fieldType = new FletExternType(parameter.RecordFields[field]).ClrScalarType;
                    EmitLoadIndirect(il, fieldType);
                    il.Emit(OpCodes.Stfld, structType.GetField($"f{field}")!);
                }
                il.Emit(OpCodes.Ldloc, value);
                nativeParameters.Add(structType);
                continue;
            }

            Type[] types = parameter.IsReference ? [typeof(nint)]
                : parameter.IsList ? [typeof(nint), parameter.CountClrType]
                : [parameter.ClrScalarType];
            foreach (Type type in types)
            {
                EmitSlotAddress(il, OpCodes.Ldarg_1, slot++);
                EmitLoadIndirect(il, type);
                nativeParameters.Add(type);
            }
        }

        Type nativeReturn = returnType.IsRecord ? GetStructType(returnType.RecordFields) : returnType.ClrScalarType;
        il.Emit(OpCodes.Ldarg_0);
        il.EmitCalli(OpCodes.Calli, CallingConvention.Cdecl, nativeReturn, nativeParameters.ToArray());

        if (returnType.IsRecord)
        {
            LocalBuilder received = il.DeclareLocal(nativeReturn);
            il.Emit(OpCodes.Stloc, received);
            for (int field = 0; field < returnType.RecordFields.Count; field++)
            {
                EmitSlotAddress(il, OpCodes.Ldarg_2, field);
                il.Emit(OpCodes.Ldloca, received);
                il.Emit(OpCodes.Ldfld, nativeReturn.GetField($"f{field}")!);
                EmitStoreResult(il, returnType.RecordFields[field]);
            }
        }
        else if (scalarResult)
        {
            EmitStoreResult(il, returnScalar);
        }

        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Stub>();
    }

    private static void EmitSlotAddress(ILGenerator il, System.Reflection.Emit.OpCode pointer, int slot)
    {
        il.Emit(pointer);
        if (slot == 0)
            return;
        il.Emit(OpCodes.Ldc_I4, slot * sizeof(ulong));
        il.Emit(OpCodes.Add);
    }

    /// <summary>Widens a C result to its 64-bit slot with the extension its type calls for, and stores it.</summary>
    private static void EmitStoreResult(ILGenerator il, FletExternScalar scalar)
    {
        switch (scalar)
        {
            case FletExternScalar.Float64:
                il.Emit(OpCodes.Stind_R8);
                break;
            case FletExternScalar.Float32:
                il.Emit(OpCodes.Stind_R4);
                break;
            case FletExternScalar.Bool:
            case FletExternScalar.UInt8:
            case FletExternScalar.UInt16:
            case FletExternScalar.UInt32:
            case FletExternScalar.Pointer:
            case FletExternScalar.String:
                il.Emit(OpCodes.Conv_U8);
                il.Emit(OpCodes.Stind_I8);
                break;
            default:
                il.Emit(OpCodes.Conv_I8);
                il.Emit(OpCodes.Stind_I8);
                break;
        }
    }

    private static void EmitLoadIndirect(ILGenerator il, Type type)
    {
        System.Reflection.Emit.OpCode load =
            type == typeof(sbyte) ? OpCodes.Ldind_I1
            : type == typeof(byte) ? OpCodes.Ldind_U1
            : type == typeof(short) ? OpCodes.Ldind_I2
            : type == typeof(ushort) ? OpCodes.Ldind_U2
            : type == typeof(int) ? OpCodes.Ldind_I4
            : type == typeof(uint) ? OpCodes.Ldind_U4
            : type == typeof(float) ? OpCodes.Ldind_R4
            : type == typeof(double) ? OpCodes.Ldind_R8
            : type == typeof(nint) || type == typeof(nuint) ? OpCodes.Ldind_I
            : OpCodes.Ldind_I8;
        il.Emit(load);
    }

    /// <summary>
    /// The scalars a list element or a record field crossing the C ABI may have: every one but Void, each of
    /// which every backend stores at its own C width — natively in the list's own array or the struct itself.
    /// </summary>
    internal static bool IsListElementSupported(FletExternScalar scalar) =>
        scalar is not (FletExternScalar.Void or FletExternScalar.Pointer or FletExternScalar.String);
}
