using System.Buffers;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Fory.Schema;
using Froglet.Fory.Xlang;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Fory;

/// <summary>
/// The <c>fory</c> native module: Apache Fory XLang encoding of Froglet values.
/// </summary>
/// <remarks>
/// <para>
/// <c>fory.encode(value)</c> and <c>fory.decode&lt;T&gt;(bytes)</c> take their type from the compiler: both are
/// natives with a reified type parameter, so the call passes the static type's runtime name and the module
/// follows the plan <see cref="ForySchema"/> built for it from the program's record and enum definitions. Bytes
/// are a <c>List&lt;UInt8&gt;</c>.
/// </para>
/// <para>
/// One instance serves one host. Plans and wire names are kept per compiled program, so two programs on one
/// host never see each other's registrations.
/// </para>
/// </remarks>
public sealed class ForyFletModule : IFletModule
{
    public const string ModuleName = "std.fory";

    /// <summary>A value that has no XLang form, or a registration that is refused.</summary>
    public const string EncodeFailed = "FLET3301";

    /// <summary>Bytes that are not a valid message of the requested type (returned as Err, never thrown).</summary>
    public const string DecodeFailed = "FLET3302";

    private const string BytesType = "List<UInt8>";

    private readonly ConditionalWeakTable<BytecodeModule, ForySchema> _schemas = new();

    public FletModuleInfo Info { get; } = new(ModuleName, new Version(0, 1, 0), FletApiVersion.V1, "fory.fleti");

    /// <summary>The header style new programs start with; <c>fory.headerStyle</c> changes it per program.</summary>
    public ForyHeaderStyle DefaultHeaderStyle { get; init; } = ForyHeaderStyle.Specification;

    public void Register(FletModuleBuilder module)
    {
        string[] t = ["T"];
        module.NativeFunction("encode", 2, 2, Encode, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Encodes value in the Apache Fory XLang binary format, following its static type T.",
                BytesType,
                [new FletNativeParameterInfo("value", "T", Description: "The value to encode.")],
                typeParameters: t));
        module.NativeFunction("decode", 2, 2, Decode, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Decodes an Apache Fory XLang message into a T; malformed or mismatched bytes give Err.",
                "Result<T, Error>",
                [new FletNativeParameterInfo("bytes", BytesType, Description: "A whole XLang message.")],
                typeParameters: t));
        module.NativeFunction("schemaHash", 1, 1, SchemaHash, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "The 64-bit hash of T's wire schema, to compare at a connection handshake.",
                "Int",
                [],
                typeParameters: t));
        module.NativeFunction("register", 3, 3, RegisterName, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Names the record or enum T on the wire, as the peer registers it (namespace may be empty).",
                "Void",
                [
                    new FletNativeParameterInfo("namespace", "String", Description: "The peer's namespace."),
                    new FletNativeParameterInfo("name", "String", Description: "The peer's type name.")
                ],
                typeParameters: t));
        module.NativeFunction("registerId", 2, 2, RegisterId, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Identifies the record or enum T on the wire by a numeric user type id instead of a name.",
                "Void",
                [new FletNativeParameterInfo("id", "Int", Description: "The peer's user type id, 0 to 4294967294.")],
                typeParameters: t));
        module.NativeFunction("headerStyle", 1, 1, SetHeaderStyle, realTimeSafe: false, mayAllocate: false,
            functionInterface: new FletNativeFunctionInterface(
                "Chooses the header byte written: \"spec\" (0x01, the default) or \"guide\" (0x02). Both are read.",
                "Void",
                [new FletNativeParameterInfo("style", "String", Description: "\"spec\" or \"guide\".")]));
    }

    /// <summary>The plans of the program a call comes from.</summary>
    internal ForySchema SchemaFor(BytecodeModule module) =>
        _schemas.GetValue(module, created => new ForySchema(created) { HeaderStyle = DefaultHeaderStyle });

    private ForySchema? SchemaOf(in FletCallContext context) =>
        context.Runtime is { } runtime ? SchemaFor(runtime.Module) : null;

    private static FletCallResult NoProgram() => FletCallResult.Failure(EncodeFailed,
        "fory needs the running program's definitions; this host called it outside a Froglet runtime.");

    private FletCallResult Encode(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        ForyWriter writer = new();
        try
        {
            schema.Encode(writer, arguments[0].AsString(), arguments[1]);
        }
        catch (Exception exception) when (exception is ForyEncodeException or InvalidOperationException
            or OverflowException)
        {
            return FletCallResult.Failure(EncodeFailed, $"fory.encode: {exception.Message}");
        }
        return FletCallResult.Success(ToByteList(context.Runtime!, writer.WrittenSpan));
    }

    private FletCallResult Decode(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        if (arguments[1].Kind != FletValueKind.List)
            return Err(context, "fory.decode expects a List<UInt8>.");
        FletList list = arguments[1].AsList();
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, list.Count));
        try
        {
            try
            {
                ForyBytes.CopyToBytes(list, rented.AsSpan(0, list.Count));
            }
            catch (ForyEncodeException exception)
            {
                return Err(context, $"fory.decode: {exception.Message}");
            }
            FletValue value = schema.Decode(rented.AsSpan(0, list.Count), arguments[0].AsString(), context.Runtime);
            return FletCallResult.Success(Ok(value));
        }
        catch (ForyFormatException exception)
        {
            return Err(context, exception.Message);
        }
        catch (ForyEncodeException exception)
        {
            return FletCallResult.Failure(EncodeFailed, $"fory.decode: {exception.Message}");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Fail closed: decoding is a network entry point, so nothing a payload provokes escapes as a crash.
            // The decoder's own tests hold it to ForyFormatException; this is the net under them.
            return Err(context, $"Fory XLang data could not be decoded: {exception.Message}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private FletCallResult SchemaHash(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        try
        {
            return FletCallResult.Success(FletValue.FromInteger(schema.SchemaHash(arguments[0].AsString())));
        }
        catch (ForyEncodeException exception)
        {
            return FletCallResult.Failure(EncodeFailed, $"fory.schemaHash: {exception.Message}");
        }
    }

    private FletCallResult RegisterName(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        try
        {
            schema.RegisterName(arguments[0].AsString(), arguments[1].AsString(), arguments[2].AsString());
            return FletCallResult.Success(FletValue.Null);
        }
        catch (ForyEncodeException exception)
        {
            return FletCallResult.Failure(EncodeFailed, $"fory.register: {exception.Message}");
        }
    }

    private FletCallResult RegisterId(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        try
        {
            schema.RegisterId(arguments[0].AsString(), arguments[1].AsInteger());
            return FletCallResult.Success(FletValue.Null);
        }
        catch (ForyEncodeException exception)
        {
            return FletCallResult.Failure(EncodeFailed, $"fory.registerId: {exception.Message}");
        }
    }

    private FletCallResult SetHeaderStyle(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (SchemaOf(context) is not { } schema)
            return NoProgram();
        switch (arguments[0].AsString())
        {
        case "spec":
            schema.HeaderStyle = ForyHeaderStyle.Specification;
            return FletCallResult.Success(FletValue.Null);
        case "guide":
            schema.HeaderStyle = ForyHeaderStyle.ImplementationGuide;
            return FletCallResult.Success(FletValue.Null);
        default:
            return FletCallResult.Failure(EncodeFailed,
                $"fory.headerStyle expects \"spec\" or \"guide\", not \"{arguments[0].AsString()}\".");
        }
    }

    internal static FletValue ToByteList(IFletObjectRuntime runtime, ReadOnlySpan<byte> bytes)
    {
        long[] items = new long[bytes.Length];
        for (int index = 0; index < items.Length; index++)
            items[index] = bytes[index];
        return runtime.AdoptIntegerList(items);
    }

    internal static FletValue Ok(FletValue value) =>
        FletValue.FromEnumOwning(FletTypeFacts.Result, "Ok", [value]);

    internal static FletCallResult Err(in FletCallContext context, string message) =>
        FletCallResult.Success(ErrValue(context, DecodeFailed, message));

    internal static FletValue ErrValue(in FletCallContext context, string code, string message) =>
        FletValue.FromEnumOwning(FletTypeFacts.Result, "Err",
            [FletValue.FromError(new FletRuntimeError(code, message, context.FilePath, context.Span, new TextPosition(0, 0)))]);
}
