using System.Diagnostics;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>What one run on the VM produced.</summary>
internal sealed record RunOutcome(
    FletRuntimeError? Error,
    string Output,
    bool OutputTruncated,
    string? Result,
    long InstructionsExecuted,
    TimeSpan Elapsed)
{
    public bool Succeeded => Error is null;

    public bool BudgetExceeded => Error?.Code == "FLET5001";
}

/// <summary>A compiled snippet and, when it compiled, how its run went.</summary>
internal sealed record SnippetOutcome(IReadOnlyList<Diagnostic> Diagnostics, RunOutcome? Run, string SnippetPath);

/// <summary>
/// Runs Froglet programs on the bytecode VM for the tools: the compiler is <see cref="FletCompilation"/>, the
/// same one the analysis runs, with a host whose standard library prints into a <see cref="CapturedOutput"/>.
/// </summary>
internal static class ProgramRunner
{
    /// <summary>The display name diagnostics of a snippet carry instead of its temporary path.</summary>
    public const string SnippetName = "<snippet>";

    /// <summary>
    /// The host programs run with: the standard library writing to <paramref name="output"/>, and — for
    /// project code only — the native libraries frog allows, with those the installed packages ship.
    /// </summary>
    public static FletHost CreateHost(TextWriter output, FletProjectManifest? manifest, bool allowNative)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true);
        if (allowNative)
        {
            IReadOnlyList<FletNativeLibrary> libraries = InstalledNativeLibraries(manifest);
            builder.AllowNativeLibraries(options =>
            {
                foreach (FletNativeLibrary library in libraries)
                    options.Map(library.Name, library.Path);
            });
        }
        return builder.Build();
    }

    private static IReadOnlyList<FletNativeLibrary> InstalledNativeLibraries(FletProjectManifest? manifest)
    {
        if (manifest is null)
            return [];
        FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(manifest, new DiagnosticBag());
        if (installed is null)
            return [];
        HashSet<string> mapped = new(StringComparer.Ordinal);
        return installed.Packages
            .SelectMany(package => package.NativeLibraries)
            .Where(library => library.Platform == FletNativeLibrary.CurrentPlatform && File.Exists(library.Path) &&
                              mapped.Add(library.Name))
            .ToArray();
    }

    /// <summary>
    /// Compiles <paramref name="source"/> as a file of its own, outside any project — exactly what
    /// <c>frog run snippet.flet</c> does with a file that no manifest governs — and runs it with no native
    /// code, no file system and at most <paramref name="instructionBudget"/> instructions.
    /// </summary>
    public static SnippetOutcome RunSnippet(string source, long instructionBudget, string? entryFunction, int outputLimit)
    {
        // A real file in a folder of its own, so the compiler applies the rules of a loose file (the
        // standard library included by default) rather than those of embedded source.
        string directory = Path.Combine(Path.GetTempPath(), "froglet-mcp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "snippet.flet");
        try
        {
            File.WriteAllText(path, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            CapturedOutput output = new(outputLimit);
            FletHost host = CreateHost(output, manifest: null, allowNative: false);
            FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
            if (!compilation.IsSuccess)
                return new SnippetOutcome(compilation.Diagnostics, null, path);

            output.Take();
            RunOutcome run = Run(compilation.Module!, host, output, instructionBudget, entryFunction);
            return new SnippetOutcome(compilation.Diagnostics, run, path);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ServerLog.Debug($"mcp: could not remove {directory}: {exception.Message}");
            }
        }
    }

    /// <summary>Runs a module's top-level code on a fresh machine, then <paramref name="entryFunction"/> if given.</summary>
    public static RunOutcome Run(
        BytecodeModule module,
        FletHost host,
        CapturedOutput output,
        long instructionBudget,
        string? entryFunction)
    {
        Stopwatch clock = Stopwatch.StartNew();
        FletExecutionOptions options = new() { InstructionBudget = instructionBudget };
        using FletVirtualMachine machine = new(module, host);
        FletExecutionResult result = machine.Execute(options);
        long executed = result.ExecutedInstructionCount;
        string? value = null;
        if (result.IsSuccess && entryFunction is not null)
        {
            result = machine.InvokeFunction(entryFunction, ReadOnlySpan<FletValue>.Empty, options);
            executed += result.ExecutedInstructionCount;
            if (result.IsSuccess && result.Value.Kind != FletValueKind.Null)
                value = result.Value.ToDisplayString();
        }
        (string printed, bool truncated) = output.Take();
        return new RunOutcome(result.Error, printed, truncated, value, executed, clock.Elapsed);
    }
}
