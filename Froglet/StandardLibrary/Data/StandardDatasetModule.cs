using System.Globalization;
using System.Text.Json;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Dom;

namespace Froglet.StandardLibrary.Data;

/// <summary>Index a Json array from any standard reader, using the same id rules as interop.dataset.</summary>
public sealed class StandardDatasetModule : IFletModule
{
    public FletModuleInfo Info { get; } = new("std.dataset", new Version(1, 0, 0), FletApiVersion.V1);

    public void Register(FletModuleBuilder module) =>
        module.NativeFunction("index", 1, 1, Index, false, true,
            new FletNativeFunctionInterface("Index rows by their unique String or Int id, as a Json object.", "Json",
                [new FletNativeParameterInfo("rows", "Json")]));

    private static FletCallResult Index(ref FletCallContext context, ReadOnlySpan<FletValue> args)
    {
        JsonElement rows = context.ResolveNativeObject<StandardJsonModule.JsonElementBox>("Json", args[0]).Element;
        try
        {
            JsonElement value = JsonSerializer.SerializeToElement(ById(rows));
            return FletCallResult.Success(context.RegisterNativeObject("Json", new StandardJsonModule.JsonElementBox(value)));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return FletCallResult.Failure("FLET3309", $"Invalid dataset. {ex.Message}");
        }
    }

    internal static Dictionary<string, JsonElement> ById(JsonElement rows)
    {
        if (rows.ValueKind != JsonValueKind.Array)
            throw new FormatException("Expected an array of rows.");
        Dictionary<string, JsonElement> index = new(StringComparer.Ordinal);
        JsonValueKind? kind = null;
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("id", out var id))
                throw new FormatException($"Missing id in row {index.Count + 1}.");
            kind ??= id.ValueKind;
            string key = id.ValueKind switch
            {
                JsonValueKind.String => id.GetString()!,
                JsonValueKind.Number when id.TryGetInt64(out long n) => n.ToString(CultureInfo.InvariantCulture),
                _ => throw new FormatException("Expected String or Int ids.")
            };
            if (kind != id.ValueKind || !index.TryAdd(key, row))
                throw new FormatException($"Duplicate or inconsistent id in row {index.Count + 1}.");
        }
        return index;
    }
}
