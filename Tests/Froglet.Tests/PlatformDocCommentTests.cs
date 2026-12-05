using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Foreign;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.SystemFiles;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The values the platform APIs' doc comments show in their examples (FletPlatforms, FletForeignLanguages,
/// FletDeviceCapabilities, FletAppSettingsSchema, FletProjectPlatforms, FletSystemFiles, when platform), as written
/// there: an example that no longer holds fails here rather than misleading its reader.
/// </summary>
public sealed class PlatformDocCommentTests
{
    [Fact]
    public void FletPlatforms_AsItsExampleShows()
    {
        Assert.Equal("macos, ios", FletPlatforms.Expand("apple").ToString());
        Assert.True(FletPlatforms.Covers("unix", "android"));
        Assert.True(FletPlatforms.IsMorePrecise(FletPlatforms.Expand("apple"), FletPlatforms.Expand("unix")));
        Assert.Equal("macos", FletPlatforms.Suggest("macOS"));

        string folder = Directory.CreateTempSubdirectory("froglet-resolve").FullName;
        try
        {
            string module = Path.Combine(folder, "greeter.flet");
            File.WriteAllText(module, "");
            Assert.Equal(module, FletPlatforms.ResolveSourceFile(module, "android"));
            File.WriteAllText(Path.Combine(folder, "greeter.android.flet"), "");
            Assert.Equal(Path.Combine(folder, "greeter.android.flet"), FletPlatforms.ResolveSourceFile(module, "android"));
            Assert.Equal(module, FletPlatforms.ResolveSourceFile(module, "ios"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void FletForeignLanguages_AsItsExampleShows()
    {
        Assert.True(FletForeignLanguages.TryParse("kotlin:dev.example.Haptics", out string language, out string owner));
        Assert.Equal(("kotlin", "dev.example.Haptics"), (language, owner));
        Assert.Equal("fletkt_dev_example_Haptics_vibrate", FletForeignLanguages.GlueSymbol("kotlin", "dev.example.Haptics", "vibrate"));
        Assert.Equal("fletsw_Haptics_vibrate", FletForeignLanguages.GlueSymbol("swift", "Haptics", "vibrate"));
        Assert.Equal("I", FletForeignLanguages.JniSignature(FletExternScalar.Int32));
    }

    [Fact]
    public void FletDeviceCapabilitiesAndSettings_AsTheirExamplesShow()
    {
        Assert.Equal("the device's position while the app is in use", FletDeviceCapabilities.Find("location")!.Summary);
        Assert.Equal(["approximate"], FletDeviceCapabilities.Find("location")!.Options);
        Assert.Equal("macos, ios", FletDeviceCapabilities.Find("camera")!.ReasonShownOn.ToString());
        Assert.Equal(["location-background", "location"], FletDeviceCapabilities.Implied("location-background"));

        Assert.Equal("30", FletAppSettingsSchema.Find("android", "min-os")!.Default);
        Assert.Equal(1, FletAppSettingsSchema.FirstWrongWord(FletAppSettingsSchema.Find("ios", "devices")!, ["phone", "watch"]));
        Assert.Equal(["ios", "android", "macos", "windows"], FletAppSettingsSchema.OwnersOf("min-os"));
    }

    [Fact]
    public void FletProjectPlatforms_AsItsExampleShows()
    {
        FletProjectPlatforms platforms = Manifest("""
            name tour
            version 1.0.0
            platforms desktop mobile
            capability location "Shows the weather where you are."
            app id dev.froglet.platformtour
            android min-os 30
            """).Platforms;
        Assert.Equal("windows, macos, linux, android, ios", platforms.Targeted.ToString());
        Assert.Equal(("location", "Shows the weather where you are."), (platforms.Capabilities[0].Name, platforms.Capabilities[0].Reason));
        Assert.Equal(("app", "id"), (platforms.Settings[0].Owner, platforms.Settings[0].Key));
        Assert.Equal(["dev.froglet.platformtour"], platforms.Settings[0].Words);
        Assert.Equal(("android", "min-os"), (platforms.Settings[1].Owner, platforms.Settings[1].Key));
        Assert.Equal(["30"], platforms.Settings[1].Words);
    }

    [Fact]
    public void FletSystemFiles_AsItsExampleShows()
    {
        FletProjectManifest manifest = Manifest("""
            name notes
            version 1.0.0
            platforms mobile
            app id dev.example.notes
            capability camera "Photograph pages."
            """);
        FletSystemFilesResult ios = FletSystemFiles.Generate(manifest, "ios", null);
        Assert.True(ios.IsSuccess, string.Join("; ", ios.Diagnostics));
        Assert.Equal(["App.entitlements", "Info.plist"], ios.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
        string plist = ios.Files.Single(file => file.Path == "Info.plist").Content;
        Assert.Contains("<key>CFBundleIdentifier</key>\n    <string>dev.example.notes</string>", plist.ReplaceLineEndings("\n"));
        Assert.Contains("<key>NSCameraUsageDescription</key>\n    <string>Photograph pages.</string>", plist.ReplaceLineEndings("\n"));

        FletSystemFilesResult android = FletSystemFiles.Generate(manifest, "android", null);
        Assert.True(android.IsSuccess, string.Join("; ", android.Diagnostics));
        string xml = Assert.Single(android.Files, file => file.Path == "AndroidManifest.xml").Content;
        Assert.Contains("package=\"dev.example.notes\"", xml);
        Assert.Contains("<uses-permission android:name=\"android.permission.CAMERA\" />", xml);
    }

    [Theory]
    [InlineData("android", "Linux")]
    [InlineData("linux", "Linux")]
    [InlineData("macos", "XNU")]
    [InlineData("ios", "XNU")]
    [InlineData("windows", "NT")]
    public void WhenPlatform_AsItsExampleShows(string platform, string printed)
    {
        const string source = """
            var kernel = when platform {
                apple => "XNU"
                linux, android => "Linux"
                windows => "NT"
            }
            print(kernel)
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        Assert.Equal(platform, host.Platform);
        FletCompilationResult result = FletCompilation.Create(source, "kernel.flet").Compile(host);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        using (FletVirtualMachine vm = new(result.Module!, host))
            Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(printed + "\n", output.ToString().ReplaceLineEndings("\n"));
    }

    private static FletProjectManifest Manifest(string text)
    {
        FletProjectManifestResult manifest = FletProjectManifest.Parse(text.ReplaceLineEndings("\n") + "\n");
        Assert.True(manifest.IsSuccess, string.Join("; ", manifest.Diagnostics));
        return manifest.Manifest!;
    }
}
