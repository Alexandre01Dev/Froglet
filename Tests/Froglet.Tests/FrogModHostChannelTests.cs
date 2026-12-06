using System.Buffers.Binary;
using System.Text;
using Froglet.Hosting;
using Froglet.Packages.Native.Mods;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The game's side of a native mod's calls, fed bytes directly: what the generated C sends, and what a mod that
/// does not play by the protocol could send instead. The mod is untrusted, so every malformed frame must end it.
/// </summary>
public sealed class FrogModHostChannelTests
{
    private const string Prefix = "the native mod broke the protocol of its calls into the game: ";

    [Fact]
    public async Task QueuedCallsRunInOrderAndAWaitedCallGetsItsResult()
    {
        Served served = await Serve(
            Frame('V', Call("game.world.say", S("one"))),
            Frame('V', Call("game.world.say", S("two"))),
            Frame('F', []),
            Frame('C', Call("game.world.spawn", S("tree"), I(3))),
            Encoding.UTF8.GetBytes("FLET1234: the end\n"));

        Assert.Null(served.Channel.Broken);
        Assert.Equal("FLET1234: the end\n", served.Rest);
        Assert.Equal((3L, 2L), (served.Channel.Calls, served.Channel.RoundTrips));
        Assert.Equal("one\ntwo\nspawned tree at 3\n", served.Log);
        Assert.Equal([.. "rn"u8, .. "ri"u8, 1, 0, 0, 0, 0, 0, 0, 0], served.Replies);
        Assert.Equal(0, served.Kills);
    }

    [Fact]
    public async Task EveryValueKindCrossesBothWays()
    {
        Served served = await Serve(
            Frame('V', Call("game.world.keep", N())),
            Frame('V', Call("game.world.keep", B(false))),
            Frame('V', Call("game.world.keep", I(-1))),
            Frame('V', Call("game.world.keep", F(0.5))),
            Frame('V', Call("game.world.keep", S("é\U0001F438"))),
            Frame('C', Call("game.world.scale", F(2.5), B(true))));

        Assert.Null(served.Channel.Broken);
        Assert.Equal("kept Null\nkept Bool\nkept Integer\nkept Float\nkept String\nscaled to 3.75\n", served.Log);
        string expected = "é\U0001F438 3.75";
        Assert.Equal([(byte)'r', .. S(expected)], served.Replies);
    }

    [Fact]
    public async Task AQueuedErrorSkipsTheLaterQueuedCallsAndComesWithTheNextReply()
    {
        Served served = await Serve(
            Frame('V', Call("game.world.fail", S("no"))),
            Frame('V', Call("game.world.say", S("never"))),
            Frame('C', Call("game.world.spawn", S("tree"), I(1))),
            Frame('V', Call("game.world.say", S("after"))),
            Frame('F', []));

        Assert.Null(served.Channel.Broken);
        Assert.Equal("after\n", served.Log);
        Assert.Equal((2L, 2L), (served.Channel.Calls, served.Channel.RoundTrips));
        Assert.Equal([.. ErrorReply("GAME042", "the game refused: no"), .. "rn"u8], served.Replies);
    }

    [Fact]
    public async Task AWaitedCallsErrorIsItsReply()
    {
        Served served = await Serve(
            Frame('C', Call("game.world.fail", S("now"))),
            Frame('C', Call("game.world.nothing")),
            Frame('C', Call("game.world.say")));

        Assert.Null(served.Channel.Broken);
        Assert.Equal(
            [
                .. ErrorReply("GAME042", "the game refused: now"),
                .. ErrorReply("FLET9001", "'game.world.nothing' is not a function of this host."),
                .. ErrorReply("FLET9001", "'game.world.say' takes 1 to 1 argument(s), not 0.")
            ],
            served.Replies);
    }

    [Fact]
    public async Task AnErrorMessageIsCutAt65536Characters()
    {
        Served served = await Serve(Frame('C', Call("game.world.fail", S(new string('x', 70_000)))));
        string message = ("the game refused: " + new string('x', 70_000))[..65536];
        Assert.Equal(ErrorReply("GAME042", message), served.Replies);
    }

    public static TheoryData<string, byte[]> MalformedStreams() => new()
    {
        { "a frame ends early", [0x1E, (byte)'V', 1, 0] },
        { "a frame ends early", [.. Header('V', 10), 1, 2, 3] },
        { "a frame ends early", Header('V', 64 << 20) },
        { $"a frame of {(64 << 20) + 1} bytes is larger than {64 << 20}", Header('V', (64 << 20) + 1) },
        { $"a frame of {uint.MaxValue} bytes is larger than {64 << 20}", Header('V', uint.MaxValue) },
        { "unknown frame kind 0x58", Frame('X', []) },
        { "unknown frame kind 0x46", Frame('F', [0]) },
        { "a call frame is too short", Frame('V', [0, 0]) },
        { "a call frame is too short", Frame('C', [5, 0, (byte)'a', (byte)'b', (byte)'c', (byte)'d', (byte)'e']) },
        { "a function name is not UTF-8", Frame('V', [1, 0, 0xFF, 0]) },
        { "a value is missing", Frame('V', [1, 0, (byte)'a', 1]) },
        { "unknown value tag 0x78 or a value cut short", Frame('V', [1, 0, (byte)'a', 1, (byte)'x']) },
        { "unknown value tag 0x62 or a value cut short", Frame('V', [1, 0, (byte)'a', 1, (byte)'b']) },
        { "unknown value tag 0x69 or a value cut short", Frame('V', [1, 0, (byte)'a', 1, (byte)'i', 1, 2, 3, 4, 5, 6, 7]) },
        { "unknown value tag 0x66 or a value cut short", Frame('V', [1, 0, (byte)'a', 1, (byte)'f', 1, 2, 3, 4, 5, 6, 7]) },
        { "unknown value tag 0x73 or a value cut short", Frame('V', [1, 0, (byte)'a', 1, (byte)'s', 1, 0, 0]) },
        { "a string is longer than its frame", Frame('V', [1, 0, (byte)'a', 1, (byte)'s', 3, 0, 0, 0, 1, 0, 2, 0, 3]) },
        { "a string is longer than its frame", Frame('V', [1, 0, (byte)'a', 1, (byte)'s', 0xFF, 0xFF, 0xFF, 0xFF, 1, 0]) },
        { "a call frame has bytes past its values", Frame('V', [1, 0, (byte)'a', 1, (byte)'n', 0]) },
        { "a call frame has bytes past its values", Frame('C', [1, 0, (byte)'a', 0, (byte)'n']) }
    };

    [Theory]
    [MemberData(nameof(MalformedStreams))]
    public async Task AMalformedFrameEndsTheModAndSaysWhy(string why, byte[] stream)
    {
        // A call follows each malformed frame, and must not run; a frame cut short is the stream's end.
        byte[] after = why == "a frame ends early" ? [] : Frame('V', Call("game.world.say", S("after")));
        Served served = await Serve([.. stream, .. after]);
        Assert.Equal(Prefix + why, served.Channel.Broken);
        Assert.Equal(1, served.Kills);
        Assert.Equal("", served.Rest);
        Assert.Equal("", served.Log);
        Assert.Equal(0L, served.Channel.Calls);
    }

    [Fact]
    public async Task AFrameOfExactlyTheLargestSizeIsRead()
    {
        // 64 MiB of a string's units: read whole, then refused only for what it says.
        byte[] payload = new byte[64 << 20];
        payload[0] = 1;
        payload[2] = (byte)'a';
        payload[3] = 1;
        payload[4] = (byte)'s';
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(5), (uint)((payload.Length - 9) / 2));
        Served served = await Serve(Frame('V', payload));
        Assert.Equal(Prefix + "a call frame has bytes past its values", served.Channel.Broken);
    }

    [Fact]
    public async Task AModThatEndedBeforeTheKillIsLeftAlone()
    {
        FrogModHostChannel channel = new(FrogModTests.GameHost(TextWriter.Null), new MemoryStream(Frame('Q', [])), new MemoryStream(),
            () => throw new InvalidOperationException("already ended"));
        Assert.Equal("", await channel.ServeAsync());
        Assert.Equal(Prefix + "unknown frame kind 0x51", channel.Broken);
    }

    [Fact]
    public async Task PipesThatFailAreTheModsEnd()
    {
        FrogModHostChannel reading = new(FrogModTests.GameHost(TextWriter.Null), new FailingStream(), new MemoryStream(), () => { });
        Assert.Equal("", await reading.ServeAsync());
        Assert.Null(reading.Broken);

        StringWriter log = new();
        FrogModHostChannel writing = new(FrogModTests.GameHost(log),
            new MemoryStream([.. Frame('C', Call("game.world.say", S("x"))), .. Frame('F', [])]), new FailingStream(), () => { });
        Assert.Equal("", await writing.ServeAsync());
        Assert.Null(writing.Broken);
        Assert.Equal(2L, writing.RoundTrips);
    }

    [Fact]
    public async Task TheTextAfterTheFramesIsKeptUpToAboutAMebibyte()
    {
        Served served = await Serve([.. Frame('F', []), .. Encoding.ASCII.GetBytes(new string('t', 3 << 20))]);
        Assert.InRange(served.Rest.Length, 1 << 20, (1 << 20) + 4096);
        Assert.Equal("", (await Serve()).Rest);
    }

    [Fact]
    public async Task AWaitedCallGetsEveryKindOfValueBackAndAnObjectIsRefused()
    {
        FletHost echo = new FletHostBuilder().AddModule(new EchoModule()).Build();
        MemoryStream replies = new();
        byte[] stream =
        [
            .. Frame('C', Call("game.echo.same", N())),
            .. Frame('C', Call("game.echo.same", B(true))),
            .. Frame('C', Call("game.echo.same", B(false))),
            .. Frame('C', Call("game.echo.same", I(long.MinValue))),
            .. Frame('C', Call("game.echo.same", F(-1.25))),
            // An empty string, the last value of its frame: its four bytes of length and nothing after.
            .. Frame('C', Call("game.echo.same", S(""))),
            .. Frame('C', Call("game.echo.object"))
        ];
        FrogModHostChannel channel = new(echo, new MemoryStream(stream), replies, () => { });
        Assert.Equal("", await channel.ServeAsync());
        Assert.Null(channel.Broken);
        Assert.Equal(
            [
                .. "rn"u8, .. "rb"u8, 1, .. "rb"u8, 0, (byte)'r', .. I(long.MinValue), (byte)'r', .. F(-1.25),
                (byte)'r', .. S(""),
                .. ErrorReply("FLET9001", "'game.echo.object' returned a value of kind NativeObject, which a native mod cannot receive.")
            ],
            replies.ToArray());
        Assert.Equal((7L, 7L), (channel.Calls, channel.RoundTrips));
    }

    [Fact]
    public async Task ACallFrameOfThreeBytesNamesNothingAndPassesNothing()
    {
        // The shortest call: a name of length zero and no value. It is a call, which the game refuses by name.
        FletHost host = FrogModTests.GameHost(TextWriter.Null);
        string refusal = host.InvokeFunction("", []).Error!.Message;
        Served served = await Serve(Frame('C', [0, 0, 0]));
        Assert.Null(served.Channel.Broken);
        Assert.Equal(ErrorReply("FLET9001", refusal), served.Replies);
    }

    [Fact]
    public async Task TheTextAfterTheFramesStopsAtOneMebibyteExactly()
    {
        // 3075 bytes a read: the first byte and 341 reads make 1 MiB exactly, and nothing more is kept.
        byte[] text = Encoding.ASCII.GetBytes(new string('t', (1 << 20) + 10_000));
        FrogModHostChannel channel = new(FrogModTests.GameHost(TextWriter.Null), new ChunkedStream(text, 3075),
            new MemoryStream(), () => { });
        Assert.Equal(1 << 20, (await channel.ServeAsync()).Length);
    }

    [Fact]
    public async Task EachReplyIsFlushedAsItIsWritten()
    {
        // The mod waits on its stdin for each reply: a reply left in a buffer would hang it.
        FletHost echo = new FletHostBuilder().AddModule(new EchoModule()).Build();
        FlushRecordingStream replies = new();
        byte[] stream = [.. Frame('C', Call("game.echo.same", B(true))), .. Frame('F', []), .. Frame('C', Call("game.echo.same", N()))];
        FrogModHostChannel channel = new(echo, new MemoryStream(stream), replies, () => { });
        Assert.Equal("", await channel.ServeAsync());
        Assert.Null(channel.Broken);
        Assert.Equal(replies.Length, replies.FlushedLengths[^1]);
        Assert.Equal(3, replies.FlushedLengths.Count);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    /// <summary>A stream that notes how much had been written at each flush.</summary>
    private sealed class FlushRecordingStream : MemoryStream
    {
        public List<long> FlushedLengths { get; } = [];

        public override void Flush() => FlushedLengths.Add(Length);

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            FlushedLengths.Add(Length);
            return Task.CompletedTask;
        }
    }

    /// <summary>A game whose functions return what they are given, or an object a native mod cannot receive.</summary>
    private sealed class EchoModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("game.echo", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("same", 1, 1, Same, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Returns its argument.", "Any", [new FletNativeParameterInfo("value", "Any")]));
            module.NativeFunction("object", 0, 0, Object, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Returns an object.", "Any", []));
        }

        private static FletCallResult Same(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(arguments[0]);

        private static FletCallResult Object(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("Thing", 1));
    }

    /// <summary>A stream that gives at most <paramref name="chunk"/> bytes a read.</summary>
    private sealed class ChunkedStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);
    }

    private sealed record Served(FrogModHostChannel Channel, string Rest, byte[] Replies, string Log, int Kills);

    private static async Task<Served> Serve(params byte[][] parts)
    {
        StringWriter log = new();
        MemoryStream replies = new();
        int kills = 0;
        FrogModHostChannel channel = new(FrogModTests.GameHost(log), new MemoryStream(parts.SelectMany(part => part).ToArray()),
            replies, () => kills++);
        string rest = await channel.ServeAsync();
        return new Served(channel, rest, replies.ToArray(), log.ToString().ReplaceLineEndings("\n"), kills);
    }

    private static byte[] Header(char kind, uint length)
    {
        byte[] header = [0x1E, (byte)kind, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(2), length);
        return header;
    }

    private static byte[] Header(char kind, int length) => Header(kind, (uint)length);

    private static byte[] Frame(char kind, byte[] payload) => [.. Header(kind, payload.Length), .. payload];

    private static byte[] Call(string name, params byte[][] values)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        return [(byte)utf8.Length, (byte)(utf8.Length >> 8), .. utf8, (byte)values.Length, .. values.SelectMany(value => value)];
    }

    private static byte[] N() => [(byte)'n'];

    private static byte[] B(bool value) => [(byte)'b', value ? (byte)1 : (byte)0];

    private static byte[] I(long value)
    {
        byte[] bytes = new byte[9];
        bytes[0] = (byte)'i';
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(1), value);
        return bytes;
    }

    private static byte[] F(double value)
    {
        byte[] bytes = I(BitConverter.DoubleToInt64Bits(value));
        bytes[0] = (byte)'f';
        return bytes;
    }

    private static byte[] S(string text)
    {
        byte[] bytes = new byte[5 + 2 * text.Length];
        bytes[0] = (byte)'s';
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), (uint)text.Length);
        for (int index = 0; index < text.Length; index++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(5 + 2 * index), text[index]);
        return bytes;
    }

    private static byte[] ErrorReply(string code, string message)
    {
        byte[] codeBytes = Encoding.UTF8.GetBytes(code);
        byte[] messageBytes = Encoding.UTF8.GetBytes(message);
        byte[] reply = new byte[9 + codeBytes.Length + messageBytes.Length];
        reply[0] = (byte)'e';
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(1), (uint)codeBytes.Length);
        codeBytes.CopyTo(reply, 5);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(5 + codeBytes.Length), (uint)messageBytes.Length);
        messageBytes.CopyTo(reply, 9 + codeBytes.Length);
        return reply;
    }

    /// <summary>A pipe whose other end is gone.</summary>
    private sealed class FailingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new IOException("broken pipe");
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("broken pipe");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("broken pipe");
    }
}
