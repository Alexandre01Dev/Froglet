using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The allocator of native builds (Docs/froglet/memory.md): <c>allocator = auto|malloc|mimalloc</c> in the manifest, in
/// both formats, with FLET1530 for anything else; and <see cref="FletCMimalloc.Choose"/>, which puts <c>--malloc</c>
/// before <c>FROGLET_MIMALLOC</c> before the manifest, and gives mimalloc to a Windows executable only under <c>auto</c>.
/// </summary>
public sealed class NativeAllocatorTests
{
    [Theory]
    [InlineData("include std", FletNativeAllocator.Auto)]
    [InlineData("allocator auto", FletNativeAllocator.Auto)]
    [InlineData("allocator malloc", FletNativeAllocator.Malloc)]
    [InlineData("allocator mimalloc;", FletNativeAllocator.Mimalloc)]
    [InlineData("project demo {\n}", FletNativeAllocator.Auto)]
    [InlineData("project demo {\n    allocator = auto\n}", FletNativeAllocator.Auto)]
    [InlineData("project demo {\n    allocator = malloc\n}", FletNativeAllocator.Malloc)]
    [InlineData("project demo {\n    allocator = mimalloc\n}", FletNativeAllocator.Mimalloc)]
    public void TheManifestNamesTheAllocatorInBothFormats(string text, FletNativeAllocator expected)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.Equal(expected, result.Manifest!.Allocator);
    }

    [Theory]
    [InlineData("allocator jemalloc", "'jemalloc' is not an allocator")]
    [InlineData("allocator system", "'system' is not an allocator")]
    [InlineData("allocator", "No allocator is named")]
    [InlineData("allocator malloc mimalloc", "'malloc mimalloc' is not an allocator")]
    [InlineData("allocator Mimalloc", "'Mimalloc' is not an allocator")]
    [InlineData("allocator malloc\nallocator mimalloc", "already declares an allocator")]
    [InlineData("allocator malloc\nallocator jemalloc", "already declares an allocator")]
    [InlineData("project demo {\n    allocator = jemalloc\n}", "'jemalloc' is not an allocator")]
    [InlineData("project demo {\n    allocator = malloc\n    allocator = malloc\n}", "already declares an allocator")]
    public void AnythingElseIsFlet1527(string text, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, candidate => candidate.Severity == FletDiagnosticSeverity.Error);
        Assert.Equal("FLET1530", diagnostic.Code);
        Assert.Contains(message, diagnostic.Message);
        if (!message.StartsWith("already", StringComparison.Ordinal))
            Assert.Contains("auto, malloc or mimalloc", diagnostic.Message);
    }

    [Fact]
    public void TheBlockTakesANameQuotedOrNotButNotANumberOrAList()
    {
        // As edition = strict: a name, which a string also spells; any other shape is FLET1524.
        FletProjectManifestResult quoted = FletProjectManifest.Parse("project demo {\n    allocator = \"mimalloc\"\n}");
        Assert.True(quoted.IsSuccess);
        Assert.Equal(FletNativeAllocator.Mimalloc, quoted.Manifest!.Allocator);
        foreach (string value in (string[])["1", "[mimalloc]"])
        {
            FletProjectManifestResult result = FletProjectManifest.Parse($"project demo {{\n    allocator = {value}\n}}");
            Assert.False(result.IsSuccess);
            Assert.Contains(result.Diagnostics, diagnostic =>
                diagnostic.Code == "FLET1524" && diagnostic.Message == "Expected a name for allocator.");
        }
        // The line format's spelling inside the block says how the block writes it.
        FletProjectManifestResult statement = FletProjectManifest.Parse("project demo {\n    allocator mimalloc\n}");
        Assert.Contains(statement.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1524" && diagnostic.Message == "Expected allocator = mimalloc.");
    }

    [Fact]
    public void MigrationWritesTheLineAsABlockProperty()
    {
        FletManifestMigrationResult result = FletManifestMigration.Migrate("include std\nallocator mimalloc  # faster\n");
        Assert.True(result.IsSuccess, result.Error);
        Assert.Contains("allocator = mimalloc  // faster", result.Text!.ReplaceLineEndings("\n"));
        FletProjectManifestResult migrated = FletProjectManifest.Parse(result.Text!);
        Assert.True(migrated.IsSuccess);
        Assert.Equal(FletNativeAllocator.Mimalloc, migrated.Manifest!.Allocator);
    }

    [Fact]
    public void TheFingerprintTellsAllocatorsApart()
    {
        string malloc = FletManifestMigration.Fingerprint(FletProjectManifest.Parse("allocator malloc").Manifest!);
        Assert.Contains("\nallocator: Malloc\n", malloc);
        Assert.NotEqual(malloc, FletManifestMigration.Fingerprint(FletProjectManifest.Parse("allocator mimalloc").Manifest!));
    }

    [Theory]
    // auto: mimalloc for an executable built for Windows, and nothing else.
    [InlineData(null, null, FletNativeAllocator.Auto, FletNativeArtifact.Executable, true, FletNativeAllocator.Mimalloc, "auto")]
    [InlineData(null, null, FletNativeAllocator.Auto, FletNativeArtifact.Executable, false, FletNativeAllocator.Malloc, "auto")]
    [InlineData(null, null, FletNativeAllocator.Auto, FletNativeArtifact.Library, true, FletNativeAllocator.Malloc, "auto")]
    [InlineData(null, null, FletNativeAllocator.Auto, FletNativeArtifact.Library, false, FletNativeAllocator.Malloc, "auto")]
    // The manifest, when it names one.
    [InlineData(null, null, FletNativeAllocator.Malloc, FletNativeArtifact.Executable, true, FletNativeAllocator.Malloc, "project.pad")]
    [InlineData(null, null, FletNativeAllocator.Mimalloc, FletNativeArtifact.Library, false, FletNativeAllocator.Mimalloc, "project.pad")]
    // FROGLET_MIMALLOC before the manifest; any other value of it says nothing.
    [InlineData(null, "1", FletNativeAllocator.Malloc, FletNativeArtifact.Library, false, FletNativeAllocator.Mimalloc, "FROGLET_MIMALLOC=1")]
    [InlineData(null, "0", FletNativeAllocator.Mimalloc, FletNativeArtifact.Executable, true, FletNativeAllocator.Malloc, "FROGLET_MIMALLOC=0")]
    [InlineData(null, "0", FletNativeAllocator.Auto, FletNativeArtifact.Executable, true, FletNativeAllocator.Malloc, "FROGLET_MIMALLOC=0")]
    [InlineData(null, "", FletNativeAllocator.Mimalloc, FletNativeArtifact.Library, false, FletNativeAllocator.Mimalloc, "project.pad")]
    [InlineData(null, "yes", FletNativeAllocator.Auto, FletNativeArtifact.Executable, true, FletNativeAllocator.Mimalloc, "auto")]
    // --malloc before everything; system is malloc's old name.
    [InlineData("malloc", "1", FletNativeAllocator.Mimalloc, FletNativeArtifact.Executable, true, FletNativeAllocator.Malloc, "--malloc")]
    [InlineData("system", null, FletNativeAllocator.Auto, FletNativeArtifact.Executable, true, FletNativeAllocator.Malloc, "--malloc")]
    [InlineData("mimalloc", "0", FletNativeAllocator.Malloc, FletNativeArtifact.Library, false, FletNativeAllocator.Mimalloc, "--malloc")]
    public void TheFirstThatSpeaksWins(string? commandLine, string? environment, FletNativeAllocator manifest,
        FletNativeArtifact artifact, bool windows, FletNativeAllocator expected, string source)
    {
        FletAllocatorChoice choice = FletCMimalloc.Choose(commandLine, environment, manifest, artifact, windows,
            mimallocAvailable: true);
        Assert.Null(choice.Error);
        Assert.Equal(expected, choice.Allocator);
        Assert.Equal(source, choice.Source);
        Assert.Equal(expected == FletNativeAllocator.Mimalloc, choice.UsesMimalloc);
    }

    [Fact]
    public void AutoFallsBackToMallocWithoutMimallocsSources()
    {
        FletAllocatorChoice choice = FletCMimalloc.Choose(null, null, FletNativeAllocator.Auto, FletNativeArtifact.Executable,
            windowsTarget: true, mimallocAvailable: false);
        Assert.Null(choice.Error);
        Assert.Equal(FletNativeAllocator.Malloc, choice.Allocator);
        Assert.False(choice.UsesMimalloc);
    }

    [Theory]
    [InlineData("mimalloc", null, FletNativeAllocator.Auto, "--malloc: mimalloc's sources were not found")]
    [InlineData(null, "1", FletNativeAllocator.Auto, "FROGLET_MIMALLOC=1: mimalloc's sources were not found")]
    [InlineData(null, null, FletNativeAllocator.Mimalloc, "allocator = mimalloc: mimalloc's sources were not found")]
    public void MimallocAskedForWithoutItsSourcesIsAnError(string? commandLine, string? environment,
        FletNativeAllocator manifest, string message)
    {
        FletAllocatorChoice choice = FletCMimalloc.Choose(commandLine, environment, manifest, FletNativeArtifact.Executable,
            windowsTarget: true, mimallocAvailable: false);
        Assert.NotNull(choice.Error);
        Assert.StartsWith(message, choice.Error);
        Assert.EndsWith("(beside frog in mimalloc/, in FROGLET_MIMALLOC_DIR, or in the repository's ThirdParty/mimalloc).",
            choice.Error);
        Assert.False(choice.UsesMimalloc);
    }

    [Theory]
    [InlineData("jemalloc")]
    [InlineData("auto")]
    [InlineData("")]
    [InlineData("MIMALLOC")]
    public void AnUnknownCommandLineValueIsAnError(string value)
    {
        FletAllocatorChoice choice = FletCMimalloc.Choose(value, "1", FletNativeAllocator.Mimalloc,
            FletNativeArtifact.Executable, windowsTarget: true, mimallocAvailable: true);
        Assert.Equal($"--malloc '{value}' is not an allocator: malloc or mimalloc.", choice.Error);
        Assert.Equal("--malloc", choice.Source);
        Assert.False(choice.UsesMimalloc);
    }

    [Theory]
    [InlineData("x86_64-w64-mingw32", true)]
    [InlineData("x86_64-w64-windows-gnu", true)]
    [InlineData("aarch64-pc-windows-msvc", true)]
    [InlineData("x86_64-pc-cygwin", true)]
    [InlineData("x86_64-linux-gnu", false)]
    [InlineData("aarch64-linux-android", false)]
    [InlineData("arm64-apple-darwin24.0.0", false)]
    [InlineData("wasm32-unknown-emscripten", false)]
    public void TheTargetTripleSaysWhetherTheBuildIsForWindows(string triple, bool windows) =>
        Assert.Equal(windows, FletCMimalloc.IsWindowsTarget(triple));

    [Fact]
    public void WithoutATripleTheHostDecides() =>
        Assert.Equal(OperatingSystem.IsWindows(), FletCMimalloc.IsWindowsTarget(null));

    [Theory]
    [InlineData("auto", FletNativeAllocator.Auto)]
    [InlineData("malloc", FletNativeAllocator.Malloc)]
    [InlineData("mimalloc", FletNativeAllocator.Mimalloc)]
    [InlineData("system", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheManifestSpellsThreeValues(string? value, FletNativeAllocator? expected) =>
        Assert.Equal(expected, FletCMimalloc.ParseManifestValue(value));

    [Theory]
    [InlineData("include std", FletNativeHybrid.Off)]
    [InlineData("hybrid off", FletNativeHybrid.Off)]
    [InlineData("hybrid on", FletNativeHybrid.On)]
    [InlineData("hybrid llvm", FletNativeHybrid.Llvm)]
    [InlineData("project demo {\n    hybrid = on\n}", FletNativeHybrid.On)]
    [InlineData("project demo {\n    include std\n    hybrid = llvm\n}", FletNativeHybrid.Llvm)]
    public void TheManifestNamesTheHybridModeInBothFormats(string text, FletNativeHybrid expected)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.Equal(expected, result.Manifest!.Hybrid);
    }

    [Theory]
    [InlineData("hybrid jit", "'jit' is not a hybrid mode")]
    [InlineData("hybrid", "No hybrid mode is named")]
    [InlineData("hybrid on llvm", "'on llvm' is not a hybrid mode")]
    [InlineData("hybrid on\nhybrid llvm", "already declares its hybrid mode")]
    [InlineData("project demo {\n    hybrid = LLVM\n}", "'LLVM' is not a hybrid mode")]
    public void AnyOtherHybridModeIsFlet1532(string text, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, candidate => candidate.Severity == FletDiagnosticSeverity.Error);
        Assert.Equal("FLET1532", diagnostic.Code);
        Assert.Contains(message, diagnostic.Message);
    }

    [Fact]
    public void TheFingerprintTellsHybridModesApart() =>
        Assert.NotEqual(FletManifestMigration.Fingerprint(FletProjectManifest.Parse("hybrid on").Manifest!),
            FletManifestMigration.Fingerprint(FletProjectManifest.Parse("hybrid llvm").Manifest!));
}
