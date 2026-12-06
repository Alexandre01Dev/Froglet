using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Fory;
using Froglet.Fory.Schema;
using Froglet.Fory.Xlang;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The decoder is a network entry point, so it is fail-closed: a truncated buffer, a huge declared length, deep
/// nesting, an unknown type id or a bad flag ends in a <see cref="ForyFormatException"/> — never another
/// exception, an unbounded allocation or a hang. A seeded random-input test holds it to that.
/// </summary>
public sealed class ForyDecoderSafetyTests
{
    private const string Program = """
        record Point { x: Float, y: Float, label: String }
        enum Shape { Dot, Circle(Float), Rect(Float, Float), Named(String, Point?) }
        record Scene { name: String, points: List<Point>, shapes: List<Shape>, weights: List<Float>, ids: List<Int>,
            tags: Map<String, Int?>, extra: Any, bytes: List<UInt8>, small: Int8, flag: Bool }
        Set<String> s = Set<String>();
        s.add("a");
        Map<String, Int?> tags = { a: 1, b: null };
        List<UInt8> raw = [1, 2];
        List<UInt8> m1 = fory.encode(Point(x: 1.0, y: 2.0, label: "p"));
        List<UInt8> m2 = fory.encode(Scene(name: "scene", points: [Point(x: 0.0, y: 1.0, label: "")],
            shapes: [Shape.Dot, Shape.Circle(1.0), Shape.Rect(2.0, 3.0), Shape.Named("n", null)],
            weights: [0.5, 1.5], ids: [1, 2, 3], tags: tags, extra: [1, "x", 2.5], bytes: raw,
            small: -3, flag: true));
        List<Any?> mixed = [1, "two", 3.0, [4], { five: 5 }, null, true];
        List<UInt8> m3 = fory.encode(mixed);
        List<UInt8> m4 = fory.encode(s);
        Map<Int, String> numbers = { 1: "one", 2: "two" };
        List<UInt8> m5 = fory.encode(numbers);
        """;

    private sealed class Fixture
    {
        public Fixture()
        {
            FletHost host = ForyTestRunner.CreateHost(TextWriter.Null);
            FletCompilationResult compilation = FletCompilation.Create(Program).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            Module = compilation.Module!;
            Machine = new FletVirtualMachine(Module, host);
            Assert.True(Machine.Execute().IsSuccess);
            Schema = new ForyFletModule().SchemaFor(Module);
            Messages =
            [
                (Bytes("m1"), Key("Point")),
                (Bytes("m2"), Key("Scene")),
                (Bytes("m3"), "List<Any?>"),
                (Bytes("m4"), "Set<String>"),
                (Bytes("m5"), "Map<Int, String>")
            ];
        }

        public BytecodeModule Module { get; }

        public FletVirtualMachine Machine { get; }

        public ForySchema Schema { get; }

        public IFletObjectRuntime Runtime => Machine;

        public (byte[] Bytes, string Type)[] Messages { get; }

        private byte[] Bytes(string global)
        {
            Assert.True(Machine.TryGetGlobal(global, out FletValue value));
            return value.AsList().Select(item => (byte)item.AsInteger()).ToArray();
        }

        public string Key(string record) =>
            Module.Records.Single(definition => definition.Name == record).RuntimeTypeKey + "\u001E" + record;

        public FletValue Decode(byte[] bytes, string type) => Schema.Decode(bytes, type, Runtime);
    }

    private static readonly Lazy<Fixture> Shared = new(() => new Fixture());

    private static Fixture F => Shared.Value;

    private static void AssertFailsClosed(byte[] bytes, string type)
    {
        try
        {
            F.Decode(bytes, type);
        }
        catch (ForyFormatException)
        {
            return;
        }
        // Success is allowed for mutated input that happens to be valid; nothing else is.
    }

    private static ForyFormatException Refused(byte[] bytes, string type) =>
        Assert.Throws<ForyFormatException>(() => F.Decode(bytes, type));

    [Fact]
    public void TheValidMessages_Decode()
    {
        foreach ((byte[] bytes, string type) in F.Messages)
        {
            Assert.Null(Record.Exception(() => F.Decode(bytes, type)));
            Assert.Null(Record.Exception(() => F.Decode(bytes, "Any")));
        }
    }

    [Fact]
    public void EveryTruncation_IsRefused()
    {
        foreach ((byte[] bytes, string type) in F.Messages)
        {
            for (int length = 0; length < bytes.Length; length++)
                Refused(bytes[..length], type);
        }
    }

    [Fact]
    public void TrailingBytes_AreRefused()
    {
        foreach ((byte[] bytes, string type) in F.Messages)
            Refused([.. bytes, 0], type);
    }

    // Lengths that claim far more than the payload holds are refused before anything is allocated for them.
    [Theory]
    [InlineData("01FF16FFFFFFFF0F08")] // LIST of 2^32 - 1 elements
    [InlineData("01FF15FCFFFFFF0F")] // STRING of about 1 GiB
    [InlineData("01FF29FFFFFFFF0F")] // BINARY of 4 GiB
    [InlineData("01FF38FFFFFFFF0F")] // FLOAT64_ARRAY of 4 GiB
    [InlineData("01FF18FFFFFFFF0F")] // MAP of 2^32 - 1 pairs
    [InlineData("01FF1DFEFFFFFF0F")] // NAMED_STRUCT whose namespace claims 2^31 bytes
    [InlineData("01FF2F03000000")] // INT64_ARRAY whose byte count is not a multiple of 8
    public void HugeOrInconsistentLengths_AreRefusedWithoutAllocatingThem(string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Refused(bytes, "Any");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20, "a declared length was allocated");
    }

    // Elements that cost no bytes (NONE, empty structs) still cost budget: a ten-byte message cannot make a
    // million of them.
    [Fact]
    public void ZeroSizeElements_AreBoundedByTheElementBudget()
    {
        byte[] bytes = Convert.FromHexString("01FF16C0843D0824"); // LIST of 1 000 000, same type NONE (36)
        long before = GC.GetAllocatedBytesForCurrentThread();
        ForyFormatException refused = Refused(bytes, "Any");
        Assert.Contains("more elements", refused.Message);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 4 << 20);
    }

    [Fact]
    public void DeepNesting_IsRefused()
    {
        // LIST of one element whose type is written per element (header 0x00), again and again.
        List<byte> bytes = [0x01, 0xFF];
        for (int depth = 0; depth < 5000; depth++)
            bytes.AddRange([0x16, 0x01, 0x00]);
        bytes.AddRange([0x16, 0x00, 0x00]);
        ForyFormatException refused = Refused(bytes.ToArray(), "Any");
        Assert.Contains("nest deeper", refused.Message);
    }

    [Theory]
    [InlineData("01FF00")] // UNKNOWN (0)
    [InlineData("01FF39")] // 57, past the table
    [InlineData("01FFC801")] // 200
    [InlineData("01FF2A")] // ARRAY (42), reserved
    [InlineData("01FF34")] // FLOAT8_ARRAY (52), reserved
    [InlineData("01FF10")] // FLOAT8, not supported
    [InlineData("01FF1C00")] // COMPATIBLE_STRUCT: meta share is refused with a clear message
    [InlineData("01FF1E")] // NAMED_COMPATIBLE_STRUCT
    [InlineData("01FF1F00")] // EXT #0: no extension types here
    [InlineData("01FF1B63")] // STRUCT #99, which nothing registered
    public void UnknownOrUnsupportedTypes_AreRefused(string hex) => Refused(Convert.FromHexString(hex), "Any");

    [Theory]
    [InlineData("00FF0700")] // native-mode header
    [InlineData("06FF0700")] // reserved header bits
    [InlineData("0105")] // unknown reference flag
    [InlineData("01FE00")] // REF_FLAG to a value never written
    [InlineData("01FF160110")] // reserved bits in a collection header
    [InlineData("01FF180140")] // reserved bits in a map chunk header
    [InlineData("01FF18010000")] // a map chunk of zero pairs
    [InlineData("01FF0102")] // a Bool of 2
    [InlineData("01FF1D03")] // a meta string reference to an entry never written
    [InlineData("01FF1D0007")] // meta string encoding 7
    [InlineData("01FF15FF")] // a string header cut off
    [InlineData("01FF2501000000FF")] // DURATION with negative nanoseconds
    public void MalformedStructure_IsRefused(string hex) => Refused(Convert.FromHexString(hex), "Any");

    [Fact]
    public void TypedDecoding_RefusesWhatDoesNotFit()
    {
        Refused(Convert.FromHexString("01FF07AC02"), "Int8"); // 150 into an Int8
        Refused(Convert.FromHexString("01FF0EFFFFFFFFFFFFFFFFFF"), "UInt64"); // above what Froglet holds
        Refused(Convert.FromHexString("01FD"), "Int"); // null into a non-nullable root
        Refused(Convert.FromHexString("01FF1501"), F.Key("Point")); // a String is not a Point
    }

    /// <summary>
    /// Seeded random input: mutations of the valid messages (byte flips, insertions, deletions, truncations,
    /// spliced lengths) and plain random bytes, decoded as their own type and as Any. Every outcome is a value or
    /// a <see cref="ForyFormatException"/>.
    /// </summary>
    [Fact]
    public void RandomInput_NeverEscapesAsAnotherException()
    {
        Random random = new(20261121);
        (byte[] Bytes, string Type)[] messages = F.Messages;
        int decoded = 0;
        for (int iteration = 0; iteration < 20000; iteration++)
        {
            (byte[] original, string type) = messages[random.Next(messages.Length)];
            byte[] input = iteration % 10 == 9 ? RandomBytes(random) : Mutate(original, random);
            foreach (string target in new[] { type, "Any" })
            {
                try
                {
                    F.Decode(input, target);
                    decoded++;
                }
                catch (ForyFormatException)
                {
                }
                catch (Exception exception)
                {
                    Assert.Fail($"Input {Convert.ToHexString(input)} as {ForyTypeText.Display(target)} threw " +
                        $"{exception.GetType().Name}: {exception.Message}");
                }
            }
        }
        Assert.True(decoded > 0, "no mutation decoded at all; the fuzzer exercises nothing past the header");
    }

    private static byte[] RandomBytes(Random random)
    {
        byte[] bytes = new byte[random.Next(1, 64)];
        random.NextBytes(bytes);
        bytes[0] = (byte)(random.Next(4) == 0 ? random.Next(256) : 1);
        return bytes;
    }

    private static byte[] Mutate(byte[] original, Random random)
    {
        List<byte> bytes = [.. original];
        int edits = random.Next(1, 4);
        for (int edit = 0; edit < edits && bytes.Count > 1; edit++)
        {
            int at = random.Next(1, bytes.Count);
            switch (random.Next(6))
            {
            case 0:
                bytes[at] = (byte)random.Next(256);
                break;
            case 1:
                bytes[at] ^= (byte)(1 << random.Next(8));
                break;
            case 2:
                bytes.Insert(at, (byte)random.Next(256));
                break;
            case 3:
                bytes.RemoveAt(at);
                break;
            case 4:
                bytes.RemoveRange(at, bytes.Count - at);
                break;
            default:
                // A large varint where a length or a count was.
                bytes.InsertRange(at, [0xFF, 0xFF, 0xFF, 0x7F]);
                break;
            }
        }
        return bytes.ToArray();
    }
}
