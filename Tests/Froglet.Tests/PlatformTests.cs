using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Platforms;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// FROGLET_SPEC.md §15.4 piece by piece: the names and their tree, the manifest's platform lines, the parser, selection
/// and the blanking that keeps every position, availability, <c>std.permissions</c>, and the same programs on the
/// virtual machine, typed IL and native C. The conformance corpus (<see cref="PlatformConformanceTests"/>) holds the
/// whole; these hold each part, so that a broken part says which.
/// </summary>
public sealed class PlatformTests
{
    // ---- Names -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("windows", 3, "windows")]
    [InlineData("web", 3, "web")]
    [InlineData("desktop", 2, "windows, macos, linux")]
    [InlineData("mobile", 2, "android, ios")]
    [InlineData("apple", 2, "macos, ios")]
    [InlineData("unix", 2, "macos, linux, android, ios")]
    [InlineData("native", 1, "windows, macos, linux, android, ios")]
    [InlineData("tablet", 0, "")]
    [InlineData("phone", 0, "")]
    [InlineData("Windows", 0, "")]
    public void Names_HaveTheirLevelAndPlatforms(string name, int level, string platforms)
    {
        Assert.Equal(level, FletPlatforms.Level(name));
        Assert.Equal(platforms, FletPlatforms.Expand(name).ToString());
        Assert.Equal(level > 0, FletPlatforms.IsName(name));
    }

    [Theory]
    [InlineData("macOS", "macos")]
    [InlineData("win", "windows")]
    [InlineData("phone", "mobile")]
    [InlineData("pc", "desktop")]
    [InlineData("tablet", "mobile")]
    [InlineData("darwin", "apple")]
    [InlineData("posix", "unix")]
    [InlineData("browser", "web")]
    [InlineData("lnux", "linux")]
    [InlineData("andriod", "android")]
    [InlineData("zzzzzzzz", null)]
    public void Suggest_NamesTheNearestPlatform(string unknown, string? expected) =>
        Assert.Equal(expected, FletPlatforms.Suggest(unknown));

    [Fact]
    public void FormNames_AreToldTheyAreDecidedAtRunTime()
    {
        Assert.Contains("form", FletPlatforms.UnknownNameMessage("tablet"), StringComparison.Ordinal);
        Assert.Contains("'mobile'", FletPlatforms.UnknownNameMessage("tablet"), StringComparison.Ordinal);
        Assert.Contains("'mobile'", FletPlatforms.UnknownNameMessage("phone"), StringComparison.Ordinal);
        Assert.True(FletPlatforms.IsName(FletPlatforms.Mobile));
        Assert.True(FletPlatforms.IsName(FletPlatforms.Desktop));
    }

    /// <summary>A name is more precise than another when its platforms are a strict part of the other's (§15.4.1).</summary>
    [Theory]
    [InlineData("ios", "apple", true)]
    [InlineData("apple", "unix", true)]
    [InlineData("mobile", "unix", true)]
    [InlineData("unix", "native", true)]
    [InlineData("apple", "mobile", false)]
    [InlineData("mobile", "apple", false)]
    [InlineData("desktop", "unix", false)]
    [InlineData("apple", "desktop", false)]
    [InlineData("ios", "ios", false)]
    public void Precision_IsInclusion(string a, string b, bool morePrecise) =>
        Assert.Equal(morePrecise, FletPlatforms.IsMorePrecise(FletPlatforms.Expand(a), FletPlatforms.Expand(b)));

    [Fact]
    public void MostPrecise_KeepsTheCandidatesNoOtherIsAPartOf()
    {
        string[] Best(string platform, params string[] names) =>
            FletPlatforms.MostPrecise(names, name => FletPlatforms.CoverSet([name], platform)).ToArray();
        Assert.Equal(["ios"], Best("ios", "unix", "apple", "ios", "mobile", "native"));
        Assert.Equal(["apple", "mobile"], Best("ios", "unix", "apple", "mobile"));
        Assert.Equal(["apple"], Best("macos", "unix", "apple", "native"));
        Assert.Equal(["mobile"], Best("android", "unix", "mobile"));
        Assert.Equal(["desktop", "unix"], Best("linux", "desktop", "unix", "native"));
        Assert.Empty(Best("web", "unix", "native"));
        // In one annotation, the most precise of its names stands for it.
        Assert.Equal(FletPlatforms.Expand("apple"), FletPlatforms.CoverSet(["unix", "apple"], "ios"));
    }

    [Fact]
    public void ResolveSourceFile_TakesTheMostPreciseFile()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-resolve").FullName;
        try
        {
            string basePath = Path.Combine(directory, "clock.flet");
            File.WriteAllText(basePath, "");
            File.WriteAllText(Path.Combine(directory, "clock.unix.flet"), "");
            File.WriteAllText(Path.Combine(directory, "clock.apple.flet"), "");
            Assert.EndsWith("clock.apple.flet", FletPlatforms.ResolveSourceFile(basePath, "ios"));
            Assert.EndsWith("clock.unix.flet", FletPlatforms.ResolveSourceFile(basePath, "android"));
            Assert.Equal(basePath, FletPlatforms.ResolveSourceFile(basePath, "windows"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CoverLevel_IsTheHighestLevelCoveringThePlatform()
    {
        Assert.Equal(3, FletPlatforms.CoverLevel(["mobile", "ios"], "ios"));
        Assert.Equal(2, FletPlatforms.CoverLevel(["mobile", "native"], "android"));
        Assert.Equal(1, FletPlatforms.CoverLevel(["native"], "linux"));
        Assert.Equal(0, FletPlatforms.CoverLevel(["native"], "web"));
        Assert.Equal(0, FletPlatforms.CoverLevel(["nonsense"], "ios"));
    }

    [Fact]
    public void Sets_ListTheirPlatformsInTheCanonicalOrder()
    {
        FletPlatformSet set = FletPlatforms.Expand(["web", "ios", "windows"]);
        Assert.Equal("windows, ios, web", set.ToString());
        // windows stands for its native and jvm pairs (FROGLET_SPEC.md §15.4.16).
        Assert.Equal(4, set.Count);
        Assert.True(set.ContainsAll(FletPlatformSet.Of("ios")));
        Assert.False(set.ContainsAll(FletPlatforms.Expand("mobile")));
        Assert.True(set.Overlaps(FletPlatforms.Expand("mobile")));
        Assert.Equal("ios", set.Intersect(FletPlatforms.Expand("mobile")).ToString());
        Assert.Equal("windows, web", set.Except(FletPlatforms.Expand("mobile")).ToString());
        Assert.Equal(9, FletPlatformSet.All.Count);
    }

    [Fact]
    public void Host_ChoosesThePlatformAndItsTarget()
    {
        Assert.Equal("web", new FletHostBuilder().ForTarget(FletBuildTarget.Web).Build().Platform);
        FletHost android = new FletHostBuilder().ForPlatform("android").Build();
        Assert.Equal("android", android.Platform);
        Assert.Equal(FletBuildTarget.Native, android.BuildTarget);
        Assert.Equal(FletBuildTarget.Web, new FletHostBuilder().ForPlatform("web").Build().BuildTarget);
        Assert.Throws<ArgumentException>(() => new FletHostBuilder().ForPlatform("mobile"));
        Assert.Throws<ArgumentException>(() => new FletHostBuilder().ForPlatform("macOS"));
        Assert.Throws<ArgumentException>(() => new FletHostBuilder().AddCapability("camera"));
        Assert.Equal(["pty"], new FletHostBuilder().AddCapability("pty").AddCapability("pty").Build().HostCapabilities);
        Assert.True(FletPlatforms.IsPlatform(new FletHostBuilder().Build().Platform));
    }

    [Fact]
    public void ModuleInfo_Platforms_SayWhereTheModuleExists()
    {
        Assert.Equal(FletPlatformSet.All, new FletModuleInfo("m", new Version(1, 0), FletApiVersion.V1).AvailableOn);
        Assert.Equal("android, ios",
            new FletModuleInfo("m", new Version(1, 0), FletApiVersion.V1, Platforms: "mobile").AvailableOn.ToString());
        Assert.Equal("windows, macos",
            new FletModuleInfo("m", new Version(1, 0), FletApiVersion.V1, Platforms: "windows, macos").AvailableOn.ToString());
    }

    // ---- Manifest ----------------------------------------------------------------------------------------------

    private static FletProjectManifestResult Manifest(string text) =>
        FletProjectManifest.Parse(text, $"/project/{FletProjectManifest.DefaultFileName}");

    [Fact]
    public void Manifest_ReadsThePlatformsLine()
    {
        FletProjectManifestResult result = Manifest("platforms desktop mobile\n");
        Assert.True(result.IsSuccess);
        Assert.Equal("windows, macos, linux, android, ios", result.Manifest!.Platforms.Targeted!.Value.ToString());
        Assert.Null(Manifest("name app\n").Manifest!.Platforms.Targeted);
        Assert.Equal("linux", Manifest("name app\n").Manifest!.Platforms.TargetedFor("linux").ToString());
    }

    [Theory]
    [InlineData("platforms windows windows\n", 1, 19)]
    [InlineData("platforms windows desktop\n", 1, 11)]
    [InlineData("platforms mobile android ios\n", 1, 18)]
    public void Manifest_WarnsOfARedundantName(string text, int line, int column)
    {
        FletProjectManifestResult result = Manifest(text);
        Diagnostic warning = result.Manifest!.Platforms.Warnings.First(item => item.Code == "FLET4111");
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal((line, column), (warning.Position.Line, warning.Position.Column));
    }

    [Fact]
    public void Manifest_PlatformWordsCannotBeClaimedByAHost()
    {
        foreach (string word in new[] { "platforms", "capability", "app", "windows", "macos", "linux", "android", "ios" })
            Assert.False(FletProjectManifestLoader.IsClaimableKeyword(word), word);
        Assert.True(FletProjectManifestLoader.IsClaimableKeyword("web"));
    }

    [Fact]
    public void Manifest_ReadsQuotedReasonsWithHashesAndEscapes()
    {
        FletProjectManifestResult result = Manifest(
            "platforms ios\n" +
            "capability camera \"Scan #1 and \\\"2\\\".\" # a comment\n" +
            "capability location \"Near you.\" approximate;\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        FletCapabilityRequest camera = result.Manifest!.Platforms.FindCapability("camera")!;
        Assert.Equal("Scan #1 and \"2\".", camera.Reason);
        Assert.Equal(["approximate"], result.Manifest.Platforms.FindCapability("location")!.Options);
    }

    [Fact]
    public void Manifest_CapabilityOff_WithdrawsAnEarlierLine()
    {
        FletProjectManifestResult result = Manifest("platforms ios\ncapability camera \"Why.\"\ncapability camera off\n");
        Assert.True(result.IsSuccess);
        Assert.Null(result.Manifest!.Platforms.FindCapability("camera"));
    }

    [Theory]
    [InlineData("platforms ios\ncapability camera \"Why.\"\ncapability camera \"Again.\"\n", "FLET4206", 3, 12)]
    [InlineData("platforms ios\ncapability camera front \"Why.\"\n", "FLET4206", 2, 19)]
    [InlineData("platforms ios\ncapability location approximate \"Near you.\"\n", "FLET4206", 2, 33)]
    [InlineData("platforms ios\ncapability camera \"unterminated\n", "FLET4206", 2, 19)]
    [InlineData("platforms ios\ncapability local-network \"Why.\" ipp\n", "FLET4206", 2, 33)]
    [InlineData("platforms ios\ncapability background-tasks refresh\n", "FLET4206", 2, 29)]
    [InlineData("platforms ios\ncapability photos-add\n", "FLET4204", 2, 12)]
    [InlineData("platforms macos\ncapability photos-add\n", null, 0, 0)]
    [InlineData("platforms android\ncapability camera\n", null, 0, 0)]
    [InlineData("platforms ios\ncapability\n", "FLET4206", 2, 1)]
    [InlineData("platforms ios\napp id notreversedns\n", "FLET4211", 2, 8)]
    [InlineData("platforms ios\napp orientation portrait portrait\n", "FLET4211", 2, 26)]
    [InlineData("platforms ios\nios team ABCDE\n", "FLET4211", 2, 10)]
    [InlineData("platforms ios\nios team\n", "FLET4211", 2, 5)]
    [InlineData("platforms ios\nandroid min-os 30\n", null, 0, 0)]
    [InlineData("platforms ios\nios\n", "FLET4210", 2, 1)]
    [InlineData("platforms ios macos\nios category public.app-category.games\n", "FLET4210", 2, 5)]
    [InlineData("platforms ios\napp scheme notes\napp scheme todo\n", null, 0, 0)]
    public void Manifest_ChecksCapabilityAndSettingLines(string text, string? code, int line, int column)
    {
        FletProjectManifestResult result = Manifest(text);
        if (code is null)
        {
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            return;
        }
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((code, line, column), (diagnostic.Code, diagnostic.Position.Line, diagnostic.Position.Column));
    }

    [Fact]
    public void Manifest_AReasonIsBounded()
    {
        string reason = new('x', FletProjectPlatformsReader.MaxReasonLength);
        Assert.True(Manifest($"platforms ios\ncapability camera \"{reason}\"\n").IsSuccess);
        Diagnostic tooLong = Assert.Single(Manifest($"platforms ios\ncapability camera \"{reason}x\"\n").Diagnostics);
        Assert.Equal(("FLET4206", 2, 19), (tooLong.Code, tooLong.Position.Line, tooLong.Position.Column));
        Diagnostic huge = Assert.Single(Manifest($"platforms ios\ncapability camera \"{new string('y', 65536)}\"\n").Diagnostics);
        Assert.Equal("FLET4206", huge.Code);
    }

    [Fact]
    public void Manifest_UnknownKey_NamesThePlatformsThatHaveIt()
    {
        Diagnostic diagnostic = Assert.Single(Manifest("platforms android\nandroid team ABCDE12345\n").Diagnostics);
        Assert.Contains("ios and macos", diagnostic.Message, StringComparison.Ordinal);
        Diagnostic near = Assert.Single(Manifest("platforms android\nandroid min-sdk 30\n").Diagnostics);
        Assert.Contains("min-os", near.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Manifest_FlatpakCannotDeclareContactsOrPush()
    {
        FletProjectManifestResult result = Manifest(
            "platforms linux\nlinux package flatpak\ncapability contacts \"Why.\"\ncapability push\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal(2, result.Manifest!.Platforms.Warnings.Count(warning => warning.Code == "FLET4207"));
        Assert.Empty(Manifest("platforms linux\ncapability contacts \"Why.\"\n").Manifest!.Platforms.Warnings);
    }

    [Fact]
    public void Manifest_DeviceNamesJoinThePackageCapabilityVocabulary()
    {
        Assert.True(FletCapabilities.IsKnown("camera"));
        Assert.True(FletCapabilities.IsKnown("net"));
        Assert.Equal("the cameras", FletCapabilities.Describe("camera"));
        FletProjectManifestResult result = Manifest("name lib\nversion 1.0.0\ncapabilities camera net\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
    }

    /// <summary>The platform lines read untrusted text (a package's manifest): no input throws, every anchor is inside the text.</summary>
    [Fact]
    public void Manifest_PlatformLines_SeededRandomInput_NeverThrows()
    {
        string[] pieces =
        [
            "platforms", "capability", "app", "ios", "android", "macos", "windows", "linux", "camera", "location",
            "local-network", "background-tasks", "\"", "\"why\"", "\\\"", "#", ";", "off", "approximate", "min-os", "30",
            "id", "com.example.a", "desktop", "mobile", "web", "apple", "unix", "tablet", "phone", "pc", "_x._tcp", "  ", "\t", "é", "\u0000", "package", "flatpak"
        ];
        Random random = new(15_4);
        for (int round = 0; round < 3000; round++)
        {
            StringBuilder text = new();
            int lines = random.Next(1, 6);
            for (int line = 0; line < lines; line++)
            {
                int words = random.Next(0, 7);
                for (int word = 0; word < words; word++)
                    text.Append(pieces[random.Next(pieces.Length)]).Append(random.Next(4) == 0 ? "" : " ");
                text.Append(random.Next(3) == 0 ? "\r\n" : "\n");
            }
            string source = text.ToString();
            FletProjectManifestResult result = Manifest(source);
            foreach (Diagnostic diagnostic in result.Diagnostics.Concat(result.Manifest?.Platforms.Warnings ?? []))
                Assert.InRange(diagnostic.Span.Start, 0, source.Length);
        }
    }

    // ---- Parser ------------------------------------------------------------------------------------------------

    [Fact]
    public void Parser_ReadsWhenPlatformAsStatementAndValue()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            var gap = when platform { ios => 12, _ => 4 }
            when platform {
                mobile => { print("p") }
                desktop, web => print("d")
            }
            """);
        Assert.Empty(tree.Diagnostics);
        WhenPlatformExpressionSyntax value = Assert.IsType<WhenPlatformExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]).Initializer);
        Assert.Equal(2, value.Arms.Count);
        Assert.NotNull(value.Arms[1].Wildcard);
        WhenPlatformStatementSyntax statement = Assert.IsType<WhenPlatformStatementSyntax>(tree.Root.Statements[1]);
        Assert.NotNull(statement.Arms[0].Body);
        Assert.Equal(["desktop", "web"], statement.Arms[1].Names.Select(name => name.Text));
    }

    [Fact]
    public void Parser_WhenStaysAName()
    {
        FletCompilationResult result = CompileMemory("var when = 3\nvar platform = 4\nprint(when + platform)\n", "linux",
            out string output);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal("7", output.Trim());
    }

    [Fact]
    public void Parser_ReadsPlatformNamesByPosition()
    {
        SyntaxTree tree = SyntaxTree.Parse("@platform(ios, native, web)\nfun f(): Int { return 1 }\n");
        Assert.Empty(tree.Diagnostics);
        AnnotationStatementSyntax annotation = Assert.IsType<AnnotationStatementSyntax>(tree.Root.Statements[0]);
        Assert.Equal(["ios", "native", "web"], annotation.Arguments.Select(argument => argument.NameToken.Text));
    }

    // ---- Blanking ----------------------------------------------------------------------------------------------

    [Fact]
    public void Blank_ARegionSpanningLines_BecomesACommentHoldingThem()
    {
        string text = "a\n@platform(ios)\nfun f() {\n  return 1 }\nb";
        int start = text.IndexOf('@');
        int end = text.IndexOf('}') + 1;
        string blanked = FletPlatformFile.Blank(text, [TextSpan.FromBounds(start, end)]);
        Assert.Equal(text.Length, blanked.Length);
        Assert.Equal(text.Count(c => c == '\n'), blanked.Count(c => c == '\n'));
        Assert.StartsWith("a\n/*", blanked, StringComparison.Ordinal);
        Assert.EndsWith("*/\nb", blanked, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_ARegionEndingWithALineBreak_BecomesBlanks_AndKeepsItsLinesThroughTheSourceText()
    {
        string text = "a\nfun f() {\n  return 1\n}\nb";
        int start = text.IndexOf('f');
        int end = text.IndexOf('}') + 1;
        string blanked = FletPlatformFile.Blank(text, [TextSpan.FromBounds(start, end)]);
        Assert.Equal(text.Length, blanked.Length);
        Assert.Equal("a\n" + new string(' ', end - start) + "\nb", blanked);
        SourceText original = SourceText.From(text, "f.flet");
        SourceText selected = SourceText.WithLinesOf(blanked, "f.flet", original);
        Assert.Equal(original.GetPosition(text.Length - 1), selected.GetPosition(text.Length - 1));
        Assert.Equal(5, selected.GetPosition(text.Length - 1).Line);
        Assert.Equal(6, selected.Append("\nzz").GetPosition(text.Length + 2).Line);
    }

    [Fact]
    public void Blank_DoesNotTurnASlashIntoALineComment()
    {
        string text = "x /\nyy\nzz";
        string blanked = FletPlatformFile.Blank(text, [TextSpan.FromBounds(3, text.Length)]);
        Assert.DoesNotContain("//", blanked, StringComparison.Ordinal);
        Assert.Equal(text.Length, blanked.Length);
    }

    [Fact]
    public void Blank_MergesOverlappingRegions()
    {
        string blanked = FletPlatformFile.Blank("abcdefgh", [new TextSpan(1, 3), new TextSpan(2, 4), new TextSpan(7, 1)]);
        Assert.Equal("a     g ", blanked);
    }

    // ---- Selection ---------------------------------------------------------------------------------------------

    private static FletCompilationResult CompileMemory(string source, string platform, out string output)
    {
        StringWriter writer = new();
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(writer), exposeGlobally: true)
            .Build();
        FletCompilationResult result = FletCompilation.Create(source, "<memory>").Compile(host);
        output = string.Empty;
        if (result.IsSuccess)
        {
            using FletVirtualMachine vm = new(result.Module!, host);
            Assert.True(vm.Execute().IsSuccess);
            output = writer.ToString().ReplaceLineEndings("\n");
        }
        return result;
    }

    [Theory]
    [InlineData("ios", "12\nmobile\n")]
    [InlineData("android", "8\nmobile\n")]
    [InlineData("linux", "4\ndesk\n")]
    [InlineData("web", "4\nweb\n")]
    public void Selection_KeepsTheDeclarationAndArmOfThePlatform(string platform, string expected)
    {
        const string source = """
            fun gap(): Int { return 4 }
            @platform(ios)
            fun gap(): Int { return 12 }
            @platform(android)
            fun gap(): Int { return 8 }

            fun kind(): String {
                return when platform {
                    mobile => "mobile"
                    desktop => "desk"
                    web => "web"
                }
            }
            print(gap())
            print(kind())
            """;
        FletCompilationResult result = CompileMemory(source, platform, out string output);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal(expected, output);
    }

    [Fact]
    public void Selection_NestedWhens_KeepTheirPlatformsArm()
    {
        const string source = """
            when platform {
                mobile => {
                    var shape = when platform { ios => "round", android => "square" }
                    print(shape)
                }
                _ => { print("none") }
            }
            """;
        CompileMemory(source, "ios", out string ios);
        CompileMemory(source, "android", out string android);
        CompileMemory(source, "linux", out string linux);
        Assert.Equal(("round\n", "square\n", "none\n"), (ios, android, linux));
    }

    [Theory]
    [InlineData("ios", "1\n")]
    [InlineData("linux", "2\n")]
    public void Selection_AValueSpanningLinesInsideACall_KeepsTheCallWhole(string platform, string expected)
    {
        const string source = """
            print(when platform {
                ios => 1
                _ => 2
            })
            var after: Int = 3
            """;
        FletCompilationResult result = CompileMemory(source, platform, out string output);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal(expected, output);
    }

    [Fact]
    public void Selection_AWhenNoTargetedProgramReaches_IsNotChecked()
    {
        // Targeted: linux only. The inner when covers no linux, but sits in an arm for phones.
        const string source = """
            when platform {
                mobile => { print(when platform { ios => 1, android => 2 }) }
                _ => { print(0) }
            }
            """;
        FletCompilationResult result = CompileMemory(source, "linux", out string output);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET4140");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal("0\n", output);
    }

    [Fact]
    public void Selection_KeepsTheLinesOfEverythingAfterARemovedDeclaration()
    {
        // The variant for ios spans four lines; on linux it is blanked, and the error two lines below it keeps its
        // line and column.
        const string source = """
            @platform(ios)
            fun gap(): Int {
                var a = 1
                return a
            }
            var x: Int = "text"
            """;
        FletCompilationResult result = CompileMemory(source, "linux", out _);
        Diagnostic error = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        Assert.Equal(6, error.Position.Line);
        Assert.Equal(14, error.Position.Column);
    }

    [Fact]
    public void Selection_AFileWithoutConstructs_IsReadAsBefore()
    {
        Assert.False(FletPlatformFile.MayHaveConstructs("var x = 1\nprint(x)\n"));
        Assert.True(FletPlatformFile.MayHaveConstructs("@platform(ios)\nfun f() {}\n"));
        Assert.True(FletPlatformFile.MayHaveConstructs("var x = when platform { _ => 1 }"));
    }

    [Fact]
    public void Selection_AbstractWithoutVariants_IsMissingOnEveryPlatform()
    {
        FletCompilationResult result = CompileMemory("abstract fun f(): Int\nprint(f())\n", "linux", out _);
        Diagnostic missing = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET4122", missing.Code);
        // The only targeted platform is the compilation's: no platform list.
        Assert.Empty(missing.Platforms);
    }

    [Fact]
    public void Selection_OverloadVariants_JoinTheirOverload()
    {
        const string source = """
            fun size(value: Int): Int { return 1 }
            fun size(value: String): Int { return 2 }
            @platform(linux)
            fun size(value: String): Int { return 20 }
            print(size(1))
            print(size("a"))
            """;
        FletCompilationResult result = CompileMemory(source, "linux", out string output);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal("1\n20\n", output);

        // One line replaced: the raw literal has the line endings of the checkout (CRLF on Windows).
        FletCompilationResult mismatch = CompileMemory(source.Replace("fun size(value: String): Int { return 20 }",
            "fun size(value: Bool): Int { return 20 }"), "linux", out _);
        Assert.Contains(mismatch.Diagnostics, diagnostic => diagnostic.Code == "FLET4125");
    }

    [Fact]
    public void Selection_TwoAnnotationsOnOneDeclaration_IsFLET4126()
    {
        FletCompilationResult result = CompileMemory(
            "@platform(ios)\n@platform(linux)\nfun f(): Int { return 1 }\nprint(f())\n", "linux", out _);
        Diagnostic twice = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLET4126");
        Assert.Equal(2, twice.Position.Line);
    }

    [Fact]
    public void Selection_PlatformOnAStatement_IsFLET4126()
    {
        FletCompilationResult result = CompileMemory("@platform(linux)\nprint(1)\n", "linux", out _);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET4126");
    }

    // ---- Per-platform files and §15.3 ---------------------------------------------------------------------------

    private static string ProjectFolder(params (string Path, string Content)[] files)
    {
        string directory = Directory.CreateTempSubdirectory("froglet-platform-files").FullName;
        foreach ((string path, string content) in files)
            File.WriteAllText(Path.Combine(directory, path), content);
        return directory;
    }

    private static FletCompilationResult CompileFolder(string directory, string entry, string platform, out string output)
    {
        StringWriter writer = new();
        FletHost host = PlatformConformanceTests.CreateHost(platform, writer);
        string path = Path.Combine(directory, entry);
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        output = string.Empty;
        if (result.IsSuccess)
        {
            using FletVirtualMachine vm = new(result.Module!, host);
            Assert.True(vm.Execute().IsSuccess);
            output = writer.ToString().ReplaceLineEndings("\n");
        }
        return result;
    }

    [Fact]
    public void Files_WithoutAPlatformsLine_TheWebAndNativeFilesOf15_3_CompileAsBefore()
    {
        string directory = ProjectFolder(
            ($"{FletProjectManifest.DefaultFileName}", "include std\n"),
            ("keys.flet", "export fun shortcut(): String { return \"Ctrl+S\" }\n"),
            ("keys.web.flet", "export fun shortcut(): String { return \"web\" }\nexport fun webOnly(): String { return \"w\" }\n"),
            ("keys.native.flet", "export fun shortcut(): String { return \"native\" }\n"),
            ("main.flet", "include keys;\nprint(shortcut())\n"));
        try
        {
            FletCompilationResult native = CompileFolder(directory, "main.flet", "linux", out string output);
            Assert.True(native.IsSuccess, string.Join("; ", native.Diagnostics));
            Assert.Empty(native.Diagnostics);
            Assert.Equal("native\n", output);
            FletCompilationResult web = CompileFolder(directory, "main.flet", "web", out string webOutput);
            Assert.True(web.IsSuccess, string.Join("; ", web.Diagnostics));
            Assert.Empty(web.Diagnostics);
            Assert.Equal("web\n", webOutput);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Files_AFileMayExportMoreThanTheContract_NeverLess()
    {
        string directory = ProjectFolder(
            ($"{FletProjectManifest.DefaultFileName}", "include std\nplatforms linux web\n"),
            ("keys.flet", "export fun shortcut(): String { return \"Ctrl+S\" }\n"),
            ("keys.web.flet", "export fun shortcut(): String { return \"web\" }\nexport fun webOnly(): String { return \"w\" }\n"),
            ("main.flet", "include keys;\nprint(shortcut())\n"));
        try
        {
            FletCompilationResult result = CompileFolder(directory, "main.flet", "linux", out _);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            File.WriteAllText(Path.Combine(directory, "keys.web.flet"), "export fun webOnly(): String { return \"w\" }\n");
            FletCompilationResult less = CompileFolder(directory, "main.flet", "linux", out _);
            Diagnostic missing = Assert.Single(less.Diagnostics);
            Assert.Equal("FLET4120", missing.Code);
            Assert.EndsWith("keys.web.flet", missing.FilePath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Files_TheCompilationPlatformsProgramStartsFromTheGivenFile_TheOthersFromTheirs()
    {
        string directory = ProjectFolder(
            ($"{FletProjectManifest.DefaultFileName}", "include std\nplatforms linux android\n"),
            ("main.flet", "print(\"base\")\n"),
            ("main.android.flet", "print(undefinedOnAndroid)\n"));
        try
        {
            // Compiled for linux from main.flet: the android program is main.android.flet, and its error is checked.
            FletCompilationResult result = CompileFolder(directory, "main.flet", "linux", out _);
            Diagnostic error = Assert.Single(result.Diagnostics);
            Assert.EndsWith("main.android.flet", error.FilePath);
            Assert.Equal(["android"], error.Platforms);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // ---- std.permissions ---------------------------------------------------------------------------------------

    [Fact]
    public void Permissions_AreGrantedOnTheDesktopVirtualMachine()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-permissions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"),
                "include std\nplatforms linux\ncapability microphone \"Notes.\"\n");
            string entry = Path.Combine(directory, "main.flet");
            File.WriteAllText(entry, """
                include std.permissions as permissions;
                print(permissions.status("microphone"))
                permissions.request("microphone", fun(status: String) { print("then " + status) })
                """);
            StringWriter output = new();
            FletHost host = PlatformConformanceTests.CreateHost("linux", output);
            FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            using (FletVirtualMachine vm = new(result.Module!, host))
                Assert.True(vm.Execute().IsSuccess);
            Assert.Equal("granted\nthen granted\n", output.ToString().ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // ---- The same programs on the VM, typed IL and native C ----------------------------------------------------

    private const string KernelSource = """
        abstract fun scale(): Int
        @platform(mobile)
        fun scale(): Int { return 3 }
        @platform(desktop)
        fun scale(): Int { return 2 }
        @platform(web)
        fun scale(): Int { return 1 }

        fun kernel(x: Int): Int {
            var offset = when platform {
                ios => 100
                android => 200
                _ => 0
            }
            return x * scale() + offset
        }
        """;

    [Theory]
    [InlineData("ios", "ok 121")]
    [InlineData("android", "ok 221")]
    [InlineData("windows", "ok 14")]
    [InlineData("web", "ok 7")]
    public void Differential_SelectedProgram_SameOnVmIlAndC(string platform, string expected)
    {
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation
            .Create(KernelSource + "\nvar unused = kernel(1)\n", "<memory>")
            .Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("; ", compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;

        Assert.Equal(expected, CBackendTests.RunOnVirtualMachine(module, 7));
        Assert.Equal(expected, CBackendTests.RunOnIl(module, 7));
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal(expected, CBackendTests.BuildAndRun(compiler, emitted, 7));
    }
}
