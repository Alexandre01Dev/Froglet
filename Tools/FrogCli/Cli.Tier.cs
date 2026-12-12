using System.Text.Json;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary.Http;
using Froglet.Tiering;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── tier ─────────────────────────────

    /// <summary>
    /// <c>frog tier &lt;file.fletbc&gt; [-o folder] [--cc compiler] [--json]</c>: FletVm's native tier for one module
    /// (<see cref="FletModuleTier"/>, Docs/froglet/tiered-loading.md). Every function that may leave the virtual
    /// machine goes into one shared library in <c>-o</c>, with the manifest <c>tier.txt</c> written last. FletVm runs
    /// this command in the background when a module gets hot, and loads what it leaves. Without <c>-o</c>, lists
    /// which functions would move and why the others stay, and builds nothing.
    /// </summary>
    private int Tier()
    {
        string argument = _args.Positionals.FirstOrDefault()
                          ?? throw new CliUsageException("frog tier needs a bytecode file: frog tier game.fletbc -o build/tier");
        string path = Path.GetFullPath(argument);
        if (!File.Exists(path))
            throw new FrogPackageException($"The file '{DisplayPath(path)}' does not exist.");

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, [], http);
        BytecodeModule module;
        try
        {
            module = FletBytecodeFile.Read(File.ReadAllBytes(path), host);
        }
        catch (FletBytecodeFormatException exception)
        {
            Fail($"'{DisplayPath(path)}' is not a bytecode file frog can read", exception.Message,
                "frog build --bytecode writes one.");
            return FailureExitCode;
        }

        FletModuleTier.Plan plan = FletModuleTier.Prepare(module, host);
        string? output = _args.Value("output");
        string? failure = null;
        bool built = output is null || FletModuleTier.TryBuild(plan, Path.GetFullPath(output), _args.Value("cc"), out failure);

        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("abi", FletModuleTier.AbiVersion);
                writer.WriteBoolean("built", output is not null && built);
                if (output is not null)
                    writer.WriteString("library", Path.Combine(Path.GetFullPath(output), FletModuleTier.LibraryFileName));
                if (failure is not null)
                    writer.WriteString("failure", failure);
                writer.WriteStartArray("entries");
                foreach (FletModuleTier.Entry entry in plan.Entries)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("index", entry.Index);
                    writer.WriteNumber("function", entry.Candidate.FunctionId);
                    writer.WriteString("name", entry.Candidate.Name);
                    writer.WriteBoolean("recursive", entry.Candidate.IsRecursive);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteStartArray("refused");
                foreach (FletModuleTier.Refusal refusal in plan.Refused)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("function", refusal.FunctionId);
                    writer.WriteString("name", refusal.Name);
                    writer.WriteString("reason", refusal.Reason);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }));
            return built ? 0 : FailureExitCode;
        }

        List<string> lines = [];
        foreach (FletModuleTier.Entry entry in plan.Entries)
            lines.Add($"native  {entry.Candidate.Name}{(entry.Candidate.IsRecursive ? " (recursive)" : "")}");
        foreach (FletModuleTier.Refusal refusal in plan.Refused)
            lines.Add($"vm      {refusal.Name}: {refusal.Reason}");
        if (!built)
        {
            Fail("The native tier's library was not built", failure, "frog doctor checks the C compiler.");
            return FailureExitCode;
        }
        string title = output is null
            ? $"{FrogFormat.Count(plan.Entries.Count, "function", "functions")} would leave the virtual machine"
            : $"{FrogFormat.Count(plan.Entries.Count, "function", "functions")} in {DisplayPath(Path.Combine(Path.GetFullPath(output), FletModuleTier.LibraryFileName))}";
        Succeed(title, lines);
        return 0;
    }
}
