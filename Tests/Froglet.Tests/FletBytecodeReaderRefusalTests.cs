using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Every refusal of the .fletbc reader (FletBytecodeReader and its ByteSource): the primitives at their bounds, and
/// files edited section by section so that each check is reached alone, with its exact reason and where it is.
/// </summary>
public sealed class FletBytecodeReaderRefusalTests
{
    private const string Malformed = "FLET6001";
    private const string Truncated = "the file ends in the middle of a value.";

    // ───────────────────────────── the primitives ─────────────────────────────

    [Fact]
    public void EachPrimitiveReadsWhatIsJustInsideItsBound()
    {
        Assert.Equal(0UL, Source(0).ULong());
        Assert.Equal(127UL, Source(0x7F).ULong());
        Assert.Equal(128UL, Source(0x80, 0x01).ULong());
        Assert.Equal(1UL << 63, Source(0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01).ULong());
        ByteSource longest = Source(0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01);
        Assert.Equal(ulong.MaxValue, longest.ULong());
        Assert.True(longest.AtEnd);

        Assert.Equal(-1L, Source(0x01).Long());
        Assert.Equal(1L, Source(0x02).Long());
        Assert.Equal(long.MinValue, Source(0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01).Long());
        Assert.Equal(long.MaxValue, Source(0xFE, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01).Long());

        Assert.Equal(int.MaxValue, Source(0xFF, 0xFF, 0xFF, 0xFF, 0x07).Index());
        Assert.Equal(int.MaxValue, Source(0xFE, 0xFF, 0xFF, 0xFF, 0x0F).Int());
        Assert.Equal(int.MinValue, Source(0xFF, 0xFF, 0xFF, 0xFF, 0x0F).Int());

        Assert.Equal(1, Source(0x01, 0xAA).Count());
        Assert.Equal(-1, Source(0x00).CountPlusOne());
        Assert.Equal(0, Source(0x01).CountPlusOne());
        Assert.Equal(1, Source(0x02, 0xAA).CountPlusOne());

        Assert.Equal((ushort)0x1234, Source(0x34, 0x12).UInt16());
        Assert.Equal(0x12345678u, Source(0x78, 0x56, 0x34, 0x12).UInt32());
        Assert.Equal(1.0, Source(BitConverter.GetBytes(1.0)).Double());
        Assert.Equal("AB", Source(0x02, 0x41, 0x42).Utf8());
        Assert.False(Source(0x00).Bool());
        Assert.True(Source(0x01).Bool());

        ByteSource exact = Source(1, 2, 3, 4);
        exact.Skip(1);
        ByteSource slice = exact.Slice(3);
        Assert.True(exact.AtEnd);
        exact.ExpectEnd();
        Assert.Equal((byte)2, slice.Byte());
        Assert.Equal(2L + 1, slice.Offset);
    }

    public static TheoryData<string, byte[], string, long> PrimitiveRefusals() => new()
    {
        { "ULong", [0x80, 0x00], "an integer with a needless trailing byte.", 1 },
        { "ULong", [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00], "an integer with a needless trailing byte.", 1 },
        { "ULong", [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02], "an integer longer than 64 bits.", 1 },
        { "ULong", [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x81, 0x00], "an integer longer than 64 bits.", 1 },
        { "ULong", [0x80], Truncated, 2 },
        { "Index", [0x80, 0x80, 0x80, 0x80, 0x08], "2147483648 is too large for an index.", 1 },
        { "Int", [0x80, 0x80, 0x80, 0x80, 0x10], "2147483648 is too large for an operand.", 1 },
        { "Int", [0x81, 0x80, 0x80, 0x80, 0x10], "-2147483649 is too large for an operand.", 1 },
        { "Count", [0x02, 0xAA], "a count of 2 with 1 byte(s) left.", 1 },
        { "CountPlusOne", [0x03, 0xAA], "a count of 2 with 1 byte(s) left.", 1 },
        { "Utf8", [0x01, 0xFF], "a string that is not valid UTF-8.", 1 },
        { "Utf8", [0x02, 0x41], Truncated, 2 },
        { "Bool", [0x02], "a boolean byte of 2.", 1 },
        { "Byte", [], Truncated, 1 },
        { "UInt16", [0x01], Truncated, 1 },
        { "UInt32", [0x01, 0x02, 0x03], Truncated, 1 },
        { "Double", [1, 2, 3, 4, 5, 6, 7], Truncated, 1 },
        { "Skip", [0x01], Truncated, 1 },
        { "Slice", [0x01], Truncated, 1 },
        { "ExpectEnd", [0x01, 0x02], "2 unread byte(s) at the end of a section.", 1 }
    };

    [Theory]
    [MemberData(nameof(PrimitiveRefusals))]
    public void APrimitiveRefusesWhatItCannotHold(string read, byte[] bytes, string reason, long offset)
    {
        ByteSource source = Source(bytes);
        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(() => Read(source, read));
        Assert.Equal((Malformed, reason, offset), (refused.Code, refused.Reason, refused.Offset));
    }

    // ───────────────────────────── the file's frame ─────────────────────────────

    [Fact]
    public void TheTinyModuleIsReadBackWithItsDeclaredTypesAbsentOrEmpty()
    {
        BytecodeModule read = FletBytecodeFile.Read(Write(Tiny()), Host);
        Assert.Null(read.Functions[0].CellTypeNames);
        Assert.Null(read.Functions[0].CaptureTypeNames);

        read = FletBytecodeFile.Read(Write(Tiny(cells: new Dictionary<int, string>(), captureTypes: [])), Host);
        Assert.Empty(read.Functions[0].CellTypeNames!);
        Assert.Empty(read.Functions[0].CaptureTypeNames!);

        read = FletBytecodeFile.Read(Write(Tiny(cells: new Dictionary<int, string> { [0] = "Int" }, captureTypes: [null, "Int"])), Host);
        Assert.Equal("Int", read.Functions[0].CellTypeNames![0]);
        Assert.Equal([null, "Int"], read.Functions[0].CaptureTypeNames!);
    }

    [Fact]
    public void AHeaderWithAnUnknownFlagIsRefused()
    {
        byte[] bytes = Write(Tiny());
        Assert.Equal(3, bytes[8]);
        bytes[8] = 7;
        AssertRefused(bytes, "unknown header flags 0x7.", 8);
        bytes[8] = 3;
        bytes[11] = 0x80;
        AssertRefused(bytes, "unknown header flags 0x80000003.", 8);
    }

    [Fact]
    public void TheHeaderAloneEndsBeforeTheFirstSection()
    {
        byte[] bytes = Write(Tiny());
        AssertRefused(bytes[..12], "the file ends before section 1.", 12);
        AssertRefused(bytes[..11], "this is not a Froglet bytecode file (no 'FLBC' header).", 0);
    }

    [Fact]
    public void ASectionOutOfItsPlaceSaysWhatWasExpected()
    {
        File file = File.Of(Write(Tiny()));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, FletBytecodeFile.SectionDebug], file.Sections.Select(section => (int)section.Tag));

        File swapped = file.With(sections => (sections[0], sections[1]) = (sections[1], sections[0]));
        AssertRefused(swapped.Bytes(), "section 2 where section 1 was expected.", 12);

        File again = file.With(sections => sections.Add((1, [0])));
        AssertRefused(again.Bytes(), "section 1 where the end of the file was expected.", file.Bytes().Length);

        // The debug section comes after the last required one, once, and only if the header announces it.
        File early = file.With(sections => (sections[10], sections[11]) = (sections[11], sections[10]));
        AssertRefused(early.Bytes(), "section 129 where section 11 was expected.", file.OffsetOf(10));
        File twice = file.With(sections => sections.Add(sections[11]));
        AssertRefused(twice.Bytes(), "section 129 where the end of the file was expected.", file.Bytes().Length);
        File unannounced = file.With(header: 2);
        AssertRefused(unannounced.Bytes(), "section 129 where the end of the file was expected.", file.OffsetOf(11));
        File missing = file.With(sections => sections.RemoveAt(11));
        AssertRefused(missing.Bytes(), "the header announces debug information the file lacks.", file.OffsetOf(11));
        Assert.NotNull(FletBytecodeFile.Read(missing.With(header: 2).Bytes(), Host));

        // An optional section of a later minor version is skipped, but not among the required ones.
        Assert.NotNull(FletBytecodeFile.Read(file.With(sections => sections.Add((0x85, [9, 9]))).Bytes(), Host));
        File optionalEarly = file.With(sections => sections.Insert(3, (0x85, [9, 9])));
        AssertRefused(optionalEarly.Bytes(), "section 133 where section 4 was expected.", file.OffsetOf(3));
    }

    [Fact]
    public void ARequiredSectionWithBytesLeftOverIsRefused()
    {
        File file = File.Of(Write(Tiny()));
        File longer = file.With(sections => sections[0] = (1, [.. sections[0].Payload, 0]));
        AssertRefused(longer.Bytes(), "1 unread byte(s) at the end of a section.",
            longer.PayloadOffsetOf(0) + file.Sections[0].Payload.Length);
    }

    // ───────────────────────────── the sections ─────────────────────────────

    [Fact]
    public void EachSourceHasAPathAmongTheStrings()
    {
        File file = File.Of(Write(Tiny()));
        List<string> strings = file.Strings();
        int path = strings.IndexOf("main.flet");
        Assert.Equal<byte[]>([1, (byte)path, 0], file.Sections[1].Payload);
        long sources = file.PayloadOffsetOf(1);

        AssertRefused(file.With(sections => sections[1] = (2, [0])).Bytes(), "a module has at least one source.", sources + 1);
        AssertRefused(file.With(sections => sections[1] = (2, [1, (byte)strings.Count, 0])).Bytes(),
            $"string {strings.Count} of {strings.Count}.", sources + 1);

        File empty = file.WithStrings([.. strings, ""]);
        long emptySources = empty.PayloadOffsetOf(1);
        AssertRefused(empty.With(sections => sections[1] = (2, [1, (byte)strings.Count, 0])).Bytes(), "a source without a path.",
            emptySources + 1);
        AssertRefused(empty.With(sections => sections[1] = (2, [1, (byte)(strings.Count + 1), 0])).Bytes(),
            $"string {strings.Count + 1} of {strings.Count + 1}.", emptySources + 1);
    }

    [Fact]
    public void ACellTypedTwiceIsRefused()
    {
        File file = File.Of(Write(Tiny(cells: new Dictionary<int, string> { [0] = "Int", [1] = "Int" })));
        byte[] functions = file.Sections[6].Payload;
        // The function ends with its cells (two, written as three), each slot and its type, then no capture types.
        Assert.Equal(new byte[] { 3, 0, functions[^2], 1, functions[^2], 0 }, functions[^6..]);
        byte[] twice = [.. functions];
        twice[^3] = 0;
        AssertRefused(file.With(sections => sections[6] = (7, twice)).Bytes(), "cell 0 typed twice.",
            file.PayloadOffsetOf(6) + functions.Length - 3);
    }

    [Fact]
    public void TheLocalTypesSectionTypesEachSlotOnceInOrderWithinItsFunction()
    {
        File file = File.Of(Write(Tiny(locals: 3, localTypes: new Dictionary<int, string> { [2] = "Float", [0] = "Int" })));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, FletBytecodeFile.SectionDebug, FletBytecodeFile.SectionLocalTypes],
            file.Sections.Select(section => (int)section.Tag));
        List<string> strings = file.Strings();
        byte integer = (byte)strings.IndexOf("Int");
        byte real = (byte)strings.IndexOf("Float");
        // Layout 1, one function, two typed slots (written as three), each slot ascending with its type.
        Assert.Equal<byte[]>([1, 1, 3, 0, integer, 2, real], file.Sections[12].Payload);
        BytecodeModule read = FletBytecodeFile.Read(file.Bytes(), Host);
        Assert.Equal([(0, "Int"), (2, "Float")],
            read.Functions[0].LocalTypeNames!.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value)));

        long types = file.PayloadOffsetOf(12);
        File Types(byte[] payload) => file.With(sections => sections[12] = (FletBytecodeFile.SectionLocalTypes, payload));
        AssertRefused(Types([2, 1, 3, 0, integer, 2, real]).Bytes(), "local types of layout 2; this Froglet reads layout 1.", types);
        AssertRefused(Types([1, 2, 3, 0, integer, 2, real]).Bytes(), "local types for 2 functions of 1.", types + 1);
        AssertRefused(Types([1, 1, 2, 3, integer]).Bytes(), "function 0 types local 3 of 3 after local -1.", types + 3);
        AssertRefused(Types([1, 1, 3, 2, real, 0, integer]).Bytes(), "function 0 types local 0 of 3 after local 2.", types + 5);
        AssertRefused(Types([1, 1, 3, 0, integer, 0, real]).Bytes(), "function 0 types local 0 of 3 after local 0.", types + 5);
        AssertRefused(Types([1, 1, 2, 0, integer, 9]).Bytes(), "1 unread byte(s) at the end of a section.", types + 5);
        AssertRefused(file.With(sections => sections.Add(sections[12])).Bytes(),
            "section 131 where the end of the file was expected.", file.Bytes().Length);
        AssertRefused(file.With(sections => sections.Insert(10, sections[12])).Bytes(),
            "section 131 where section 11 was expected.", file.OffsetOf(10));

        // A function without types is written as 0; a file without the section (minor 1) reads with none.
        Assert.Null(FletBytecodeFile.Read(Types([1, 1, 0]).Bytes(), Host).Functions[0].LocalTypeNames);
        Assert.Null(FletBytecodeFile.Read(file.With(sections => sections.RemoveAt(12)).Bytes(), Host).Functions[0].LocalTypeNames);
        Assert.Equal(12, File.Of(Write(Tiny(locals: 3))).Sections.Count);
    }

    [Fact]
    public void ANativeReadAsTheOtherKindIsNamed()
    {
        FletHost asFunction = new FletHostBuilder().AddModule(new TwoFaced(global: false)).Build();
        FletHost asGlobal = new FletHostBuilder().AddModule(new TwoFaced(global: true)).Build();
        byte[] function = Write(Tiny(code: Call(asFunction)), asFunction);
        byte[] global = Write(Tiny(code: Call(asGlobal)), asGlobal);
        Assert.NotNull(FletBytecodeFile.Read(function, asFunction));
        Assert.NotNull(FletBytecodeFile.Read(global, asGlobal));

        long natives = File.Of(function).PayloadOffsetOf(2) + 1;
        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(() => FletBytecodeFile.Read(function, asGlobal));
        Assert.Equal(("FLET6003", "the code reads 'game.x' as a function, and this host provides a native global.", natives),
            (refused.Code, refused.Reason, refused.Offset));
        refused = Assert.Throws<FletBytecodeFormatException>(() => FletBytecodeFile.Read(global, asFunction));
        Assert.Equal(("FLET6003", "the code reads 'game.x' as a native global, and this host provides a function.", natives),
            (refused.Code, refused.Reason, refused.Offset));
    }

    [Fact]
    public void TheDebugInformationCountsWhatTheModuleHas()
    {
        File file = File.Of(Write(Tiny()));
        // No sequence point, no value point, no module local; one function (no local, no upvalue); no global.
        Assert.Equal<byte[]>([0, 0, 0, 1, 0, 0, 0], file.Sections[11].Payload);
        long debug = file.PayloadOffsetOf(11);

        AssertRefused(Debug(file, [0, 0, 0, 2, 0, 0, 0]), "the debug information counts other functions.", debug + 3);
        AssertRefused(Debug(file, [0, 0, 0, 1, 0, 0, 1, 0]), "the debug information counts other globals.", debug + 6);
        AssertRefused(Debug(file, [0, 0, 0, 1, 0, 0, 0, 0]), "1 unread byte(s) at the end of a section.", debug + 7);
    }

    [Fact]
    public void ADebugPointOrLocalOutsideTheCodeIsRefused()
    {
        File file = File.Of(Write(Tiny()));
        long debug = file.PayloadOffsetOf(11);
        byte[] rest = [0, 1, 0, 0, 0];
        int name = file.Strings().IndexOf("f");

        // A sequence point: instruction, source, line, column. The code is one instruction long.
        Assert.NotNull(FletBytecodeFile.Read(Debug(file, [1, 0, 0, 1, 1, 0, .. rest]), Host));
        AssertRefused(Debug(file, [1, 1, 0, 1, 1, 0, .. rest]), "instruction 1 of 1.", debug + 1);
        AssertRefused(Debug(file, [1, 0, 1, 1, 1, 0, .. rest]), "source 1 of 1.", debug + 2);

        // A value point: instruction, source, line, name, kind, the instruction of its result (-1: none).
        foreach (byte result in new byte[] { 0, 1 })
            Assert.NotNull(FletBytecodeFile.Read(Debug(file, [0, 1, 0, 0, 1, 0, 0, result, .. rest]), Host));
        AssertRefused(Debug(file, [0, 1, 0, 0, 1, 0, 0, 2, .. rest]), "instruction 1 of 1.", debug + 7);
        AssertRefused(Debug(file, [0, 1, 0, 0, 1, 0, 0, 3, .. rest]), "instruction -2 of 1.", debug + 7);

        // A module local: name, slot, flags, type, its range of instructions.
        byte[] Local(byte flags, byte start, byte end) => [0, 0, 1, (byte)name, 0, flags, 0, start, end, 1, 0, 0, 0];
        Assert.NotNull(FletBytecodeFile.Read(Debug(file, Local(3, 0, 1)), Host));
        Assert.NotNull(FletBytecodeFile.Read(Debug(file, Local(0, 1, 1)), Host));
        AssertRefused(Debug(file, Local(0, 1, 0)), "a local's range 1..0 is not in the code.", debug + 7);
        AssertRefused(Debug(file, Local(0, 0, 2)), "a local's range 0..2 is not in the code.", debug + 7);
        AssertRefused(Debug(file, Local(4, 0, 1)), "unknown flags 0x04.", debug + 5);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static readonly FletHost Host = FletBytecodeFileTests.Host(TextWriter.Null);

    /// <summary>The bytes behind one byte that is not theirs, so that an offset counts from the array's start.</summary>
    private static ByteSource Source(params byte[] bytes) => new([0xEE, .. bytes], 1, bytes.Length + 1);

    private static object Read(ByteSource source, string read) => read switch
    {
        "ULong" => source.ULong(),
        "Index" => source.Index(),
        "Int" => source.Int(),
        "Count" => source.Count(),
        "CountPlusOne" => source.CountPlusOne(),
        "Utf8" => source.Utf8(),
        "Bool" => source.Bool(),
        "Byte" => source.Byte(),
        "UInt16" => source.UInt16(),
        "UInt32" => source.UInt32(),
        "Double" => source.Double(),
        "Skip" => Done(() => source.Skip(2)),
        "Slice" => source.Slice(2),
        "ExpectEnd" => Done(source.ExpectEnd),
        _ => throw new ArgumentOutOfRangeException(nameof(read))
    };

    private static object Done(Action action)
    {
        action();
        return true;
    }

    private static void AssertRefused(byte[] bytes, string reason, long offset)
    {
        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(() => FletBytecodeFile.Read(bytes, Host));
        Assert.Equal((Malformed, reason, offset), (refused.Code, refused.Reason, refused.Offset));
    }

    private static byte[] Write(BytecodeModule module, FletHost? host = null) => FletBytecodeFile.Write(module, host ?? Host);

    private static byte[] Debug(File file, byte[] payload) =>
        file.With(sections => sections[11] = (FletBytecodeFile.SectionDebug, payload)).Bytes();

    /// <summary>One source, code [Halt] (or the given code), no constant or global, one function 'f' at 0.</summary>
    private static BytecodeModule Tiny(Instruction[]? code = null, IReadOnlyDictionary<int, string>? cells = null,
        IReadOnlyList<string?>? captureTypes = null, int locals = 0, IReadOnlyDictionary<int, string>? localTypes = null) =>
        new([SourceText.From("", "main.flet")], [], code ?? [new Instruction(OpCode.Halt, 0, 0, default)], [], [],
            [new FletFunction("f", 0, [], locals, null)
            {
                CellTypeNames = cells, CaptureTypeNames = captureTypes, LocalTypeNames = localTypes
            }], [], [], [], []);

    private static Instruction[] Call(FletHost host)
    {
        Assert.True(host.TryResolveFunction("game.x", out NativeFunctionDescriptor? x));
        return [new Instruction(OpCode.CallNative, x!.Id, 0, default), new Instruction(OpCode.Halt, 0, 0, default)];
    }

    /// <summary>A game whose 'x' is a function or a native global.</summary>
    private sealed class TwoFaced(bool global) : IFletModule
    {
        public FletModuleInfo Info { get; } = new("game", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            if (global)
                module.NativeGlobal("x", "Int", X, "An integer.");
            else
                module.NativeFunction("x", 0, 0, X, realTimeSafe: false, mayAllocate: false, new FletNativeFunctionInterface("An integer.", "Int", []));
        }

        private static FletCallResult X(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(1));
    }

    /// <summary>A file cut into its header and sections, to edit and put together again.</summary>
    private sealed record File(byte[] Header, List<(byte Tag, byte[] Payload)> Sections)
    {
        public static File Of(byte[] bytes)
        {
            List<(byte, byte[])> sections = [];
            ByteSource source = new(bytes, 12, bytes.Length);
            while (!source.AtEnd)
            {
                byte tag = source.Byte();
                int length = source.Index();
                int start = (int)source.Offset;
                source.Skip(length);
                sections.Add((tag, bytes[start..(start + length)]));
            }
            return new File(bytes[..12], sections);
        }

        public byte[] Bytes()
        {
            List<byte> bytes = [.. Header];
            foreach ((byte tag, byte[] payload) in Sections)
            {
                bytes.Add(tag);
                bytes.AddRange(Leb(payload.Length));
                bytes.AddRange(payload);
            }
            return [.. bytes];
        }

        public File With(Action<List<(byte Tag, byte[] Payload)>>? edit = null, byte? header = null)
        {
            List<(byte Tag, byte[] Payload)> sections = [.. Sections];
            edit?.Invoke(sections);
            byte[] copy = [.. Header];
            if (header is { } flags)
                copy[8] = flags;
            return new File(copy, sections);
        }

        /// <summary>Where section <paramref name="index"/> starts (its tag) in <see cref="Bytes"/>.</summary>
        public long OffsetOf(int index) =>
            12 + Sections.Take(index).Sum(section => 1 + Leb(section.Payload.Length).Length + section.Payload.Length);

        public long PayloadOffsetOf(int index) => OffsetOf(index) + 1 + Leb(Sections[index].Payload.Length).Length;

        public List<string> Strings()
        {
            byte[] payload = Sections[0].Payload;
            ByteSource source = new(payload, 0, payload.Length);
            int count = source.Count();
            List<string> strings = [];
            for (int index = 0; index < count; index++)
                strings.Add(source.Utf8());
            return strings;
        }

        public File WithStrings(IReadOnlyList<string> strings)
        {
            List<byte> payload = [.. Leb(strings.Count)];
            foreach (string text in strings)
            {
                byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text);
                payload.AddRange(Leb(utf8.Length));
                payload.AddRange(utf8);
            }
            return With(sections => sections[0] = (1, [.. payload]));
        }

        private static byte[] Leb(int value)
        {
            List<byte> bytes = [];
            uint rest = (uint)value;
            do
            {
                byte next = (byte)(rest & 0x7F);
                rest >>= 7;
                bytes.Add(rest == 0 ? next : (byte)(next | 0x80));
            } while (rest != 0);
            return [.. bytes];
        }
    }
}
