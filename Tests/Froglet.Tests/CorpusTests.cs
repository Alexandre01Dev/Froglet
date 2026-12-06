using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Differential corpus (Tests/Froglet.Corpus): every program runs on the VM and its stdout is compared to the
/// recorded expectation; the same program is then compiled by the typed IL tier and its recorded IL status
/// (match, fallback or divergence) must not change silently. Set FROGLET_CORPUS_RECORD=1 to (re)record.
/// </summary>
public sealed class CorpusTests
{
    private const string RECORD_VARIABLE = "FROGLET_CORPUS_RECORD";
    private const string RECORD_MARKER = "record";
    private const string IL_MATCH = "match";

    private static readonly bool IsRecording =
        string.Equals(Environment.GetEnvironmentVariable(RECORD_VARIABLE), "1", StringComparison.Ordinal);

    private static readonly Lazy<string> CorpusRoot = new(FindCorpusRoot);

    /// <summary>Every recorded program of the corpus: its id, its full path, its output and its error code.</summary>
    internal static IEnumerable<(string Id, string Path, string Expected, string? ErrorCode)> Programs() =>
        ReadPrograms(ReadManifest())
            .Where(entry => entry["expected"]!.GetValue<string>() != RECORD_MARKER)
            .Select(entry => (
                entry["id"]!.GetValue<string>(),
                ProgramPath(entry),
                File.ReadAllText(Path.Combine(CorpusRoot.Value, entry["expected"]!.GetValue<string>()))
                    .ReplaceLineEndings("\n"),
                entry["expectedErrorCode"]?.GetValue<string>()));

    public static TheoryData<string> ProgramIds()
    {
        TheoryData<string> data = new();
        foreach (JsonObject entry in ReadPrograms(ReadManifest()))
        {
            data.Add(entry["id"]!.GetValue<string>());
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ProgramIds))]
    public void Program_OnVm_MatchesRecordedOutput(string id)
    {
        if (IsRecording)
        {
            return;
        }

        JsonObject entry = FindEntry(id);
        string expectedPath = entry["expected"]!.GetValue<string>();
        Assert.False(
            expectedPath == RECORD_MARKER,
            $"Corpus program '{id}' has no recorded output; run with {RECORD_VARIABLE}=1.");

        VmRun run = RunOnVm(ProgramPath(entry));
        string expected = File.ReadAllText(Path.Combine(CorpusRoot.Value, expectedPath)).ReplaceLineEndings("\n");

        Assert.Null(run.CompileError);
        Assert.Equal(expected, run.Output);
        Assert.Equal(entry["expectedErrorCode"]?.GetValue<string>(), run.ErrorCode);
    }

    [Theory]
    [MemberData(nameof(ProgramIds))]
    public void Program_OnIl_KeepsRecordedStatus(string id)
    {
        if (IsRecording)
        {
            return;
        }

        JsonObject entry = FindEntry(id);
        string? recordedStatus = entry["il"]?.GetValue<string>();
        Assert.False(
            recordedStatus is null,
            $"Corpus program '{id}' has no recorded IL status; run with {RECORD_VARIABLE}=1.");

        string programPath = ProgramPath(entry);
        VmRun vm = RunOnVm(programPath);
        string status = RunOnIl(programPath, vm);

        Assert.Equal(recordedStatus, status);
    }

    [Fact]
    public void Manifest_ListsEveryProgramOnceWithExistingFiles()
    {
        JsonObject manifest = ReadManifest();
        List<JsonObject> programs = ReadPrograms(manifest).ToList();
        HashSet<string> ids = new(StringComparer.Ordinal);

        Assert.Equal(1, manifest["formatVersion"]!.GetValue<int>());
        Assert.NotEmpty(programs);
        foreach (JsonObject entry in programs)
        {
            string id = entry["id"]!.GetValue<string>();
            Assert.True(ids.Add(id), $"Duplicate corpus id '{id}'.");
            Assert.True(File.Exists(ProgramPath(entry)), $"Missing program file for '{id}'.");
            string entryKind = entry["entry"]!.GetValue<string>();
            Assert.Contains(entryKind, new[] { "script", "multi-file" });
        }
    }

    /// <summary>Rewrites expected outputs and IL statuses. A no-op unless FROGLET_CORPUS_RECORD=1.</summary>
    [Fact]
    public void Record_ExpectedOutputs_WhenRequested()
    {
        if (!IsRecording)
        {
            return;
        }

        JsonObject manifest = ReadManifest();
        string expectedDirectory = Path.Combine(CorpusRoot.Value, "expected");
        Directory.CreateDirectory(expectedDirectory);
        foreach (JsonObject entry in ReadPrograms(manifest))
        {
            string id = entry["id"]!.GetValue<string>();
            string programPath = ProgramPath(entry);
            VmRun vm = RunOnVm(programPath);
            Assert.True(vm.CompileError is null, $"Corpus program '{id}' does not compile: {vm.CompileError}");

            string relativeExpected = $"expected/{id}.out";
            File.WriteAllText(Path.Combine(CorpusRoot.Value, relativeExpected), vm.Output);
            entry["expected"] = relativeExpected;
            if (vm.ErrorCode is null)
            {
                entry.Remove("expectedErrorCode");
            }
            else
            {
                entry["expectedErrorCode"] = vm.ErrorCode;
            }
            entry["il"] = RunOnIl(programPath, vm);
        }

        JsonSerializerOptions options = new() { WriteIndented = true };
        File.WriteAllText(ManifestPath(), manifest.ToJsonString(options) + "\n");
    }

    private static VmRun RunOnVm(string programPath)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create(File.ReadAllText(programPath), programPath)
            .Compile(host);
        if (!compilation.IsSuccess)
        {
            string diagnostics = string.Join(
                Environment.NewLine,
                compilation.Diagnostics.Select(diagnostic => diagnostic.ToString()));
            return new VmRun(string.Empty, null, diagnostics);
        }

        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        return new VmRun(output.ToString().ReplaceLineEndings("\n"), execution.Error?.Code, null);
    }

    /// <summary>
    /// Compiles the whole module with the typed IL tier. Returns "match" when it runs and prints exactly what
    /// the VM printed (a VM runtime error must surface as an IL exception), "fallback:FLETILxxxx" when the IL
    /// tier refuses the module, and "divergent:..." when it compiles but behaves differently.
    /// </summary>
    private static string RunOnIl(string programPath, VmRun vm)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create(File.ReadAllText(programPath), programPath)
            .Compile(host);
        if (!compilation.IsSuccess)
        {
            return "divergent:compile";
        }

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        if (!il.IsSuccess)
        {
            return $"fallback:{il.Reason!.Id}";
        }

        using FletIlCompiledModule module = il.Module!;
        string? exceptionName = null;
        try
        {
            module.Initialize();
        }
        catch (Exception exception)
        {
            // Recorded, not swallowed: the exception type becomes part of the IL status.
            Exception root = exception is System.Reflection.TargetInvocationException { InnerException: { } inner }
                ? inner
                : exception;
            exceptionName = root.GetType().Name;
        }

        bool sameOutput = output.ToString().ReplaceLineEndings("\n") == vm.Output;
        bool sameOutcome = (exceptionName is null) == (vm.ErrorCode is null);
        if (sameOutput && sameOutcome)
        {
            return IL_MATCH;
        }

        string outcome = exceptionName is null ? "completed" : $"threw {exceptionName}";
        return $"divergent:{(sameOutput ? "same-output" : "different-output")}, {outcome}";
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private static JsonObject FindEntry(string id) =>
        ReadPrograms(ReadManifest()).Single(entry => entry["id"]!.GetValue<string>() == id);

    private static string ProgramPath(JsonObject entry) =>
        Path.GetFullPath(Path.Combine(CorpusRoot.Value, entry["path"]!.GetValue<string>()));

    private static IEnumerable<JsonObject> ReadPrograms(JsonObject manifest) =>
        manifest["programs"]!.AsArray().Select(node => node!.AsObject());

    private static JsonObject ReadManifest() =>
        JsonNode.Parse(File.ReadAllText(ManifestPath()))!.AsObject();

    private static string ManifestPath() => Path.Combine(CorpusRoot.Value, "corpus.json");

    /// <summary>The corpus lives in the source tree (record mode writes there), found from the test output.</summary>
    private static string FindCorpusRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Tests", "Froglet.Corpus");
            if (File.Exists(Path.Combine(candidate, "corpus.json")))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException(
            $"Tests/Froglet.Corpus/corpus.json was not found above {AppContext.BaseDirectory}.");
    }

    private sealed record VmRun(string Output, string? ErrorCode, string? CompileError);
}
