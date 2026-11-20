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
        out string? message)
    {
        address = 0;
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
    /// <exception cref="OverflowException">A <c>UInt64</c> result above <c>Int64.MaxValue</c>, which the
    /// portable value representation cannot hold (FLET2003, as for any overflow).</exception>
    internal static FletValue Invoke(
        Stub stub,
        nint function,
        FletExternFunction declaration,
        ReadOnlySpan<FletValue> arguments)
    {
        IReadOnlyList<FletExternType> parameters = declaration.Parameters;
        int slotCount = 0;
        bool hasList = false;
        for (int index = 0; index < parameters.Count; index++)
        {
            slotCount += parameters[index].IsList ? 2 : 1;
            hasList |= parameters[index].IsList;
        }

        ulong* slots = stackalloc ulong[Math.Max(1, slotCount)];
        ulong result = 0;
        if (!hasList)
        {
            for (int index = 0; index < parameters.Count; index++)
                slots[index] = ToSlot(parameters[index].Scalar, arguments[index]);
            stub(function, slots, &result);
            return FromSlot(declaration.ReturnType.Scalar, result);
        }

        void*[] buffers = new void*[parameters.Count];
        try
        {
            int slot = 0;
            for (int index = 0; index < parameters.Count; index++)
            {
                FletExternType parameter = parameters[index];
                if (!parameter.IsList)
                {
                    slots[slot++] = ToSlot(parameter.Scalar, arguments[index]);
                    continue;
                }

                FletList list = arguments[index].AsList();
                void* buffer = list.Count == 0
                    ? null
                    : NativeMemory.Alloc((nuint)list.Count, (nuint)parameter.ScalarSize);
                buffers[index] = buffer;
                for (int element = 0; element < list.Count; element++)
                    WriteElement(parameter.Scalar, buffer, element, list[element]);
                slots[slot++] = (ulong)(nuint)buffer;
                slots[slot++] = (ulong)list.Count;
            }

            stub(function, slots, &result);

            for (int index = 0; index < parameters.Count; index++)
            {
                if (!parameters[index].IsList || buffers[index] is null)
                    continue;
                FletList list = arguments[index].AsList();
                for (int element = 0; element < list.Count; element++)
                    list.SetFromNative(element, ReadElement(parameters[index].Scalar, buffers[index], element));
            }
            return FromSlot(declaration.ReturnType.Scalar, result);
        }
        finally
        {
            foreach (void* buffer in buffers)
            {
                if (buffer is not null)
                    NativeMemory.Free(buffer);
            }
        }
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

    private static void WriteElement(FletExternScalar scalar, void* buffer, int index, FletValue value)
    {
        switch (scalar)
        {
            case FletExternScalar.Bool:
                ((byte*)buffer)[index] = value.AsBoolean() ? (byte)1 : (byte)0;
                break;
            case FletExternScalar.Int64:
                ((long*)buffer)[index] = value.AsInteger();
                break;
            case FletExternScalar.Float64:
                ((double*)buffer)[index] = value.AsFloat();
                break;
            default:
                throw new InvalidOperationException($"Lists of '{scalar}' do not cross the C ABI.");
        }
    }

    private static FletValue ReadElement(FletExternScalar scalar, void* buffer, int index) => scalar switch
    {
        FletExternScalar.Bool => FletValue.FromBoolean(((byte*)buffer)[index] != 0),
        FletExternScalar.Int64 => FletValue.FromInteger(((long*)buffer)[index]),
        FletExternScalar.Float64 => FletValue.FromFloat(((double*)buffer)[index]),
        _ => throw new InvalidOperationException($"Lists of '{scalar}' do not cross the C ABI.")
    };

    private static string SignatureKey(FletExternFunction declaration) =>
        $"{declaration.ReturnType}({string.Join(",", declaration.Parameters)})";

    private static Stub BuildStub(FletExternFunction declaration)
    {
        List<Type> nativeParameters = [];
        foreach (FletExternType parameter in declaration.Parameters)
        {
            if (parameter.IsList)
            {
                nativeParameters.Add(typeof(nint));
                nativeParameters.Add(typeof(nuint));
            }
            else
            {
                nativeParameters.Add(parameter.ClrScalarType);
            }
        }

        DynamicMethod method = new(
            $"FrogletExtern_{declaration.Symbol}",
            typeof(void),
            [typeof(nint), typeof(ulong*), typeof(ulong*)],
            typeof(FletExternCalls).Module,
            skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        FletExternScalar returnScalar = declaration.ReturnType.Scalar;
        if (returnScalar != FletExternScalar.Void)
            il.Emit(OpCodes.Ldarg_2);

        for (int slot = 0; slot < nativeParameters.Count; slot++)
        {
            il.Emit(OpCodes.Ldarg_1);
            if (slot > 0)
            {
                il.Emit(OpCodes.Ldc_I4, slot * sizeof(ulong));
                il.Emit(OpCodes.Add);
            }
            EmitLoadIndirect(il, nativeParameters[slot]);
        }

        il.Emit(OpCodes.Ldarg_0);
        il.EmitCalli(
            OpCodes.Calli,
            CallingConvention.Cdecl,
            declaration.ReturnType.ClrScalarType,
            nativeParameters.ToArray());

        switch (returnScalar)
        {
            case FletExternScalar.Void:
                break;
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
                il.Emit(OpCodes.Conv_U8);
                il.Emit(OpCodes.Stind_I8);
                break;
            default:
                il.Emit(OpCodes.Conv_I8);
                il.Emit(OpCodes.Stind_I8);
                break;
        }

        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Stub>();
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

    /// <summary>The list element scalars a list parameter may have: those every backend stores as C scalars.</summary>
    internal static bool IsListElementSupported(FletExternScalar scalar) =>
        scalar is FletExternScalar.Bool or FletExternScalar.Int64 or FletExternScalar.Float64;
}
