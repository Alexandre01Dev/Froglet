using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.SystemFiles;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Platform;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The conformance corpus of FROGLET_SPEC.md §15.4 (Tests/Froglet.Conformance/platforms): every case is compiled for
/// each platform its <c>compileFor</c> names — every targeted platform for <c>"targeted"</c> — and every compilation
/// must give exactly the diagnostics of its <c>expected.txt</c>, at their lines and columns and with the platforms
/// they hold on; then the program selected for each <c>run</c> platform runs on the virtual machine and prints
/// exactly the expected lines. The format is the corpus's README.
/// </summary>
public sealed partial class PlatformConformanceTests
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
        bool startsCommands = StartsCommands(directory);
        foreach ((string platform, IReadOnlyList<string> lines) in expected.Runs)
        {
            StringWriter output = new();
            FletCompilationResult result = Compile(directory, platform, output);
            Assert.True(result.IsSuccess,
                $"Case '{id}' for {platform} does not compile: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            // A program that starts the system's commands runs on that system's machine only (the corpus README).
            if (startsCommands && platform != StandardPlatformModule.NativeSystem())
                continue;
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

    public static TheoryData<string> GenerateCases()
    {
        TheoryData<string> data = new();
        foreach (JsonObject entry in Cases().Where(entry => entry["kind"]!.GetValue<string>() == "generate"))
            data.Add(entry["id"]!.GetValue<string>());
        return data;
    }

    /// <summary>
    /// The native files frog writes contain each expected document: a plist's keys with their values, an XML
    /// document's elements with their attributes, in any order, more allowed; what a comment says "must NOT contain"
    /// is absent.
    /// </summary>
    [Theory]
    [MemberData(nameof(GenerateCases))]
    public void Case_GeneratesTheNativeFiles(string id)
    {
        (_, string directory, Expected expected) = Load(id);
        string manifestPath = Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}");
        FletProjectManifestResult manifest = FletProjectManifest.Parse(File.ReadAllText(manifestPath), manifestPath);
        Assert.True(manifest.IsSuccess, string.Join("; ", manifest.Diagnostics));
        foreach ((string platform, string file) in expected.Generated)
        {
            FletSystemFilesResult result = FletSystemFiles.Generate(manifest.Manifest!, platform, directory);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            string name = Path.GetFileName(file);
            FletSystemFile? generated = result.Files.FirstOrDefault(candidate => candidate.Path == name);
            Assert.True(generated is not null,
                $"{id}: no {name} among {string.Join(", ", result.Files.Select(candidate => candidate.Path))}");
            string expectedText = File.ReadAllText(Path.Combine(directory, file));
            XDocument wanted = XDocument.Parse(expectedText);
            XDocument actual = XDocument.Parse(generated!.Content);
            if (name.EndsWith(".plist", StringComparison.Ordinal))
                AssertPlistSubset(PlistOf(wanted), PlistOf(actual), id);
            else
                AssertXmlSubset(wanted.Root!, actual.Root!, id);
            foreach (Match absent in MustNotContain().Matches(expectedText))
                Assert.DoesNotContain(absent.Groups[1].Value, generated.Content, StringComparison.Ordinal);
        }
    }

    private static Dictionary<string, XElement> PlistOf(XDocument document)
    {
        XElement[] children = document.Root!.Element("dict")!.Elements().ToArray();
        Dictionary<string, XElement> values = new(StringComparer.Ordinal);
        for (int index = 0; index + 1 < children.Length; index += 2)
            values[children[index].Value] = children[index + 1];
        return values;
    }

    private static void AssertPlistSubset(Dictionary<string, XElement> wanted, Dictionary<string, XElement> actual, string id)
    {
        foreach ((string key, XElement value) in wanted)
        {
            Assert.True(actual.TryGetValue(key, out XElement? found), $"{id}: Info.plist has no {key}");
            Assert.Equal(Canonical(value), Canonical(found!));
        }
    }

    private static string Canonical(XElement element) => element.ToString(SaveOptions.DisableFormatting);

    private static void AssertXmlSubset(XElement wanted, XElement actual, string id)
    {
        Assert.Equal(wanted.Name, actual.Name);
        foreach (XAttribute attribute in wanted.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
        {
            Assert.True((string?)actual.Attribute(attribute.Name) == attribute.Value,
                $"{id}: <{actual.Name.LocalName}> {attribute.Name.LocalName}=\"{(string?)actual.Attribute(attribute.Name)}\", expected \"{attribute.Value}\"");
        }
        if (!wanted.HasElements && wanted.Value.Trim().Length > 0)
            Assert.Equal(wanted.Value.Trim(), actual.Value.Trim());
        foreach (XElement child in wanted.Elements())
        {
            bool found = actual.Elements(child.Name).Any(candidate =>
            {
                try
                {
                    AssertXmlSubset(child, candidate, id);
                    return true;
                }
                catch (Xunit.Sdk.XunitException)
                {
                    return false;
                }
            });
            Assert.True(found, $"{id}: no element matching {child.ToString(SaveOptions.DisableFormatting)} in\n{actual}");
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
            Assert.True(File.Exists(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}")), $"{id}: no {FletProjectManifest.DefaultFileName}");
            Assert.True(File.Exists(Path.Combine(directory, "main.flet")), $"{id}: no main.flet");
            Assert.True(File.Exists(Path.Combine(Root.Value, entry["expected"]!.GetValue<string>())), $"{id}: no expected.txt");
        }
        Assert.True(ids.Count >= 63);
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
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .AllowNativeLibraries();
        foreach (string capability in FletDeviceCapabilities.LilyFrameHostCapabilities)
            builder.AddCapability(capability);
        return builder.Build();
    }

    private static string[] CompilePlatforms(JsonObject entry, string directory)
    {
        JsonNode compileFor = entry["compileFor"]!;
        if (compileFor is JsonArray list)
            return list.Select(node => node!.GetValue<string>()).ToArray();
        // The platforms entry alone: another entry of the manifest may be the fault the case shows. In the project
        // block it is the statement `platforms a, b`, in the line format the line `platforms a b`.
        string? line = File.ReadAllLines(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"))
            .Select(candidate => candidate.Trim())
            .FirstOrDefault(candidate => candidate.StartsWith("platforms ", StringComparison.Ordinal));
        Assert.True(line is not null, $"{entry["id"]}: 'targeted' needs a platforms entry");
        return FletPlatforms.Expand(line!.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Skip(1)).Names
            .Where(FletPlatforms.IsPlatform).ToArray();
    }

    /// <summary>The diagnostics as expected.txt writes them, sorted by file (the manifest first), line, column and code.</summary>
    internal static string[] Format(IEnumerable<Diagnostic> diagnostics, string directory) =>
        diagnostics
            .Select(diagnostic => (diagnostic, file: Path.GetRelativePath(directory, Path.GetFullPath(diagnostic.FilePath))
                .Replace('\\', '/')))
            .OrderBy(item => item.file == $"{FletProjectManifest.DefaultFileName}" ? 0 : 1)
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

    /// <summary>
    /// Whether the case's project requests the process capability: its programs start the system's commands. A case
    /// whose manifest is in error has no runs, so it does not matter there.
    /// </summary>
    private static bool StartsCommands(string directory)
    {
        string path = Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}");
        return FletProjectManifest.Parse(File.ReadAllText(path), path).Manifest?.Platforms.FindCapability("process") is not null;
    }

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

    /// <summary><c>testhaptics</c>: the mobile family only; <c>buzz(): Void</c> prints <c>buzz</c>.</summary>
    internal sealed class TestHapticsModule(TextWriter output) : IFletModule
    {
        public FletModuleInfo Info { get; } =
            new("testhaptics", new Version(1, 0, 0), FletApiVersion.V1, Platforms: FletPlatforms.Mobile);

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

    [GeneratedRegex(@"must NOT contain\s+([A-Za-z0-9_.]+)")]
    private static partial Regex MustNotContain();
}
