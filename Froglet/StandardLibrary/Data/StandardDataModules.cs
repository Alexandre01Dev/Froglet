using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Dom;

namespace Froglet.StandardLibrary.Data;

public sealed class StandardCsvModule() : StandardDataModule("csv");
public sealed class StandardDotEnvModule() : StandardDataModule("dotenv");
public sealed class StandardIniModule() : StandardDataModule("ini");
public sealed class StandardKdlModule() : StandardDataModule("kdl");
public sealed class StandardTomlModule() : StandardDataModule("toml");
public sealed class StandardXmlModule() : StandardDataModule("xml");
public sealed class StandardYamlModule() : StandardDataModule("yaml");

/// <summary>Expose data through the same Json handles, methods and typed decoders as std.json.</summary>
public abstract class StandardDataModule(string format) : IFletModule
{
    public FletModuleInfo Info { get; } = new("std." + format, new Version(1, 0, 0), FletApiVersion.V1);

    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("parse", 1, 1, Parse, false, true,
            new FletNativeFunctionInterface($"Read {format.ToUpperInvariant()} text as a Json value.", "Json",
                [new FletNativeParameterInfo("text", "String")]));
        module.NativeFunction("stringify", 1, 1, Write, false, true,
            new FletNativeFunctionInterface($"Write a compatible Json value as {format.ToUpperInvariant()} text.", "String",
                [new FletNativeParameterInfo("value", "Json")]));
    }

    private FletCallResult Parse(ref FletCallContext context, ReadOnlySpan<FletValue> args)
    {
        try
        {
            var value = DataFormats.Read(format, args[0].AsString());
            return FletCallResult.Success(context.RegisterNativeObject("Json", new StandardJsonModule.JsonElementBox(value)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return FletCallResult.Failure("FLET3309", $"Invalid {format} input. {ex.Message}");
        }
    }

    private FletCallResult Write(ref FletCallContext context, ReadOnlySpan<FletValue> args)
    {
        var value = context.ResolveNativeObject<StandardJsonModule.JsonElementBox>("Json", args[0]).Element;
        try
        {
            return FletCallResult.Success(FletValue.FromString(DataFormats.Write(format, value)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return FletCallResult.Failure("FLET3309", $"Cannot write {format}. {ex.Message}");
        }
    }
}
