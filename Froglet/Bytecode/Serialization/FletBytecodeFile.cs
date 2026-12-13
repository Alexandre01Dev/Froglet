using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Bytecode.Serialization;

/// <summary>
/// The versioned file form of a <see cref="BytecodeModule"/> (<c>.fletbc</c>, FROGLET_SPEC.md §15.9): what a mod
/// ships instead of its sources. <see cref="Write"/> turns a compiled module into bytes; <see cref="Read"/> turns
/// bytes back into a module bound to the reading host's native functions, refusing anything malformed with a
/// <see cref="FletBytecodeFormatException"/> rather than an exception from deeper in the runtime.
/// </summary>
/// <remarks>
/// <para>
/// Reading checks the file's shape: its header, every length and count against the bytes left, every index
/// into the file's own tables, every enum tag, every span against its source. It does not check that the code
/// is well formed (stack heights, jump targets, slots): <see cref="Froglet.Mods.FletBytecodeVerifier"/> does,
/// and a module read from a file nobody vouches for must pass it before it runs.
/// </para>
/// <para>
/// Stability: the tags on disk are this file's tables, not the enums' numbers, so reordering <see cref="OpCode"/>
/// or <see cref="FletValueKind"/> changes nothing on disk. A new opcode or constant kind takes the next tag and
/// raises <see cref="FormatMinor"/>; a reader refuses tags it does not know. A change of meaning raises
/// <see cref="FormatMajor"/>, and a reader refuses any other major version.
/// </para>
/// </remarks>
public static class FletBytecodeFile
{
    /// <summary>"FLBC": the first four bytes of every file.</summary>
    public static ReadOnlySpan<byte> Magic => "FLBC"u8;

    public const int FormatMajor = 1;

    /// <summary>
    /// 1: <see cref="OpCode.GetIterationValue"/> (for (key, value in map)). 2: the optional section <c>0x83</c>, each
    /// function's declared local types (<see cref="FletFunction.LocalTypeNames"/>), which a reader of an earlier minor
    /// version skips.
    /// </summary>
    public const int FormatMinor = 2;

    /// <summary>The usual extension of a bytecode file.</summary>
    public const string Extension = ".fletbc";

    /// <summary>
    /// Writes <paramref name="module"/>. <paramref name="host"/> must be the host it was compiled against: its
    /// native calls name the host's functions by number, and the file names them by qualified name instead.
    /// </summary>
    /// <exception cref="FletBytecodeFormatException">
    /// FLET6004 when the module holds what a file cannot carry: an <c>extern</c> function (it binds a native
    /// library of the machine it was compiled on) or a constant of a kind the compiler never emits.
    /// </exception>
    public static byte[] Write(BytecodeModule module, FletHost host, FletBytecodeWriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(host);
        return new FletBytecodeWriter(module, host, options ?? new FletBytecodeWriteOptions()).Write();
    }

    /// <summary>
    /// Reads a module and binds its native calls to <paramref name="host"/>'s functions by qualified name.
    /// </summary>
    /// <exception cref="FletBytecodeFormatException">
    /// FLET6001 for a malformed file, FLET6002 for another format version, FLET6003 for a native function the host
    /// does not provide.
    /// </exception>
    public static BytecodeModule Read(ReadOnlySpan<byte> bytes, FletHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return new FletBytecodeReader(bytes, host).Read();
    }

    /// <summary>The qualified names of the native functions a file calls, read without binding them to a host.</summary>
    public static IReadOnlyList<string> ReadNativeImports(ReadOnlySpan<byte> bytes) =>
        FletBytecodeReader.ReadImportsOnly(bytes);

    /// <summary>
    /// The exports of a precompiled package's file (<see cref="FletPackageExports"/>), or null for a file without
    /// them, such as a mod's or a program's.
    /// </summary>
    public static FletPackageExports? ReadPackageExports(ReadOnlySpan<byte> bytes) =>
        FletBytecodeReader.ReadPackageExportsOnly(bytes);

    internal const byte SectionStrings = 1;
    internal const byte SectionSources = 2;
    internal const byte SectionNatives = 3;
    internal const byte SectionConstants = 4;
    internal const byte SectionCode = 5;
    internal const byte SectionGlobals = 6;
    internal const byte SectionFunctions = 7;
    internal const byte SectionClasses = 8;
    internal const byte SectionEnums = 9;
    internal const byte SectionRecords = 10;
    internal const byte SectionEvents = 11;

    /// <summary>Debug information: optional (its tag has the high bit), skipped by a reader that does not want it.</summary>
    internal const byte SectionDebug = 0x80 | 1;

    /// <summary>The exports of a precompiled package (<see cref="FletPackageExports"/>); optional.</summary>
    internal const byte SectionPackage = 0x80 | 2;

    /// <summary>
    /// The type each function's local slots are declared with (<see cref="FletFunction.LocalTypeNames"/>); optional,
    /// kept by a stripped file: it is part of the code's types, not of its debug information.
    /// </summary>
    internal const byte SectionLocalTypes = 0x80 | 3;

    /// <summary>The layout of <see cref="SectionLocalTypes"/>, its first number.</summary>
    internal const int LocalTypesLayout = 1;

    /// <summary>
    /// The Java methods a jvm program's <c>extern "java:…"</c> functions call, in the order of
    /// <see cref="BytecodeModule.Externs"/> (the operand of <c>CallExtern</c>): optional, since only Tools/FletJvm runs
    /// such a program. Each is its class's binary name (<c>java/lang/Math</c>), the method's name and its descriptor.
    /// </summary>
    internal const byte SectionJavaExterns = 0x80 | 4;

    /// <summary>The layout of <see cref="SectionJavaExterns"/>, its first number.</summary>
    internal const int JavaExternsLayout = 1;

    /// <summary>A section whose tag has this bit may be skipped by a reader that does not know it.</summary>
    internal const byte OptionalSectionBit = 0x80;

    internal const uint FlagHasDebugInfo = 1;
    internal const uint FlagHasSourceText = 2;

    /// <summary>
    /// The opcode of each tag, in tag order. Append only: a tag never changes meaning within a major version.
    /// </summary>
    internal static readonly OpCode[] OpCodeByTag =
    [
        OpCode.LoadConstant, OpCode.LoadGlobal, OpCode.StoreGlobal, OpCode.LoadLocal, OpCode.StoreLocal,
        OpCode.CreateLocalReference, OpCode.CreateGlobalReference, OpCode.CreateObjectFieldReference,
        OpCode.CreateNativePropertyReference, OpCode.CreateIndexReference, OpCode.LoadReference,
        OpCode.StoreReference, OpCode.StoreReferenceDiscard, OpCode.CheckType, OpCode.TypeIs, OpCode.CopyValue,
        OpCode.Duplicate, OpCode.Add, OpCode.Subtract, OpCode.Multiply, OpCode.Divide, OpCode.Remainder,
        OpCode.Negate, OpCode.Not, OpCode.Equal, OpCode.NotEqual, OpCode.Less, OpCode.LessOrEqual, OpCode.Greater,
        OpCode.GreaterOrEqual, OpCode.ToBoolean, OpCode.Jump, OpCode.JumpIfFalse, OpCode.CallFlet,
        OpCode.CallObjectMethod, OpCode.CallNative, OpCode.CreateObject, OpCode.CreateError, OpCode.GetObjectField,
        OpCode.SetObjectField, OpCode.InitializeObjectField, OpCode.CreateList, OpCode.CreateMap, OpCode.GetIndex,
        OpCode.SetIndex, OpCode.SliceList, OpCode.GetIterationVersion, OpCode.GetIterationCount,
        OpCode.GetIterationItem, OpCode.CheckRangeStep, OpCode.EnterTry, OpCode.LeaveTry, OpCode.LeaveCatch,
        OpCode.Throw, OpCode.GetNativeProperty, OpCode.CallNativeMethod, OpCode.Return, OpCode.Pop, OpCode.Halt,
        OpCode.AppendChildren, OpCode.MakeClosure, OpCode.LoadUpvalue, OpCode.StoreUpvalue,
        OpCode.CreateUpvalueReference, OpCode.CallValue, OpCode.FreshLocalCell, OpCode.FreshGlobalCell,
        OpCode.MakeEnum, OpCode.IsEnumVariant, OpCode.GetEnumPayload, OpCode.MakeRecord, OpCode.CopyRecord,
        OpCode.GetRecordField, OpCode.UpdateRecordField, OpCode.CallExtern, OpCode.CreateCollection,
        OpCode.CreateFuture, OpCode.CompleteFuture, OpCode.CompletedFuture, OpCode.FutureThen, OpCode.CastType,
        OpCode.GetIterationValue
    ];

    /// <summary>The value kinds <see cref="OpCode.CreateCollection"/> may name, by tag. Append only.</summary>
    internal static readonly FletValueKind[] ValueKindByTag =
    [
        FletValueKind.Null, FletValueKind.Bool, FletValueKind.Integer, FletValueKind.Float, FletValueKind.String,
        FletValueKind.NativeObject, FletValueKind.Object, FletValueKind.List, FletValueKind.Map, FletValueKind.Error,
        FletValueKind.Reference, FletValueKind.Length, FletValueKind.LengthUnit, FletValueKind.Function,
        FletValueKind.Enum, FletValueKind.Record, FletValueKind.Future, FletValueKind.Set, FletValueKind.Deque,
        FletValueKind.PriorityQueue, FletValueKind.PersistentList, FletValueKind.PersistentMap,
        FletValueKind.SortedSet, FletValueKind.SortedMap, FletValueKind.SlotMap, FletValueKind.Shared
    ];

    /// <summary>Length units by tag. Append only.</summary>
    internal static readonly LengthUnit[] LengthUnitByTag =
    [
        LengthUnit.Px, LengthUnit.Em, LengthUnit.Rem, LengthUnit.Vw, LengthUnit.Vh, LengthUnit.Percent, LengthUnit.Fr
    ];

    internal static readonly FletCaptureSource[] CaptureSourceByTag =
        [FletCaptureSource.Local, FletCaptureSource.Upvalue, FletCaptureSource.Global];

    internal static readonly FletFieldDefaultKind[] FieldDefaultByTag =
    [
        FletFieldDefaultKind.Value, FletFieldDefaultKind.EmptyList, FletFieldDefaultKind.EmptyMap,
        FletFieldDefaultKind.EmptySet, FletFieldDefaultKind.EmptyDeque, FletFieldDefaultKind.EmptyPriorityQueue,
        FletFieldDefaultKind.EmptySortedSet, FletFieldDefaultKind.EmptySortedMap, FletFieldDefaultKind.EmptySlotMap
    ];

    internal static readonly FletValuePointKind[] ValuePointByTag =
        [FletValuePointKind.Assignment, FletValuePointKind.Argument, FletValuePointKind.Result];

    // Constant tags.
    internal const byte ConstantNull = 0;
    internal const byte ConstantFalse = 1;
    internal const byte ConstantTrue = 2;
    internal const byte ConstantInteger = 3;
    internal const byte ConstantFloat = 4;
    internal const byte ConstantString = 5;
    internal const byte ConstantLength = 6;
    internal const byte ConstantLengthUnit = 7;

    internal static int TagOf<T>(T[] table, T value) where T : struct, Enum
    {
        for (int tag = 0; tag < table.Length; tag++)
        {
            if (EqualityComparer<T>.Default.Equals(table[tag], value))
                return tag;
        }
        throw new InvalidOperationException($"{typeof(T).Name}.{value} has no tag in the bytecode file format.");
    }
}

/// <summary>What <see cref="FletBytecodeFile.Write"/> leaves out.</summary>
public sealed record FletBytecodeWriteOptions
{
    /// <summary>
    /// Leaves out the sources' text, the debug information and every span: errors then name a file but no line,
    /// and a debugger sees no locals. The code, its types and its names stay, so it runs and checks as before.
    /// </summary>
    public bool Strip { get; init; }

    /// <summary>
    /// The folder source paths are written relative to (with '/'), so that a file does not carry the author's own
    /// folders. A path outside it keeps only its file name. Null keeps paths as they are.
    /// </summary>
    public string? SourceRoot { get; init; }

    /// <summary>For a precompiled package: its exports, written as the optional section <c>0x82</c>.</summary>
    public FletPackageExports? Package { get; init; }
}

/// <summary>A bytecode file that cannot be written or read, with its diagnostic code and, when reading, the offset.</summary>
public sealed class FletBytecodeFormatException : Exception
{
    public FletBytecodeFormatException(string code, string message, long offset = -1)
        : base(offset >= 0 ? $"{code}: {message} (at byte {offset})" : $"{code}: {message}")
    {
        Code = code;
        Offset = offset;
        Reason = message;
    }

    /// <summary>FLET6001 malformed, FLET6002 version, FLET6003 missing native function, FLET6004 not writable.</summary>
    public string Code { get; }

    /// <summary>The byte at which reading stopped, or -1.</summary>
    public long Offset { get; }

    /// <summary>The message without its code and offset.</summary>
    public string Reason { get; }
}
