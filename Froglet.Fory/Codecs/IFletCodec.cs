using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Fory.Codecs;

/// <summary>
/// How values travel: the one small interface the networking layer puts between a typed Froglet value and the
/// bytes on a connection. User code only names a codec — <c>codec: Json</c>, <c>codec: Binary</c>,
/// <c>codec: Raw</c> — and a server, a client or an actor mailbox picks the implementation by that name
/// (<see cref="FletCodecs.TryGet"/>).
/// </summary>
/// <remarks>
/// Both directions are typed by a runtime type name, the text the compiler passes to a reified native
/// (<c>codec.fromBytes&lt;Point&gt;(…)</c>) and writes into its type checks; a host that dispatches a request to a
/// handler takes it from the handler's parameter contract. The call context supplies the running program, whose
/// record and enum definitions the decoded values are built with.
/// </remarks>
public interface IFletCodec
{
    /// <summary>The name user code writes: <c>Json</c>, <c>Binary</c> or <c>Raw</c>.</summary>
    string Name { get; }

    /// <summary>The media type a transport announces, such as <c>application/json</c>.</summary>
    string ContentType { get; }

    /// <summary>Encodes <paramref name="value"/> as its static type. Throws <see cref="FletCodecException"/>.</summary>
    byte[] Encode(in FletCallContext context, string runtimeType, FletValue value);

    /// <summary>
    /// Decodes a whole message into <paramref name="runtimeType"/>. Malformed or mismatched input throws
    /// <see cref="FletCodecException"/> with <see cref="FletCodecException.IsDecodeError"/> set; nothing a payload
    /// contains provokes any other exception, an unbounded allocation or a hang.
    /// </summary>
    FletValue Decode(in FletCallContext context, string runtimeType, ReadOnlySpan<byte> bytes);
}

/// <summary>A value a codec cannot encode, or bytes it cannot decode.</summary>
public sealed class FletCodecException(string code, string message, bool isDecodeError) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>The input was at fault (a decode error, reported as Err); otherwise the program was.</summary>
    public bool IsDecodeError { get; } = isDecodeError;
}

/// <summary>The codecs, by the name user code gives them.</summary>
public sealed class FletCodecs
{
    private readonly Dictionary<string, IFletCodec> _codecs = new(StringComparer.Ordinal);

    /// <summary>Json (the HTTP module's JSON form), Binary (Apache Fory XLang over <paramref name="fory"/>) and Raw.</summary>
    public FletCodecs(ForyFletModule fory)
    {
        Add(new JsonCodec(fory));
        Add(new BinaryCodec(fory));
        Add(new RawCodec());
    }

    public void Add(IFletCodec codec) => _codecs[codec.Name] = codec;

    public bool TryGet(string name, out IFletCodec codec) => _codecs.TryGetValue(name, out codec!);

    public IReadOnlyCollection<string> Names => _codecs.Keys;
}
