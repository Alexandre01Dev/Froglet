using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Fory;
using Froglet.Fory.Codecs;
using Froglet.Fory.Schema;
using Froglet.Fory.Xlang;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Froglet.Text;

namespace FrogletBenchmarks.Serialization;

/// <summary>
/// Size and speed of the Binary codec (Apache Fory XLang) against the Json codec, for one record, a list of
/// records and a list of floats. Values are built by a Froglet program on the VM; the codecs run on them in
/// this process, so the numbers are the codecs' own cost, not a tier's.
/// </summary>
/// <remarks>
/// Bytes allocated per operation are exact; times are medians of repeated batches after a warm-up long enough
/// for tiered compilation, and are quoted to two significant figures, which is what this machine supports.
/// </remarks>
internal static class SerializationBenchmark
{
    private const string Program = """
        record Vec2 { x: Float, y: Float }
        record Player { id: Int, name: String, position: Vec2, health: Int16, alive: Bool, score: Float }
        Player one = Player(id: 42, name: "Kat the treefrog", position: Vec2(x: 12.5, y: -3.25), health: 100,
            alive: true, score: 1234.5);
        List<Player> many = [];
        for (i in 0..1000) {
            many.add(Player(id: i, name: "player${i}", position: Vec2(x: Float(i) * 0.5, y: -Float(i)),
                health: 100, alive: i % 2 == 0, score: Float(i) * 1.25));
        }
        List<Float> floats = [];
        for (i in 0..100000) {
            floats.add(Float(i) * 0.001 - 50.0);
        }
        """;

    private sealed record Case(string Name, string Type, FletValue Value, int Repeat);

    private sealed record Row(string Case, string Codec, int Bytes, double EncodeNs, long EncodeAllocated,
        double DecodeNs, long DecodeAllocated);

    public static int Run(string[] args)
    {
        string? report = null;
        for (int index = 1; index < args.Length; index++)
        {
            if (args[index] == "--report" && index + 1 < args.Length)
                report = args[++index];
        }

        ForyFletModule fory = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddForyModules(fory)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(Program).Compile(host);
        if (!compilation.IsSuccess)
        {
            Console.Error.WriteLine(string.Join(Environment.NewLine, compilation.Diagnostics));
            return 1;
        }
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        FletExecutionResult built = machine.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue });
        if (!built.IsSuccess)
        {
            Console.Error.WriteLine(built.Error);
            return 1;
        }

        string player = Key(module, "Player");
        Case[] cases =
        [
            new("one record", player, Global(machine, "one"), 20000),
            new("1000 records", $"List<{player}>", Global(machine, "many"), 40),
            new("100000 floats", "List<Float>", Global(machine, "floats"), 40)
        ];

        ForySchema named = fory.SchemaFor(module);
        ForySchema numbered = new ForyFletModule().SchemaFor(module);
        numbered.RegisterId(player, 1);
        numbered.RegisterId(Key(module, "Vec2"), 2);
        FletCallContext context = new(host, string.Empty, default, machine);
        JsonCodec json = new(fory);

        List<Row> rows = [];
        foreach (Case @case in cases)
        {
            rows.Add(MeasureBinary(@case, named, machine, "Binary, named types"));
            rows.Add(MeasureBinary(@case, numbered, machine, "Binary, registered ids"));
            rows.Add(MeasureJson(@case, json, context));
        }

        string table = Render(rows);
        Console.WriteLine(table);
        if (report is not null)
        {
            File.WriteAllText(report, $"# Serialization: Binary (Fory XLang) against Json — {DateTime.Now:yyyy-MM-dd}\n\n" +
                $"Machine: {Environment.MachineName}, {Environment.ProcessorCount} logical cores, .NET {Environment.Version}.\n\n" +
                table + "\n");
        }
        return 0;
    }

    private static Row MeasureBinary(Case @case, ForySchema schema, FletVirtualMachine machine, string codec)
    {
        ForyWriter writer = new(1 << 16);
        schema.Encode(writer, @case.Type, @case.Value);
        byte[] bytes = writer.ToArray();
        FletValue back = schema.Decode(bytes, @case.Type, machine);
        if (!back.Equals(@case.Value) && back.ToDisplayString() != @case.Value.ToDisplayString())
            throw new InvalidOperationException($"{@case.Name} did not round-trip through {codec}.");

        (double encodeNs, long encodeBytes) = Time(@case.Repeat, () =>
        {
            writer.Reset();
            schema.Encode(writer, @case.Type, @case.Value);
        });
        (double decodeNs, long decodeBytes) = Time(@case.Repeat, () => schema.Decode(bytes, @case.Type, machine));
        return new Row(@case.Name, codec, bytes.Length, encodeNs, encodeBytes, decodeNs, decodeBytes);
    }

    private static Row MeasureJson(Case @case, JsonCodec json, FletCallContext context)
    {
        if (!HttpJson.TryEncode(@case.Value, out byte[] bytes, out string error))
            throw new InvalidOperationException(error);
        json.Decode(context, @case.Type, bytes);
        (double encodeNs, long encodeBytes) = Time(@case.Repeat, () => HttpJson.TryEncode(@case.Value, out _, out _));
        (double decodeNs, long decodeBytes) = Time(@case.Repeat, () => json.Decode(context, @case.Type, bytes));
        return new Row(@case.Name, "Json", bytes.Length, encodeNs, encodeBytes, decodeNs, decodeBytes);
    }

    /// <summary>
    /// The median time per operation over nine batches of about 100 ms each, and the exact bytes allocated per
    /// operation (over <paramref name="repeat"/> operations).
    /// </summary>
    private static (double Nanoseconds, long Bytes) Time(int repeat, Action action)
    {
        Stopwatch warm = Stopwatch.StartNew();
        long warmed = 0;
        while (warm.ElapsedMilliseconds < 300)
        {
            action();
            warmed++;
        }
        int perBatch = (int)Math.Max(1, warmed * 100 / Math.Max(1, warm.ElapsedMilliseconds));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < repeat; index++)
            action();
        long allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / repeat;

        double[] batches = new double[9];
        for (int batch = 0; batch < batches.Length; batch++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < perBatch; index++)
                action();
            batches[batch] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / perBatch;
        }
        Array.Sort(batches);
        return (batches[batches.Length / 2], allocated);
    }

    private static string Render(List<Row> rows)
    {
        StringBuilder text = new();
        text.AppendLine("| Value | Codec | Size | Encode | Encode allocates | Decode | Decode allocates |");
        text.AppendLine("|---|---|---:|---:|---:|---:|---:|");
        foreach (Row row in rows)
        {
            text.Append("| ").Append(row.Case).Append(" | ").Append(row.Codec).Append(" | ")
                .Append(Size(row.Bytes)).Append(" | ").Append(Duration(row.EncodeNs)).Append(" | ")
                .Append(Size(row.EncodeAllocated)).Append(" | ").Append(Duration(row.DecodeNs)).Append(" | ")
                .Append(Size(row.DecodeAllocated)).AppendLine(" |");
        }
        return text.ToString();
    }

    private static string Size(long bytes) => bytes switch
    {
        < 10_000 => $"{bytes} B",
        < 10_000_000 => (bytes / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kB",
        _ => (bytes / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB"
    };

    private static string Duration(double nanoseconds)
    {
        string Significant(double value) =>
            value.ToString(value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
        return nanoseconds switch
        {
            < 1_000 => $"{Significant(nanoseconds)} ns",
            < 1_000_000 => $"{Significant(nanoseconds / 1_000)} µs",
            _ => $"{Significant(nanoseconds / 1_000_000)} ms"
        };
    }

    private static FletValue Global(FletVirtualMachine machine, string name) =>
        machine.TryGetGlobal(name, out FletValue value) ? value : throw new InvalidOperationException(name);

    private static string Key(BytecodeModule module, string record) =>
        module.Records.Single(definition => definition.Name == record).RuntimeTypeKey + "\u001E" + record;
}
