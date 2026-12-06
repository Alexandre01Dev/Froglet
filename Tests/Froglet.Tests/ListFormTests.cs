using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The forms of a list (<see cref="FletListForm"/>): a list of scalars keeps them at their own width, and moves to a
/// wider form, once, when a value arrives that its form cannot hold exactly. These tests hold the representation to
/// its one promise — that it never changes a value, a version or a result — and check that each tier picks the form
/// the static type asks for.
/// </summary>
public sealed class ListFormTests
{
    private static FletList Narrow(FletListForm form, params FletValue[] values) =>
        FletList.Create(1, values, form);

    private static FletValue I(long value) => FletValue.FromInteger(value);

    private static FletValue F(double value) => FletValue.FromFloat(value);

    public static TheoryData<byte, long, long> IntegerRanges => new()
    {
        { (byte)FletListForm.Int8, sbyte.MinValue, sbyte.MaxValue },
        { (byte)FletListForm.UInt8, byte.MinValue, byte.MaxValue },
        { (byte)FletListForm.Int16, short.MinValue, short.MaxValue },
        { (byte)FletListForm.UInt16, ushort.MinValue, ushort.MaxValue },
        { (byte)FletListForm.Int32, int.MinValue, int.MaxValue },
        { (byte)FletListForm.UInt32, uint.MinValue, uint.MaxValue },
    };

    [Theory]
    [MemberData(nameof(IntegerRanges))]
    public void AnIntegerFormHoldsItsWholeRangeAndWidensJustOutsideIt(byte formCode, long minimum, long maximum)
    {
        FletListForm form = (FletListForm)formCode;
        FletList list = Narrow(form, I(minimum), I(maximum));
        Assert.Equal(form, list.Form);
        Assert.Equal(form, Narrow(form, I(minimum)).Form);
        Assert.Equal([I(minimum), I(maximum)], list.ToArray());
        Assert.Equal(FletListForms.ElementType(form), list.Storage.GetType().GetElementType());

        // One past either end: the list keeps every value and moves to the Int form, never wraps.
        FletList below = Narrow(form, I(maximum));
        below.Add(I(minimum - 1));
        Assert.Equal(FletListForm.Int64, below.Form);
        Assert.Equal([I(maximum), I(minimum - 1)], below.ToArray());

        FletList above = Narrow(form, I(minimum));
        above[0] = I(maximum + 1);
        Assert.Equal(FletListForm.Int64, above.Form);
        Assert.Equal(I(maximum + 1), above[0]);

        Assert.Equal(FletListForm.Int64, Narrow(form, I(minimum), I(maximum + 1)).Form);
        Assert.Equal(FletListForm.Int64, Narrow(form, I(minimum - 1), I(maximum)).Form);
    }

    [Fact]
    public void AnIntegerFormGivenSomethingElseBecomesGeneral()
    {
        FletList list = Narrow(FletListForm.UInt8, I(1), I(2));
        list.Add(FletValue.FromString("three"));
        Assert.Equal(FletListForm.General, list.Form);
        Assert.Equal([I(1), I(2), FletValue.FromString("three")], list.ToArray());

        FletList floats = Narrow(FletListForm.Int16, I(7));
        floats[0] = F(1.5);
        Assert.Equal(FletListForm.General, floats.Form);
        Assert.Equal(F(1.5), floats[0]);
        Assert.Equal(FletValueKind.Float, floats[0].Kind);

        Assert.Equal(FletListForm.General, Narrow(FletListForm.Int32, I(1), FletValue.True).Form);
    }

    [Fact]
    public void TheFloat32FormKeepsOnlyWhatAFloatHoldsBitForBit()
    {
        double[] exact = [0.5, -0.0, 0.0, double.PositiveInfinity, double.NegativeInfinity, double.NaN, Math.ScaleB(1.0, 100), float.MaxValue];
        FletList list = Narrow(FletListForm.Float32, [.. exact.Select(F)]);
        Assert.Equal(FletListForm.Float32, list.Form);
        for (int index = 0; index < exact.Length; index++)
            Assert.Equal(BitConverter.DoubleToInt64Bits(exact[index]), BitConverter.DoubleToInt64Bits(list[index].AsFloat()));

        // 0.1 is not a float: the list moves to the Float form and keeps 0.1 exactly, as the VM holds a Float32.
        list.Add(F(0.1));
        Assert.Equal(FletListForm.Float64, list.Form);
        Assert.Equal(0.1, list[^1].AsFloat());
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(list[1].AsFloat()));

        // A NaN with a payload a float would drop, and a value past the float range.
        double payload = BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_0001);
        FletList nan = Narrow(FletListForm.Float32, F(payload));
        Assert.Equal(FletListForm.Float64, nan.Form);
        Assert.Equal(0x7FF8_0000_0000_0001, BitConverter.DoubleToInt64Bits(nan[0].AsFloat()));
        Assert.Equal(FletListForm.Float64, Narrow(FletListForm.Float32, F(1e300)).Form);

        Assert.Equal(FletListForm.General, Narrow(FletListForm.Float32, I(1)).Form);
        Assert.Equal(FletListForm.General, Narrow(FletListForm.Float64, F(1.0), I(1)).Form);
        Assert.Equal(FletValueKind.Integer, Narrow(FletListForm.Float64, F(1.0), I(1))[1].Kind);
        Assert.Equal(FletListForm.Float64, Narrow(FletListForm.Float64, F(1e300), F(double.NaN)).Form);
    }

    [Fact]
    public void TheBoolFormHoldsBoolsOnly()
    {
        FletList flags = Narrow(FletListForm.Bool, FletValue.True, FletValue.False, FletValue.True);
        Assert.Equal(FletListForm.Bool, flags.Form);
        Assert.Equal([FletValue.True, FletValue.False, FletValue.True], flags.ToArray());
        Assert.Equal(1, flags.IndexOf(FletValue.False));
        flags.Add(I(1));
        Assert.Equal(FletListForm.General, flags.Form);
        Assert.Equal(FletValueKind.Integer, flags[3].Kind);
        Assert.Equal(FletValue.True, flags[2]);
    }

    [Theory]
    [InlineData((byte)FletListForm.Int64)]
    [InlineData((byte)FletListForm.UInt8)]
    [InlineData((byte)FletListForm.Int16)]
    [InlineData((byte)FletListForm.General)]
    public void EveryMemberBehavesTheSameInEveryForm(byte formCode)
    {
        FletListForm form = (FletListForm)formCode;
        FletList list = form == FletListForm.General
            ? FletList.Adopt(1, [I(1), I(2), I(3), I(4), I(5)])
            : Narrow(form, I(1), I(2), I(3), I(4), I(5));
        Assert.Equal(form, list.Form);
        Assert.Equal(5, list.Count);
        Assert.Equal(0, list.Version);
        Assert.True(list.Contains(I(4)));
        Assert.False(list.Contains(I(6)));
        Assert.Equal(2, list.IndexOf(I(3)));
        Assert.Equal(-1, list.IndexOf(F(3.5)));

        // Appending past the capacity grows it in the same form, one version step per change.
        for (int value = 6; value <= 20; value++)
            list.Add(I(value));
        Assert.Equal(form, list.Form);
        Assert.Equal(15, list.Version);
        Assert.Equal(Enumerable.Range(1, 20).Select(value => I(value)), list);
        // Full to its capacity: one past the end is refused as an index, not read from beyond the array.
        Assert.Throws<ArgumentOutOfRangeException>(() => list.RemoveAt(list.Count));

        Assert.Equal(I(1), list.RemoveAt(0));
        Assert.Equal(I(20), list.RemoveAt(list.Count - 1));
        Assert.Equal(Enumerable.Range(2, 18).Select(value => I(value)), list);
        Assert.Equal(17, list.Version);

        list.SetUnchecked(0, I(9));
        Assert.Equal(I(9), list.GetUnchecked(0));
        Assert.Equal(18, list.Version);

        // What a native function writes is not a Froglet mutation.
        list.SetFromNative(1, I(8));
        Assert.Equal(I(8), list[1]);
        Assert.Equal(18, list.Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => list.SetFromNative(list.Count, I(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => list[list.Count]);
        Assert.Throws<ArgumentOutOfRangeException>(() => list[-1] = I(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.RemoveAt(list.Count));

        list.Clear();
        Assert.Empty(list);
        Assert.Equal(19, list.Version);
        list.Clear();
        Assert.Equal(19, list.Version);
        list.AddInteger(42);
        Assert.Equal([I(42)], list.ToArray());
        Assert.Equal(20, list.Version);
        list[0] = I(43);
        Assert.Equal(I(43), list[0]);
        Assert.Equal(21, list.Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => list[list.Count] = I(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.RemoveAt(-1));
        Assert.Equal([I(43)], list.ToArray());
    }

    [Fact]
    public void AddIntegerKeepsANarrowFormAndWidensOnlyWhenItMust()
    {
        FletList bytes = FletList.CreateEmpty(1, FletListForm.UInt8);
        bytes.AddInteger(255);
        bytes.AddInteger(0);
        Assert.Equal(FletListForm.UInt8, bytes.Form);
        Assert.Equal(2, bytes.Version);
        bytes.AddInteger(256);
        Assert.Equal(FletListForm.Int64, bytes.Form);
        Assert.Equal([I(255), I(0), I(256)], bytes.ToArray());
        Assert.Equal(3, bytes.Version);
        Assert.True(bytes.HoldsIntegers);
        Assert.Equal([255L, 0, 256], bytes.IntegerSpan.ToArray());

        FletList integers = FletList.AdoptIntegers(1, [1, 2]);
        integers.SetIntegerUnchecked(1, 7);
        Assert.Equal(7, integers.GetIntegerUnchecked(1));
        Assert.Equal(1, integers.Version);
    }

    [Fact]
    public void AListWithNoHintStartsInTheIntFormAsBefore()
    {
        Assert.Equal(FletListForm.Int64, FletList.CreateEmpty(1, FletListForm.General).Form);
        Assert.Equal(FletListForm.Int64, FletList.Create(1, [], FletListForm.General).Form);
        Assert.Equal(FletListForm.Int64, FletList.Adopt(1, []).Form);
        Assert.Equal(FletListForm.General, FletList.Create(1, [I(1)], FletListForm.General).Form);
        Assert.Equal(FletListForm.Float32, FletList.Create(1, [], FletListForm.Float32).Form);
        Assert.Equal(FletListForm.Int64, new FletList(1, []).Form);
        Assert.Equal(FletListForm.General, new FletList(1, [I(1)]).Form);
        // A sequence of unknown length is added element by element, from the Int form.
        IEnumerable<FletValue> Unknown() => Enumerable.Range(0, 3).Select(value => I(value)).Where(_ => true);
        Assert.Equal(FletListForm.Int64, new FletList(1, Unknown()).Form);
        Assert.Equal(0, new FletList(1, Unknown()).Version);
        Assert.Equal([I(0), I(1), I(2)], new FletList(1, Unknown()).ToArray());
    }

    [Fact]
    public void ScalarFormsAreShareableAndExposeTheirBytes()
    {
        FletList bytes = FletList.AdoptBytes(1, [1, 2, 255]);
        Assert.Equal(FletListForm.UInt8, bytes.Form);
        Assert.True(bytes.HoldsScalars);
        Assert.False(bytes.HoldsIntegers);
        Assert.Equal(new byte[] { 1, 2, 255 }, bytes.ByteSpan.ToArray());
        Assert.True(bytes.IntegerSpan.IsEmpty);
        Assert.True(FletList.AdoptIntegers(1, [1]).ByteSpan.IsEmpty);
        Assert.False(FletList.Adopt(1, [I(1)]).HoldsScalars);
        Assert.True(FletList.Adopt(1, []).HoldsScalars);
    }

    [Theory]
    [InlineData((byte)FletListForm.UInt8)]
    [InlineData((byte)FletListForm.Int64)]
    [InlineData((byte)FletListForm.Float64)]
    [InlineData((byte)FletListForm.General)]
    public void ASliceKeepsItsSourcesForm(byte formCode)
    {
        FletListForm form = (FletListForm)formCode;
        FletValue Element(int value) => form == FletListForm.Float64 ? F(value) : I(value);
        FletValue[] values = [.. Enumerable.Range(0, 10).Select(Element)];
        FletList list = form == FletListForm.General ? FletList.Adopt(1, values) : Narrow(form, values);

        FletList forward = list.Slice(2, 1, 5, 1);
        Assert.Equal(form, forward.Form);
        Assert.Equal(2, forward.Identity);
        Assert.Equal([Element(1), Element(2), Element(3), Element(4)], forward.ToArray());

        FletList stepped = list.Slice(3, 0, 10, 3);
        Assert.Equal(form, stepped.Form);
        Assert.Equal([Element(0), Element(3), Element(6), Element(9)], stepped.ToArray());

        FletList backward = list.Slice(4, 9, -1, -4);
        Assert.Equal([Element(9), Element(5), Element(1)], backward.ToArray());

        FletList empty = list.Slice(5, 4, 4, 1);
        Assert.Empty(empty);
        Assert.Equal(form == FletListForm.General ? FletListForm.Int64 : form, empty.Form);

        // Bounds that meet, or that lie against the step's direction, give nothing.
        Assert.Empty(list.Slice(6, 3, 3, 2));
        Assert.Empty(list.Slice(6, 5, 3, 1));
        Assert.Empty(list.Slice(6, 3, 3, -2));
        Assert.Empty(list.Slice(6, 3, 5, -1));

        // The slice is a copy: writing it leaves the source as it was.
        forward[0] = Element(99);
        Assert.Equal(Element(1), list[1]);
    }

    [Fact]
    public void AppendingChildrenFlattensListsSkipsNullAndRefusesOnlyACycle()
    {
        // A sublist reached twice is shared, not a cycle; it is flattened each time.
        FletList shared = FletList.Create(2, [I(3)], FletListForm.UInt8);
        FletList nested = FletList.Adopt(3, [I(2), FletValue.Null, FletValue.FromList(shared), FletValue.FromList(shared)]);
        FletList target = FletList.CreateEmpty(1, FletListForm.Int64);
        Assert.True(target.TryAppendChildren(I(1)));
        Assert.True(target.TryAppendChildren(FletValue.FromList(nested)));
        Assert.True(target.TryAppendChildren(FletValue.Null));
        Assert.Equal([I(1), I(2), I(3), I(3)], target.ToArray());

        FletList cyclic = FletList.Adopt(4, [I(5), FletValue.Null]);
        cyclic[1] = FletValue.FromList(cyclic);
        Assert.False(FletList.CreateEmpty(5, FletListForm.General).TryAppendChildren(FletValue.FromList(cyclic)));
    }

    [Theory]
    [InlineData("List<Int>", (byte)FletListForm.Int64)]
    [InlineData("List<Int64>", (byte)FletListForm.Int64)]
    [InlineData("List<UInt64>", (byte)FletListForm.Int64)]
    [InlineData("List<Int8>", (byte)FletListForm.Int8)]
    [InlineData("List<UInt8>", (byte)FletListForm.UInt8)]
    [InlineData("List<Byte>", (byte)FletListForm.UInt8)]
    [InlineData("List<Int16>", (byte)FletListForm.Int16)]
    [InlineData("List<UInt16>", (byte)FletListForm.UInt16)]
    [InlineData("List<Int32>", (byte)FletListForm.Int32)]
    [InlineData("List<UInt32>", (byte)FletListForm.UInt32)]
    [InlineData("List<Float32>", (byte)FletListForm.Float32)]
    [InlineData("List<Float>", (byte)FletListForm.Float64)]
    [InlineData("List<Float64>", (byte)FletListForm.Float64)]
    [InlineData("List<Bool>", (byte)FletListForm.Bool)]
    [InlineData("ReadList<UInt8>", (byte)FletListForm.UInt8)]
    [InlineData("List<UInt8>?", (byte)FletListForm.UInt8)]
    [InlineData("List<UInt8?>", (byte)FletListForm.General)]
    [InlineData("List<String>", (byte)FletListForm.General)]
    [InlineData("List<Any>", (byte)FletListForm.General)]
    [InlineData("List", (byte)FletListForm.General)]
    [InlineData("Map<Int, Int>", (byte)FletListForm.General)]
    [InlineData("UInt8", (byte)FletListForm.General)]
    public void TheStaticTypeNamesTheForm(string typeName, byte expected) =>
        Assert.Equal((FletListForm)expected, FletListForms.ForListType(typeName));

    [Theory]
    [InlineData(-1, (byte)FletListForm.General)]
    [InlineData(0, (byte)FletListForm.General)]
    [InlineData(1, (byte)FletListForm.Int64)]
    [InlineData(3, (byte)FletListForm.UInt8)]
    [InlineData(10, (byte)FletListForm.Bool)]
    [InlineData(11, (byte)FletListForm.General)]
    public void AnOperandOutsideTheFormsIsNoHint(int operand, byte expected) =>
        Assert.Equal((FletListForm)expected, FletListForms.FromOperand(operand));

    [Fact]
    public void EveryFormAllocatesItsOwnElementType()
    {
        for (FletListForm form = FletListForm.General; form <= FletListForms.Last; form++)
        {
            Array storage = FletListForms.Allocate(form, 3);
            Assert.Equal(FletListForms.ElementType(form), storage.GetType().GetElementType());
            Assert.Equal(3, storage.Length);
            Assert.Empty(FletListForms.Allocate(form, 0));
        }
    }

    // ─── the tiers: which form each builds, and that the form changes nothing a program sees ───

    private const string Builders = """
        class Buffer {
            var bytes: List<UInt8>;
            var flags: List<Bool>;
        }
        fun literal(): List<UInt8> { List<UInt8> bytes = [1, 2, 255]; return bytes; }
        fun constructed(): List<UInt16> {
            List<UInt16> values = List<UInt16>();
            UInt16 big = 65535;
            values.add(big);
            return values;
        }
        fun field(): List<UInt8> { Buffer buffer = Buffer(); buffer.bytes.add(7); return buffer.bytes; }
        fun flags(): List<Bool> { Buffer buffer = Buffer(); buffer.flags.add(true); return buffer.flags; }
        fun floats(): List<Float32> { List<Float32> values = [0.5, 0.25]; return values; }
        fun doubles(): List<Float> { List<Float> values = [0.1, 2.0]; return values; }
        fun integers(): List<Int> { List<Int> values = [1, 2]; return values; }
        fun untyped(): List<Int> { return [1, 2]; }
        fun generic<T>(value: T): List<T> { List<T> values = [value]; return values; }
        fun erased(): List<UInt8> { UInt8 one = 1; return generic(one); }
        // The typed IL tier compiles what the module's code reaches.
        var reached = [str(literal()), str(constructed()), str(field()), str(flags()), str(floats()), str(doubles()),
            str(integers()), str(untyped()), str(erased())];
        """;

    public static TheoryData<string, byte, string> Built => new()
    {
        { "literal", (byte)FletListForm.UInt8, "[1, 2, 255]" },
        { "constructed", (byte)FletListForm.UInt16, "[65535]" },
        { "field", (byte)FletListForm.UInt8, "[7]" },
        { "flags", (byte)FletListForm.Bool, "[true]" },
        { "floats", (byte)FletListForm.Float32, "[0.5, 0.25]" },
        { "doubles", (byte)FletListForm.Float64, "[0.1, 2]" },
        { "integers", (byte)FletListForm.Int64, "[1, 2]" },
        { "erased", (byte)FletListForm.General, "[1]" },
    };

    private static FletHost CreateHost() =>
        new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    private static BytecodeModule Compile(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "forms.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    [Theory]
    [MemberData(nameof(Built))]
    public void EachTierBuildsTheFormTheStaticTypeAsksFor(string function, byte formCode, string shown)
    {
        FletListForm form = (FletListForm)formCode;
        FletHost host = CreateHost();
        BytecodeModule module = Compile(Builders, host);

        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult onVm = machine.InvokeFunction(function, []);
        Assert.True(onVm.IsSuccess, onVm.Error?.ToString());
        Assert.Equal(form, onVm.Value.AsList().Form);
        Assert.Equal(shown, onVm.Value.ToDisplayString());

        FletIlModuleCompilationResult il = new FletIlCompiler(module, host).CompileModule(null);
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule compiled = il.Module!;
        compiled.Initialize();
        FletExecutionResult onIl = compiled.InvokeFunction(function, ReadOnlySpan<FletValue>.Empty);
        Assert.True(onIl.IsSuccess, onIl.Error?.ToString());
        Assert.Equal(form, onIl.Value.AsList().Form);
        Assert.Equal(shown, onIl.Value.ToDisplayString());
    }

    [Fact]
    public void AnUntypedLiteralIsNotTagged()
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(Builders, host);
        FletFunction untyped = module.Functions.Single(function => function.Name == "untyped");
        Instruction create = module.Instructions.Skip(untyped.EntryPoint)
            .First(instruction => instruction.OpCode == OpCode.CreateList);
        Assert.Equal(0, create.Operand2);
        FletFunction literal = module.Functions.Single(function => function.Name == "literal");
        Assert.Equal((int)FletListForm.UInt8, module.Instructions.Skip(literal.EntryPoint)
            .First(instruction => instruction.OpCode == OpCode.CreateList).Operand2);
    }

    // The virtual machine does not check `add` against a narrow element type (FROGLET_SPEC.md §14.6.2), so a
    // List<UInt8> there holds 300; the form must widen rather than wrap it, and everything the program sees — the
    // values, their sum, the text, equality (by identity, as for every list) and iteration — must be what it was.
    private const string Semantics = """
        fun kernel(extra: Int): String {
            List<UInt8> bytes = [1, 2, 3];
            bytes.add(extra);
            Int total = 0;
            for (value in bytes) { total += value; }
            List<Int> same = [1, 2, 3, extra];
            List<Bool> flags = [true, false];
            flags.add(bytes.contains(extra));
            List<Float32> halves = [0.5];
            halves.add(0.25);
            return str(bytes) + " " + str(total) + " " + str(bytes == same) + " " + str(flags) + " " +
                str(bytes.indexOf(extra)) + " " + str(bytes[1:]) + " " + str(halves) + " " + str(bytes.length);
        }
        String reached = kernel(1);
        """;

    [Theory]
    // The typed IL tier checks each element against UInt8 as the loop reads it, so 300 stops it there: that was so
    // before lists had forms (the VM and the IL tier part on unchecked adds, not on the form), and stays so.
    [InlineData(200, "[1, 2, 3, 200] 206 false [true, false, true] 3 [2, 3, 200] [0.5, 0.25] 4", null)]
    [InlineData(300, "[1, 2, 3, 300] 306 false [true, false, true] 3 [2, 3, 300] [0.5, 0.25] 4", "FLET2005")]
    public void TheFormChangesNothingAProgramSees(long extra, string expected, string? ilError)
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(Semantics, host);
        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult onVm = machine.InvokeFunction("kernel", [I(extra)]);
        Assert.True(onVm.IsSuccess, onVm.Error?.ToString());
        Assert.Equal(expected, onVm.Value.AsString());

        FletIlModuleCompilationResult il = new FletIlCompiler(module, host).CompileModule(null);
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule compiled = il.Module!;
        compiled.Initialize();
        FletExecutionResult onIl = compiled.InvokeFunction("kernel", [I(extra)]);
        if (ilError is not null)
        {
            Assert.Equal(ilError, onIl.Error?.Code);
            return;
        }
        Assert.True(onIl.IsSuccess, onIl.Error?.ToString());
        Assert.Equal(expected, onIl.Value.AsString());
    }
}
