using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Fory.Codecs;

/// <summary>
/// The <c>codec</c> native module: <c>codec.toBytes(name, value)</c>, <c>codec.fromBytes&lt;T&gt;(name, bytes)</c>
/// and <c>codec.contentType(name)</c> over the codecs a host knows (<see cref="FletCodecs"/>), by the names user code
/// writes — <c>"Json"</c>, <c>"Binary"</c>, <c>"Raw"</c>. The networking DSL lowers <c>codec: Binary</c> to the
/// same <see cref="IFletCodec"/> these functions call. The names differ from <c>fory.encode</c> and
/// <c>fory.decode</c> so that a source can include both modules.
/// </summary>
public sealed class CodecFletModule : IFletModule
{
    /// <summary>An unknown codec name.</summary>
    public const string UnknownCodec = "FLET3303";

    private const string BytesType = "List<UInt8>";

    public CodecFletModule(ForyFletModule? fory = null)
    {
        Codecs = new FletCodecs(fory ?? new ForyFletModule());
    }

    public FletCodecs Codecs { get; }

    public FletModuleInfo Info { get; } = new("std.codec", new Version(0, 1, 0), FletApiVersion.V1, "codec.fleti");

    public void Register(FletModuleBuilder module)
    {
        string[] t = ["T"];
        module.NativeFunction("toBytes", 3, 3, Encode, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Encodes value with the named codec (\"Json\", \"Binary\" or \"Raw\"), following its static type T.",
                BytesType,
                [
                    new FletNativeParameterInfo("codec", "String", Description: "\"Json\", \"Binary\" or \"Raw\"."),
                    new FletNativeParameterInfo("value", "T", Description: "The value to encode.")
                ],
                typeParameters: t));
        module.NativeFunction("fromBytes", 3, 3, Decode, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Decodes bytes into a T with the named codec; malformed or mismatched bytes give Err.",
                "Result<T, Error>",
                [
                    new FletNativeParameterInfo("codec", "String", Description: "\"Json\", \"Binary\" or \"Raw\"."),
                    new FletNativeParameterInfo("bytes", BytesType, Description: "One whole message.")
                ],
                typeParameters: t));
        module.NativeFunction("contentType", 1, 1, ContentType, realTimeSafe: false, mayAllocate: false,
            functionInterface: new FletNativeFunctionInterface(
                "The media type a transport announces for the named codec, such as application/json.",
                "String",
                [new FletNativeParameterInfo("codec", "String", Description: "\"Json\", \"Binary\" or \"Raw\".")]));
    }

    private bool TryGet(string name, out IFletCodec codec, out FletCallResult failure)
    {
        failure = default;
        if (Codecs.TryGet(name, out codec))
            return true;
        failure = FletCallResult.Failure(UnknownCodec,
            $"Unknown codec \"{name}\"; the codecs are {string.Join(", ", Codecs.Names.Select(known => $"\"{known}\""))}.");
        return false;
    }

    private FletCallResult Encode(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGet(arguments[1].AsString(), out IFletCodec codec, out FletCallResult failure))
            return failure;
        try
        {
            byte[] bytes = codec.Encode(context, arguments[0].AsString(), arguments[2]);
            return FletCallResult.Success(ForyFletModule.ToByteList(CodecSupport.RuntimeOf(context), bytes));
        }
        catch (FletCodecException exception)
        {
            return FletCallResult.Failure(exception.Code, exception.Message);
        }
    }

    private FletCallResult Decode(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGet(arguments[1].AsString(), out IFletCodec codec, out FletCallResult failure))
            return failure;
        if (arguments[2].Kind != FletValueKind.List)
            return ForyFletModule.Err(context, "codec.fromBytes expects a List<UInt8>.");
        FletList list = arguments[2].AsList();
        byte[] bytes = new byte[list.Count];
        try
        {
            Schema.ForyBytes.CopyToBytes(list, bytes);
        }
        catch (Schema.ForyEncodeException exception)
        {
            return ForyFletModule.Err(context, $"codec.fromBytes: {exception.Message}");
        }
        try
        {
            return FletCallResult.Success(ForyFletModule.Ok(codec.Decode(context, arguments[0].AsString(), bytes)));
        }
        catch (FletCodecException exception) when (exception.IsDecodeError)
        {
            return FletCallResult.Success(ForyFletModule.ErrValue(context, exception.Code, exception.Message));
        }
        catch (FletCodecException exception)
        {
            return FletCallResult.Failure(exception.Code, exception.Message);
        }
    }

    private FletCallResult ContentType(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        TryGet(arguments[0].AsString(), out IFletCodec codec, out FletCallResult failure)
            ? FletCallResult.Success(FletValue.FromString(codec.ContentType))
            : failure;
}
