using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// FROGLET_SPEC.md §15.4.16: targets as a second selection axis. A program is selected for a (target, platform) pair;
/// <c>@target</c>, <c>when target</c> and a file's <c>target</c> header use the platform axis's rules, and both axes
/// combine on one declaration.
/// </summary>
public sealed class TargetAxisTests
{
    // ---- Names and pairs ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("native", "windows", "windows")]
    [InlineData("web", "linux", "web")]
    [InlineData("jvm", "linux", "jvm:linux")]
    [InlineData("jvm", "windows", "jvm:windows")]
    public void SlotOf_NamesThePair(string target, string platform, string slot)
    {
        Assert.Equal(slot, FletPlatforms.SlotOf(target, platform));
        Assert.Equal(target, FletPlatforms.TargetOfSlot(slot));
    }

    [Fact]
    public void Platforms_StandForTheirPairsOnEveryTarget()
    {
        Assert.True(FletPlatforms.Expand("windows").Contains("jvm:windows"));
        Assert.True(FletPlatforms.Expand("desktop").Contains("jvm:linux"));
        Assert.False(FletPlatforms.Expand("android").Contains("jvm:linux"));
        Assert.Equal("windows", FletPlatforms.Expand("windows").ToString());
        Assert.Equal("jvm:windows, jvm:macos, jvm:linux", FletPlatforms.ExpandTarget("jvm").ToString());
        Assert.Equal("windows, macos, linux, android, ios", FletPlatforms.ExpandTarget("native").ToString());
    }

    [Fact]
    public void BothAxes_TogetherAreMorePreciseThanEitherAlone()
    {
        FletPlatformSet jvm = FletPlatforms.ExpandTarget("jvm");
        FletPlatformSet linux = FletPlatforms.Expand("linux");
        FletPlatformSet both = jvm.Intersect(linux);
        Assert.Equal("jvm:linux", both.ToString());
        Assert.True(FletPlatforms.IsMorePrecise(both, jvm));
        Assert.True(FletPlatforms.IsMorePrecise(both, linux));
        Assert.False(FletPlatforms.IsMorePrecise(jvm, linux));
        Assert.False(FletPlatforms.IsMorePrecise(linux, jvm));
    }

    [Theory]
    [InlineData("java", "jvm")]
    [InlineData("c", "native")]
    [InlineData("jvn", "jvm")]
    public void UnknownTargets_AreToldTheNearest(string unknown, string expected) =>
        Assert.Contains($"'{expected}'", FletPlatforms.UnknownTargetMessage(unknown), StringComparison.Ordinal);

    [Fact]
    public void Host_ForJvm_SelectsTheJvmPairOfItsPlatform()
    {
        FletHost host = new FletHostBuilder().ForPlatform("linux").ForJvm().Build();
        Assert.Equal("jvm", host.Target);
        Assert.Equal("jvm:linux", host.Slot);
        Assert.Equal(FletBuildTarget.Native, host.BuildTarget);
        Assert.Equal("linux", new FletHostBuilder().ForPlatform("linux").Build().Slot);
    }

    // ---- Selection ---------------------------------------------------------------------------------------------

    private static FletCompilationResult Compile(string source, string platform, bool jvm, out string output)
    {
        StringWriter writer = new();
        FletHostBuilder builder = new FletHostBuilder().ForPlatform(platform);
        if (jvm)
            builder.ForJvm();
        FletHost host = builder.AddModule(new StandardFletModule(writer), exposeGlobally: true).Build();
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

    private const string Greeter = """
        abstract fun engine(): String

        @target(jvm)
        fun engine(): String { return "jvm" }

        @target(native)
        fun engine(): String { return "native" }

        @target(web)
        fun engine(): String { return "web" }

        @target(native) @platform(android)
        fun detail(): String { return "phone" }
        fun detail(): String { return "default" }

        var corner = when target {
            jvm => 3
            native, web => 4
        }
        print(engine())
        print(detail())
        print(corner)
        """;

    [Theory]
    [InlineData("linux", false, "native\ndefault\n4\n")]
    [InlineData("android", false, "native\nphone\n4\n")]
    [InlineData("linux", true, "jvm\ndefault\n3\n")]
    public void Selection_KeepsTheVariantAndArmOfThePair(string platform, bool jvm, string expected)
    {
        FletCompilationResult result = Compile(Greeter, platform, jvm, out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(expected, output);
    }

    [Fact]
    public void AnAbstractFunction_NeedsAnImplementationForTheJvm()
    {
        const string source = """
            abstract fun engine(): String

            @target(native)
            fun engine(): String { return "native" }

            print(engine())
            """;
        FletCompilationResult result = Compile(source, "linux", jvm: true, out _);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET4122" && diagnostic.Message.Contains("@target(jvm)", StringComparison.Ordinal));
        Assert.True(Compile(source, "linux", jvm: false, out _).IsSuccess);
    }

    [Fact]
    public void WhenTarget_MissingTheJvm_IsAnError()
    {
        const string source = """
            var x = when target {
                native => 1
            }
            print(x)
            """;
        Assert.Contains(Compile(source, "linux", jvm: true, out _).Diagnostics, diagnostic => diagnostic.Code == "FLET4140");
    }

    [Fact]
    public void UnknownTargetNames_AreFLET4101()
    {
        const string source = """
            @target(java)
            fun f(): Int { return 1 }
            print(1)
            """;
        Assert.Contains(Compile(source, "linux", jvm: false, out _).Diagnostics, diagnostic => diagnostic.Code == "FLET4101");
    }

    // ---- File headers ------------------------------------------------------------------------------------------

    [Fact]
    public void AFileWithAJvmHeader_IsOnlyInTheJvmProgram()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-target-headers").FullName;
        File.WriteAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName), "include std\ntargets vm, native, jvm\n");
        File.WriteAllText(Path.Combine(directory, "javaside.flet"), """
            target jvm

            export fun where(): String { return "jvm only" }
            """);
        File.WriteAllText(Path.Combine(directory, "main.flet"), """
            import javaside.{where};
            print(when target {
                jvm => where()
                _ => "elsewhere"
            })
            """);
        try
        {
            string entry = Path.Combine(directory, "main.flet");
            StringWriter nativeOut = new();
            FletHost native = new FletHostBuilder().ForPlatform("linux")
                .AddModule(new StandardFletModule(nativeOut), exposeGlobally: true).Build();
            FletCompilationResult nativeResult = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(native);
            Assert.True(nativeResult.IsSuccess, string.Join("\n", nativeResult.Diagnostics));
            using (FletVirtualMachine vm = new(nativeResult.Module!, native))
                Assert.True(vm.Execute().IsSuccess);
            Assert.Equal("elsewhere\n", nativeOut.ToString().ReplaceLineEndings("\n"));

            StringWriter jvmOut = new();
            FletHost jvm = new FletHostBuilder().ForPlatform("linux").ForJvm()
                .AddModule(new StandardFletModule(jvmOut), exposeGlobally: true).Build();
            FletCompilationResult jvmResult = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(jvm);
            Assert.True(jvmResult.IsSuccess, string.Join("\n", jvmResult.Diagnostics));
            using (FletVirtualMachine vm = new(jvmResult.Module!, jvm))
                Assert.True(vm.Execute().IsSuccess);
            Assert.Equal("jvm only\n", jvmOut.ToString().ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ADeclarationWiderThanItsFilesHeader_IsFLET4129()
    {
        const string source = """
            target jvm

            @target(native)
            fun f(): Int { return 1 }
            print(1)
            """;
        Assert.Contains(Compile(source, "linux", jvm: true, out _).Diagnostics, diagnostic => diagnostic.Code == "FLET4129");
    }

    [Fact]
    public void ManifestTargets_AcceptJvm()
    {
        Assert.Contains("jvm", FletProjectManifest.AllTargets);
    }
}
