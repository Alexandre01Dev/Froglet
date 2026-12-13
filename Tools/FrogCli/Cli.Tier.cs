using System.Collections.Concurrent;
using System.Diagnostics;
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
        if (_args.Flag("serve"))
            return ServeTier(Console.In, Console.Out);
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

    /// <summary>
    /// <c>frog tier --serve</c>: the build of <c>frog tier &lt;file&gt; -o &lt;folder&gt;</c> for each line
    /// <c>&lt;file.fletbc&gt;\t&lt;folder&gt;</c> of <paramref name="input"/>, in this one process. FletVm keeps it
    /// running beside a page (Host/NativeTier.flet, FLETVM_TIER_SERVE), so that a save does not pay .NET's start and
    /// the C backend's first compilation again: about 600 ms of a small module's 850 on a loaded Linux machine.
    /// </summary>
    /// <remarks>
    /// A request ends as a separate frog tier ends it, with the folder's tier.txt or tier.failed, which is what FletVm
    /// watches; <paramref name="output"/> gets one line a request, for the log. Requests are built in order, one at a
    /// time; <c>cancel\t&lt;folder&gt;</c> drops the queued requests for that folder (a page replaced before its
    /// build began), not one being built, and <c>warm\t&lt;file.fletbc&gt;</c> builds a module in a scratch folder it then
    /// removes, so that the first real request finds the reader, the C backend and the compiler's files warm: 300 ms
    /// instead of 600 for the first save of a small page on Windows. The process ends when its input does.
    /// </remarks>
    private int ServeTier(TextReader input, TextWriter output)
    {
        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, [], http);
        string? compiler = _args.Value("cc");
        List<(string File, string Folder)> queue = [];
        bool ended = false;
        object gate = new();
        Thread reader = new(() =>
        {
            while (input.ReadLine() is { } line)
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab == line.Length - 1)
                    continue;
                string first = line[..tab], folder = line[(tab + 1)..];
                lock (gate)
                {
                    if (first == "cancel")
                        queue.RemoveAll(request => request.Folder == folder);
                    else if (first == "warm")
                        queue.Add((folder, ""));
                    else
                        queue.Add((first, folder));
                    Monitor.PulseAll(gate);
                }
            }
            lock (gate)
            {
                ended = true;
                Monitor.PulseAll(gate);
            }
        }) { IsBackground = true, Name = "frog tier --serve input" };
        reader.Start();

        while (true)
        {
            (string File, string Folder) request;
            lock (gate)
            {
                while (queue.Count == 0 && !ended)
                    Monitor.Wait(gate);
                if (queue.Count == 0)
                    return 0;
                request = queue[0];
                queue.RemoveAt(0);
            }
            Stopwatch watch = Stopwatch.StartNew();
            string outcome;
            try
            {
                BytecodeModule module = FletBytecodeFile.Read(File.ReadAllBytes(request.File), host);
                FletModuleTier.Plan plan = FletModuleTier.Prepare(module, host);
                if (request.Folder.Length == 0)
                {
                    WarmBuild(plan, compiler);
                    output.WriteLine($"warmed in {watch.ElapsedMilliseconds} ms: {request.File}");
                    output.Flush();
                    continue;
                }
                outcome = FletModuleTier.TryBuild(plan, request.Folder, compiler, out string? failure)
                    ? $"built {plan.Entries.Count}"
                    : "failed " + (failure ?? "").ReplaceLineEndings(" ");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  FletBytecodeFormatException or InvalidOperationException or
                                                  ArgumentException or NotSupportedException)
            {
                // What a separate frog tier would have died of: the folder says so, and the next request is built.
                outcome = "failed " + exception.Message.ReplaceLineEndings(" ");
                if (request.Folder.Length == 0)
                {
                    output.WriteLine($"{outcome}: {request.File}");
                    output.Flush();
                    continue;
                }
                try
                {
                    Directory.CreateDirectory(request.Folder);
                    File.WriteAllText(Path.Combine(request.Folder, FletModuleTier.FailureFileName), outcome + "\n");
                }
                catch (Exception written) when (written is IOException or UnauthorizedAccessException)
                {
                    outcome += "; " + written.Message;
                }
            }
            output.WriteLine($"{outcome} in {watch.ElapsedMilliseconds} ms: {request.Folder}");
            output.Flush();
        }
    }

    /// <summary>
    /// The build of a warm request, in a scratch folder of this process that it removes after: its library is never
    /// loaded, only the code and the files a build goes through are made warm.
    /// </summary>
    private static void WarmBuild(FletModuleTier.Plan plan, string? compiler)
    {
        if (plan.Entries.Count == 0)
            return;
        string scratch = Path.Combine(Path.GetTempPath(), $"frog-tier-warm-{Environment.ProcessId}");
        try
        {
            FletModuleTier.TryBuild(plan, scratch, compiler, out _);
        }
        finally
        {
            try
            {
                if (Directory.Exists(scratch))
                    Directory.Delete(scratch, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A scratch folder left in the temporary folder: the next warm build of this process reuses it.
            }
        }
    }
}
