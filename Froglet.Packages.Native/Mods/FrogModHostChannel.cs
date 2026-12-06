using System.Buffers.Binary;
using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Packages.Native.Mods;

/// <summary>
/// The game's side of a native mod's calls into it (the protocol: FrogModRunners.HostSource). It reads the frames
/// the mod writes on its standard error, runs each call on the game's host, in order, one at a time, and writes the
/// replies to the mod's standard input. Text that is not a frame ends the frames: it is the mod's final error, or a
/// runtime's complaint, and <see cref="ServeAsync"/> returns it.
/// <para>
/// A malformed frame (an unknown kind or tag, a size past its bounds, a name that is not UTF-8) is not the
/// generated code's: the channel ends the process and says why in <see cref="Broken"/>. Only functions of modules
/// the mod declared reach the host, as on the VM: the bytecode verifier refused the others before the C was emitted.
/// </para>
/// </summary>
internal sealed class FrogModHostChannel(FletHost game, Stream requests, Stream replies, Action kill)
{
    private const byte FrameStart = 0x1E;
    private const int MaxFrameBytes = 64 << 20;
    private FletNativeError? _pending;

    /// <summary>Why the channel ended the process, when the frames were not the protocol's.</summary>
    public string? Broken { get; private set; }

    /// <summary>How many calls the game ran for the mod.</summary>
    public long Calls { get; private set; }

    /// <summary>How many times the mod sent its queue and waited: one per batch or per call that returns a value.</summary>
    public long RoundTrips { get; private set; }

    public async Task<string> ServeAsync()
    {
        byte[] header = new byte[6];
        while (true)
        {
            int first = await ReadSomeAsync(header.AsMemory(0, 1)).ConfigureAwait(false);
            if (first == 0)
                return "";
            if (header[0] != FrameStart)
                return await RestAsText(header[0]).ConfigureAwait(false);
            if (!await ReadExactlyAsync(header.AsMemory(1, 5)).ConfigureAwait(false))
                return Break("a frame ends early");
            char kind = (char)header[1];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(2));
            if (length > MaxFrameBytes)
                return Break($"a frame of {length} bytes is larger than {MaxFrameBytes}");
            byte[] payload = new byte[length];
            if (!await ReadExactlyAsync(payload).ConfigureAwait(false))
                return Break("a frame ends early");
            string? fault = kind switch
            {
                'V' => Call(payload, wantsReply: false, out _),
                'C' => await ReplyAsync(payload).ConfigureAwait(false),
                'F' when length == 0 => await ReplyToFlushAsync().ConfigureAwait(false),
                _ => $"unknown frame kind 0x{header[1]:X2}"
            };
            if (fault is not null)
                return Break(fault);
        }
    }

    private async Task<string?> ReplyAsync(byte[] payload)
    {
        RoundTrips++;
        if (_pending is { } failed)
        {
            _pending = null;
            await WriteAsync(Error(failed)).ConfigureAwait(false);
            return null;
        }
        if (Call(payload, wantsReply: true, out byte[]? reply) is { } fault)
            return fault;
        await WriteAsync(reply!).ConfigureAwait(false);
        return null;
    }

    private async Task<string?> ReplyToFlushAsync()
    {
        RoundTrips++;
        byte[] reply = _pending is { } failed ? Error(failed) : [(byte)'r', (byte)'n'];
        _pending = null;
        await WriteAsync(reply).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Decodes one call and runs it, unless a queued call before it failed (then it is skipped, as the VM would never
    /// have reached it). A queued call's error waits for the next reply; a waited call's result or error is the reply.
    /// </summary>
    private string? Call(byte[] payload, bool wantsReply, out byte[]? reply)
    {
        reply = null;
        ReadOnlySpan<byte> rest = payload;
        if (rest.Length < 3)
            return "a call frame is too short";
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(rest);
        rest = rest[2..];
        if (rest.Length < nameLength + 1)
            return "a call frame is too short";
        string name;
        try
        {
            name = new UTF8Encoding(false, true).GetString(rest[..nameLength]);
        }
        catch (DecoderFallbackException)
        {
            return "a function name is not UTF-8";
        }
        rest = rest[nameLength..];
        int count = rest[0];
        rest = rest[1..];
        FletValue[] arguments = new FletValue[count];
        for (int index = 0; index < count; index++)
        {
            if (ReadValue(ref rest, out arguments[index]) is { } fault)
                return fault;
        }
        if (!rest.IsEmpty)
            return "a call frame has bytes past its values";
        if (!wantsReply && _pending is not null)
            return null;

        Calls++;
        FletCallResult result = game.InvokeFunction(name, arguments);
        if (!result.IsSuccess)
        {
            if (wantsReply)
                reply = Error(result.Error!);
            else
                _pending = result.Error;
            return null;
        }
        if (!wantsReply)
            return null;
        using MemoryStream written = new();
        written.WriteByte((byte)'r');
        if (!TryWriteValue(written, result.Value))
            reply = Error(new FletNativeError("FLET9001",
                $"'{name}' returned a value of kind {result.Value.Kind}, which a native mod cannot receive."));
        else
            reply = written.ToArray();
        return null;
    }

    private static string? ReadValue(ref ReadOnlySpan<byte> rest, out FletValue value)
    {
        value = FletValue.Null;
        if (rest.IsEmpty)
            return "a value is missing";
        byte tag = rest[0];
        rest = rest[1..];
        switch ((char)tag)
        {
            case 'n':
                return null;
            case 'b' when rest.Length >= 1:
                value = FletValue.FromBoolean(rest[0] != 0);
                rest = rest[1..];
                return null;
            case 'i' when rest.Length >= 8:
                value = FletValue.FromInteger(BinaryPrimitives.ReadInt64LittleEndian(rest));
                rest = rest[8..];
                return null;
            case 'f' when rest.Length >= 8:
                value = FletValue.FromFloat(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(rest)));
                rest = rest[8..];
                return null;
            case 's' when rest.Length >= 4:
            {
                uint units = BinaryPrimitives.ReadUInt32LittleEndian(rest);
                rest = rest[4..];
                if ((ulong)rest.Length < (ulong)units * 2)
                    return "a string is longer than its frame";
                char[] text = new char[units];
                for (int index = 0; index < units; index++)
                    text[index] = (char)BinaryPrimitives.ReadUInt16LittleEndian(rest[(2 * index)..]);
                rest = rest[(int)(units * 2)..];
                value = FletValue.FromString(new string(text));
                return null;
            }
            default:
                return $"unknown value tag 0x{tag:X2} or a value cut short";
        }
    }

    private static bool TryWriteValue(Stream written, FletValue value)
    {
        Span<byte> eight = stackalloc byte[8];
        switch (value.Kind)
        {
            case FletValueKind.Null:
                written.WriteByte((byte)'n');
                return true;
            case FletValueKind.Bool:
                written.WriteByte((byte)'b');
                written.WriteByte(value.AsBoolean() ? (byte)1 : (byte)0);
                return true;
            case FletValueKind.Integer:
                written.WriteByte((byte)'i');
                BinaryPrimitives.WriteInt64LittleEndian(eight, value.AsInteger());
                written.Write(eight);
                return true;
            case FletValueKind.Float:
                written.WriteByte((byte)'f');
                BinaryPrimitives.WriteInt64LittleEndian(eight, BitConverter.DoubleToInt64Bits(value.AsFloat()));
                written.Write(eight);
                return true;
            case FletValueKind.String:
            {
                string text = value.AsString();
                written.WriteByte((byte)'s');
                BinaryPrimitives.WriteUInt32LittleEndian(eight, (uint)text.Length);
                written.Write(eight[..4]);
                foreach (char unit in text)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(eight, unit);
                    written.Write(eight[..2]);
                }
                return true;
            }
            default:
                return false;
        }
    }

    private static byte[] Error(FletNativeError error)
    {
        byte[] code = Encoding.UTF8.GetBytes(error.Code);
        byte[] message = Encoding.UTF8.GetBytes(error.Message.Length > 65536 ? error.Message[..65536] : error.Message);
        byte[] reply = new byte[1 + 4 + code.Length + 4 + message.Length];
        reply[0] = (byte)'e';
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(1), (uint)code.Length);
        code.CopyTo(reply, 5);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(5 + code.Length), (uint)message.Length);
        message.CopyTo(reply, 9 + code.Length);
        return reply;
    }

    private async Task WriteAsync(byte[] reply)
    {
        try
        {
            await replies.WriteAsync(reply).ConfigureAwait(false);
            await replies.FlushAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The mod ended between its request and the reply: nothing waits for it.
        }
    }

    private async Task<int> ReadSomeAsync(Memory<byte> buffer)
    {
        try
        {
            return await requests.ReadAsync(buffer).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private async Task<bool> ReadExactlyAsync(Memory<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            int read = await ReadSomeAsync(buffer).ConfigureAwait(false);
            if (read == 0)
                return false;
            buffer = buffer[read..];
        }
        return true;
    }

    private async Task<string> RestAsText(byte first)
    {
        using MemoryStream text = new();
        text.WriteByte(first);
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await ReadSomeAsync(buffer).ConfigureAwait(false)) > 0)
        {
            if (text.Length < 1 << 20)
                text.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
    }

    private string Break(string why)
    {
        Broken = $"the native mod broke the protocol of its calls into the game: {why}";
        try
        {
            kill();
        }
        catch (InvalidOperationException)
        {
            // It had already ended.
        }
        return "";
    }
}
