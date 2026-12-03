using System.Text;
using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The conformance corpus of FROGLET_SPEC.md §15.4 (Tests/Froglet.Conformance/platforms): every case is compiled for
/// each platform its <c>compileFor</c> names — every targeted platform for <c>"targeted"</c> — and every compilation
/// must give exactly the diagnostics of its <c>expected.txt</c>, at their lines and columns and with the platforms
/// they hold on; then the program selected for each <c>run</c> platform runs on the virtual machine and prints
/// exactly the expected lines. The format is the corpus's README.
/// </summary>
public sealed class PlatformConformanceTests
{
    private static readonly Lazy<string> Root = new(FindRoot);

    public static TheoryData<string> CheckCases()
    {
        TheoryData<string> data = new();
        foreach (JsonObject entry in Cases().Where(entry => entry["kind"]!.GetValue<string>() == "check"))
            data.Add(entry["id"]!.GetValue<string>());
        return data;
    }

    [Theory]
    [MemberData(nameof(CheckCases))]
    public void Case_GivesExactlyItsDiagnostics_OnEveryCompilation(string id)
    {
        (JsonObject entry, string directory, Expected expected) = Load(id);
        foreach (string platform in CompilePlatforms(entry, directory))
        {
            FletCompilationResult result = Compile(directory, platform, new StringWriter());
            string[] actual = Format(result.Diagnostics, directory);
            Assert.True(
                expected.Diagnostics.SequenceEqual(actual),
                $"Case '{id}' compiled for {platform}:\nexpected:\n  {string.Join("\n  ", expected.Diagnostics)}\n" +
                $"actual:\n  {string.Join("\n  ", actual)}\nmessages:\n  " +
                string.Join("\n  ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }
    }

    [Theory]
    [MemberData(nameof(CheckCases))]
    public void Case_RunsEachPlatformsProgram(string id)
    {
        (_, string directory, Expected expected) = Load(id);
        foreach ((string platform, IReadOnlyList<string> lines) in expected.Runs)
        {
            StringWriter output = new();
            FletCompilationResult result = Compile(directory, platform, output);
            Assert.True(result.IsSuccess,
                $"Case '{id}' for {platform} does not compile: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            using (FletVirtualMachine vm = new(result.Module!, CreateHost(platform, output)))
            {
                FletExecutionResult execution = vm.Execute();
                Assert.True(execution.Error is null, $"Case '{id}' for {platform} failed: {execution.Error}");
            }
            string[] printed = output.ToString().ReplaceLineEndings("\n").TrimEnd('\n')
                .Split('\n', StringSplitOptions.None)
                .Where(line => line.Length > 0)
                .ToArray();
            Assert.Equal(lines, printed);
        }
    }

    [Fact]
    public void Manifest_ListsEveryCaseWithItsFiles()
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (JsonObject entry in Cases())
        {
            string id = entry["id"]!.GetValue<string>();
            Assert.True(ids.Add(id), $"Duplicate case '{id}'.");
            string directory = Path.Combine(Root.Value, entry["path"]!.GetValue<string>());
            Assert.True(File.Exists(Path.Combine(directory, "froglet.fletproj")), $"{id}: no froglet.fletproj");
            Assert.True(File.Exists(Path.Combine(directory, "main.flet")), $"{id}: no main.flet");
            Assert.True(File.Exists(Path.Combine(Root.Value, entry["expected"]!.GetValue<string>())), $"{id}: no expected.txt");
        }
        Assert.True(ids.Count >= 52);
    }

    // ---- Compiling a case --------------------------------------------------------------------------------------

    internal static FletCompilationResult Compile(string directory, string platform, TextWriter output)
    {
        string entry = Path.Combine(directory, "main.flet");
        return FletCompilation.Create(File.ReadAllText(entry), entry).Compile(CreateHost(platform, output));
    }

    /// <summary>The host the corpus README describes: std, the two test modules and LilyFrame's host capabilities.</summary>
    internal static FletHost CreateHost(string platform, TextWriter output)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new TestCameraModule())
            .AddModule(new TestHapticsModule(output))
            .AllowNativeLibraries();
        foreach (string capability in FletDeviceCapabilities.LilyFrameHostCapabilities)
            builder.AddCapability(capability);
        return builder.Build();
    }

    private static IEnumerable<string> CompilePlatforms(JsonObject entry, string directory)
    {
        JsonNode compileFor = entry["compileFor"]!;
        if (compileFor is JsonArray list)
            return list.Select(node => node!.GetValue<string>()).ToArray();
        // The platforms line alone: another line of the manifest may be the fault the case shows.
        string? line = File.ReadAllLines(Path.Combine(directory, "froglet.fletproj"))
            .FirstOrDefault(candidate => candidate.StartsWith("platforms ", StringComparison.Ordinal));
        Assert.True(line is not null, $"{entry["id"]}: 'targeted' needs a platforms line");
        return FletPlatforms.Expand(line!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)).Names.ToArray();
    }

    /// <summary>The diagnostics as expected.txt writes them, sorted by file (the manifest first), line, column and code.</summary>
    internal static string[] Format(IEnumerable<Diagnostic> diagnostics, string directory) =>
        diagnostics
            .Select(diagnostic => (diagnostic, file: Path.GetRelativePath(directory, Path.GetFullPath(diagnostic.FilePath))
                .Replace('\\', '/')))
            .OrderBy(item => item.file == "froglet.fletproj" ? 0 : 1)
            .ThenBy(item => item.file, StringComparer.Ordinal)
            .ThenBy(item => item.diagnostic.Position.Line)
            .ThenBy(item => item.diagnostic.Position.Column)
            .ThenBy(item => item.diagnostic.Code, StringComparer.Ordinal)
            .Select(item =>
                $"diagnostic {(item.diagnostic.Severity == FletDiagnosticSeverity.Warning ? "warning" : "error")} " +
                $"{item.diagnostic.Code} {item.file}:{item.diagnostic.Position.Line}:{item.diagnostic.Position.Column}" +
                (item.diagnostic.Platforms.Count > 0 ? " " + string.Join(",", item.diagnostic.Platforms) : string.Empty))
            .ToArray();

    // ---- The corpus files --------------------------------------------------------------------------------------

    internal sealed record Expected(
        IReadOnlyList<string> Diagnostics,
        IReadOnlyList<(string Platform, IReadOnlyList<string> Lines)> Runs,
        IReadOnlyList<(string Platform, string File)> Generated);

    internal static (JsonObject Entry, string Directory, Expected Expected) Load(string id)
    {
        JsonObject entry = Cases().Single(candidate => candidate["id"]!.GetValue<string>() == id);
        string directory = Path.Combine(Root.Value, entry["path"]!.GetValue<string>());
        return (entry, directory, ReadExpected(Path.Combine(Root.Value, entry["expected"]!.GetValue<string>())));
    }

    private static Expected ReadExpected(string path)
    {
        List<string> diagnostics = [];
        List<(string, IReadOnlyList<string>)> runs = [];
        List<(string, string)> generated = [];
        List<string>? lines = null;
        foreach (string line in File.ReadAllText(path, Encoding.UTF8).ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            if (line.StartsWith("  > ", StringComparison.Ordinal))
            {
                lines!.Add(line[4..]);
                continue;
            }
            string[] words = line.Split(' ');
            switch (words[0])
            {
                case "diagnostic":
                    diagnostics.Add(line);
                    break;
                case "run":
                    lines = [];
                    runs.Add((words[1], lines));
                    break;
                case "generate":
                    generated.Add((words[1], words[2]));
                    break;
                default:
                    throw new InvalidDataException($"{path}: unknown line '{line}'");
            }
        }
        return new Expected(diagnostics, runs, generated);
    }

    internal static IEnumerable<JsonObject> Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Root.Value, "cases.json")))!["cases"]!.AsArray()
            .Select(node => node!.AsObject());

    internal static string RootDirectory => Root.Value;

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Tests", "Froglet.Conformance", "platforms");
            if (File.Exists(Path.Combine(candidate, "cases.json")))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Tests/Froglet.Conformance/platforms/cases.json was not found.");
    }

    // ---- The two test modules of the README --------------------------------------------------------------------

    /// <summary><c>testcamera</c>: everywhere, stands for the camera; <c>open(): Bool</c> returns true.</summary>
    internal sealed class TestCameraModule : IFletModule
    {
        public FletModuleInfo Info { get; } =
            new("testcamera", new Version(1, 0, 0), FletApiVersion.V1, Capability: "camera");

        public void Register(FletModuleBuilder module) =>
            module.NativeFunction("open", 0, 0,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromBoolean(true)),
                realTimeSafe: true, mayAllocate: false,
                new FletNativeFunctionInterface("Opens the camera.", FletTypeFacts.Bool, []));
    }

    /// <summary><c>testhaptics</c>: phones only; <c>buzz(): Void</c> prints <c>buzz</c>.</summary>
    internal sealed class TestHapticsModule(TextWriter output) : IFletModule
    {
        public FletModuleInfo Info { get; } =
            new("testhaptics", new Version(1, 0, 0), FletApiVersion.V1, Platforms: "phone");

        public void Register(FletModuleBuilder module) =>
            module.NativeFunction("buzz", 0, 0,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                {
                    output.WriteLine("buzz");
                    return FletCallResult.Success(FletValue.Null);
                },
                realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Vibrates.", FletTypeFacts.Void, []));
    }
}
