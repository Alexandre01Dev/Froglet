using Froglet.ProjectSystem;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Skills;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>frog ai skills: SKILL.md and .mcp.json, regenerated without losing hand edits.</summary>
public sealed partial class AgentSkillsTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private AgentSkillsReport Generate(bool force = false, IReadOnlyCollection<string>? commands = null) =>
        AgentSkills.Write(new AgentSkillsOptions
        {
            ProjectDirectory = _folder.Path,
            ServerCommand = "frog",
            ServerArguments = ["mcp"],
            CliCommands = commands ?? ["init", "run", "mcp", "ai"],
            Force = force,
        });

    private string Skill => _folder.Read(AgentSkills.SkillRelativePath);

    private void WriteProject(string edition = "strict")
    {
        _folder.Write($"{FletProjectManifest.DefaultFileName}", $"include std\nedition {edition}\nstartup main.flet function main\n");
        _folder.Write("main.flet", "fun main(): Int {\n    return 1\n}\n");
        _folder.Write("main_test.flet", "fun testMain() {\n}\n");
    }

    [Fact]
    public void TheSkillDescribesTheProject()
    {
        WriteProject();
        AgentSkillsReport report = Generate();

        Assert.Equal(AgentFileStatus.Created, report.Skill.Status);
        string skill = Skill;
        Assert.StartsWith("---\nname: froglet\ndescription: ", skill);
        Assert.Contains("Edition: **strict**", skill);
        Assert.Contains("Startup: `main.flet`, function `main`", skill);
        Assert.Contains("Source files: 2 `.flet`, 1 of them tests", skill);
        Assert.DoesNotContain(_folder.Path, skill);
        Assert.Contains("frog_check", skill);
        Assert.Contains("frog_verify_snippet", skill);
        foreach (string section in new[] { "language", "project", "modules", "workflow" })
        {
            Assert.Matches($"<!-- frog:begin {section} sha256:[0-9a-f]+ -->", skill);
            Assert.Contains($"<!-- frog:end {section} -->", skill);
        }
    }

    /// <summary>
    /// The interface modules listed are the ones the analysis finds, so the skill and frog_check agree: here the
    /// layout the engine writes, scripts in Scripts/ and generated interfaces in obj/Froglet/interfaces/.
    /// </summary>
    [Fact]
    public void TheSkillListsTheInterfaceModulesTheAnalysisSees()
    {
        _folder.Write("obj/Froglet/interfaces/noise.fleti",
            "module noise;\n\n/// Two-dimensional noise.\nnative fun perlin2d(x: Number, y: Number): Float;\n\n" +
            "native type Sampler {\n    native fun sample(x: Float): Float;\n}\n");
        _folder.Write($"Scripts/{FletProjectManifest.DefaultFileName}", "include std\n");
        _folder.Write("Scripts/main.flet", "print(1)\n");

        AgentSkills.Write(new AgentSkillsOptions
        {
            ProjectDirectory = _folder.Full("Scripts"),
            ServerCommand = "frog",
            ServerArguments = ["mcp"],
            CliCommands = ["run", "mcp", "ai"],
        });
        string skill = _folder.Read("Scripts/" + AgentSkills.SkillRelativePath);
        Assert.Contains("- `noise` (`" + Path.Combine("..", "obj", "Froglet", "interfaces", "noise.fleti") + "`)", skill);
        Assert.Contains("types `Sampler`", skill);
        Assert.Contains("functions `perlin2d`", skill);
    }

    [Fact]
    public void TheSkillNamesOnlyCommandsThisFrogHas()
    {
        WriteProject();
        Generate(commands: ["run", "mcp", "ai"]);
        Assert.DoesNotContain("`frog check`", Skill);

        Generate(commands: ["run", "check", "test", "explain", "mcp", "ai"]);
        Assert.Contains("`frog check`", Skill);
        Assert.Contains("`frog test`", Skill);
        Assert.Contains("`frog explain CODE`", Skill);
    }

    [Fact]
    public void RunningTwiceChangesNothing()
    {
        WriteProject();
        Generate();
        string first = Skill;
        string firstMcp = _folder.Read(".mcp.json");

        AgentSkillsReport again = Generate();

        Assert.Equal(AgentFileStatus.Unchanged, again.Skill.Status);
        Assert.Equal(AgentFileStatus.Unchanged, again.McpConfiguration.Status);
        Assert.Equal(first, Skill);
        Assert.Equal(firstMcp, _folder.Read(".mcp.json"));
    }

    [Fact]
    public void AHandEditedSectionAndTextOutsideTheSectionsAreKept()
    {
        WriteProject(edition: "gradual");
        Generate();
        string edited = Skill
            .Replace("Rules that trip people up:", "Our team's rules come first. Rules that trip people up:", StringComparison.Ordinal)
            + "\n## Team notes\n\nAlways run frog_test before committing.\n";
        File.WriteAllText(_folder.Full(AgentSkills.SkillRelativePath), edited);

        // The project changes: the generated project section must follow, the edited one must not.
        _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\nedition strict\n");
        AgentSkillsReport report = Generate();

        string skill = Skill;
        Assert.Equal(AgentFileStatus.Updated, report.Skill.Status);
        Assert.Contains("language", report.Skill.KeptByHand);
        Assert.Contains("project", report.Skill.Regenerated);
        Assert.Contains("Our team's rules come first.", skill);
        Assert.Contains("## Team notes\n\nAlways run frog_test before committing.", skill);
        Assert.Contains("Edition: **strict**", skill);
        Assert.DoesNotContain("Edition: **gradual**", skill);

        // And it stays that way.
        Assert.Equal(AgentFileStatus.Unchanged, Generate().Skill.Status);
    }

    [Fact]
    public void AnEditedFrontMatterIsKept()
    {
        WriteProject();
        Generate();
        string edited = DescriptionLine().Replace(Skill, "description: Our own description.");
        File.WriteAllText(_folder.Full(AgentSkills.SkillRelativePath), edited);

        AgentSkillsReport report = Generate();
        Assert.Contains("front-matter", report.Skill.KeptByHand);
        Assert.Contains("description: Our own description.", Skill);
    }

    [Fact]
    public void ARemovedSectionIsAddedBackInPlaceAndAnEmptiedOneStaysEmpty()
    {
        WriteProject();
        Generate();
        string withoutModules = ModulesSection().Replace(Skill, "");
        string emptiedWorkflow = WorkflowSectionBody().Replace(withoutModules, "$1$2");
        File.WriteAllText(_folder.Full(AgentSkills.SkillRelativePath), emptiedWorkflow);

        AgentSkillsReport report = Generate();
        string skill = Skill;
        Assert.Contains("modules", report.Skill.Added);
        Assert.True(skill.IndexOf("frog:end project", StringComparison.Ordinal) < skill.IndexOf("frog:begin modules", StringComparison.Ordinal));
        Assert.True(skill.IndexOf("frog:end modules", StringComparison.Ordinal) < skill.IndexOf("frog:begin workflow", StringComparison.Ordinal));
        Assert.Contains("workflow", report.Skill.KeptByHand);
        Assert.DoesNotContain("## Check, explain, test", skill);
    }

    [Fact]
    public void AFolderWithoutAManifestStillGetsASkill()
    {
        _folder.Write("script.flet", "print(1)\n");
        AgentSkillsReport report = Generate();
        Assert.Null(report.Project.ManifestPath);
        Assert.Contains($"No `{FletProjectManifest.DefaultFileName}` here", Skill);
    }

    [Fact]
    public void McpConfigurationIsCreated()
    {
        Generate();
        JsonObject root = (JsonObject)JsonNode.Parse(_folder.Read(".mcp.json"))!;
        JsonObject entry = (JsonObject)root["mcpServers"]!["froglet"]!;
        Assert.Equal("stdio", entry["type"]!.GetValue<string>());
        Assert.Equal("frog", entry["command"]!.GetValue<string>());
        Assert.Equal(["mcp"], entry["args"]!.AsArray().Select(argument => argument!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void McpConfigurationKeepsOtherServersAndAHandEditedEntry()
    {
        _folder.Write(".mcp.json", """
            {
              "mcpServers": {
                "other": { "command": "other-server", "args": [] }
              },
              "extra": true
            }
            """);
        AgentSkillsReport added = Generate();
        Assert.Equal(AgentFileStatus.Updated, added.McpConfiguration.Status);
        JsonObject root = (JsonObject)JsonNode.Parse(_folder.Read(".mcp.json"))!;
        Assert.Equal("other-server", root["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.True(root["extra"]!.GetValue<bool>());
        Assert.NotNull(root["mcpServers"]!["froglet"]);

        root["mcpServers"]!["froglet"]!["command"] = "/opt/frog/bin/frog";
        File.WriteAllText(_folder.Full(".mcp.json"), root.ToJsonString());
        AgentSkillsReport kept = Generate();
        Assert.Equal(AgentFileStatus.Kept, kept.McpConfiguration.Status);
        Assert.Contains("--force", kept.McpConfiguration.Note);
        Assert.Contains("/opt/frog/bin/frog", _folder.Read(".mcp.json"));

        AgentSkillsReport forced = Generate(force: true);
        Assert.Equal(AgentFileStatus.Updated, forced.McpConfiguration.Status);
        Assert.Equal("frog", JsonNode.Parse(_folder.Read(".mcp.json"))!["mcpServers"]!["froglet"]!["command"]!.GetValue<string>());
        Assert.Equal("other-server", JsonNode.Parse(_folder.Read(".mcp.json"))!["mcpServers"]!["other"]!["command"]!.GetValue<string>());
    }

    [Fact]
    public void AnInvalidMcpConfigurationIsLeftUntouched()
    {
        _folder.Write(".mcp.json", "{ not json");
        AgentSkillsReport report = Generate();
        Assert.Equal(AgentFileStatus.Kept, report.McpConfiguration.Status);
        Assert.Equal("{ not json", _folder.Read(".mcp.json"));
    }

    /// <summary>The skill teaches only what compiles: every froglet block of the language section runs.</summary>
    [Fact]
    public void EveryFrogletBlockOfTheSkillCompilesAndRuns()
    {
        MatchCollection blocks = FrogletBlock().Matches(AgentSkills.Language);
        Assert.True(blocks.Count >= 4);
        foreach (Match block in blocks)
        {
            SnippetOutcome outcome = ProgramRunner.RunSnippet(block.Groups["code"].Value, 1_000_000, null, 64 * 1024);
            Assert.True(outcome.Run is not null,
                "does not compile:\n" + block.Groups["code"].Value + "\n" + string.Join("\n", outcome.Diagnostics));
            Assert.True(outcome.Run!.Succeeded, outcome.Run.Error?.ToString());
        }
    }

    [Fact]
    public void TheTwoFileModuleExampleOfTheSkillWorks()
    {
        Match example = TwoFileExample().Match(AgentSkills.Language);
        Assert.True(example.Success);
        _folder.Write("game/math.flet", example.Groups["math"].Value);
        string main = _folder.Write("main.flet", example.Groups["main"].Value);

        Froglet.Hosting.FletHost host = ProgramRunner.CreateHost(new CapturedOutput(1024), manifest: null, allowNative: false);
        Froglet.Compilation.FletCompilationResult compilation =
            Froglet.Compilation.FletCompilation.Create(File.ReadAllText(main), main).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
    }

    [GeneratedRegex("description: [^\n]*")]
    private static partial Regex DescriptionLine();

    [GeneratedRegex(@"<!-- frog:begin modules .*?<!-- frog:end modules -->\n\n?", RegexOptions.Singleline)]
    private static partial Regex ModulesSection();

    [GeneratedRegex(@"(<!-- frog:begin workflow sha256:[0-9a-f]+ -->\n).*?(<!-- frog:end workflow -->)", RegexOptions.Singleline)]
    private static partial Regex WorkflowSectionBody();

    [GeneratedRegex("```froglet\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex FrogletBlock();

    [GeneratedRegex(@"// game/math.flet\n(?<math>.*?)\n// main.flet\n(?<main>.*?)```", RegexOptions.Singleline)]
    private static partial Regex TwoFileExample();
}
