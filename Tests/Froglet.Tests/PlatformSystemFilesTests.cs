using System.Text;
using System.Xml.Linq;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.SystemFiles;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The systems' own files (FROGLET_SPEC.md §15.4.9): what each manifest line and capability becomes, and the fragments
/// of <c>platforms/&lt;platform&gt;/</c> merged over them (FLET4220 to FLET4223). The fragment readers take untrusted
/// input, so they also get seeded random and hostile inputs: no exception escapes, no DTD is expanded, depth and size
/// are bounded.
/// </summary>
public sealed class PlatformSystemFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("froglet-system-files").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FletProjectManifest Project(string manifest, params (string Path, string Content)[] files)
    {
        string path = Path.Combine(_root, $"{FletProjectManifest.DefaultFileName}");
        System.IO.File.WriteAllText(path, manifest);
        foreach ((string file, string content) in files)
        {
            string full = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            System.IO.File.WriteAllText(full, content);
        }
        FletProjectManifestResult result = FletProjectManifest.Parse(manifest, path);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Manifest!;
    }

    private FletSystemFilesResult Generate(FletProjectManifest manifest, string platform) =>
        FletSystemFiles.Generate(manifest, platform, _root);

    private static string File(FletSystemFilesResult result, string path) =>
        result.Files.Single(file => file.Path == path).Content;

    private const string Notes = "name notes\nversion 2.5.7\napp id com.example.notes\n";

    // ---- Identity and settings ---------------------------------------------------------------------------------

    [Fact]
    public void Identity_DefaultsFollowTheSpecTable()
    {
        FletAppIdentity identity = FletAppIdentity.Of(Project("name notes\nversion 2.5.7\nplatforms ios\n"));
        Assert.Equal(("notes", "notes", "2.5.7", "2005007"), (identity.Name, identity.Title, identity.Version, identity.Build));
        Assert.Null(identity.Id);
        Assert.Equal("2.5.7.0", identity.FourPartVersion);
        FletAppIdentity set = FletAppIdentity.Of(Project(Notes + "platforms ios\napp title \"My Notes\"\napp build 42\n"));
        Assert.Equal(("com.example.notes", "My Notes", "42"), (set.Id, set.Title, set.Build));
    }

    [Theory]
    [InlineData("ios")]
    [InlineData("android")]
    [InlineData("macos")]
    [InlineData("windows")]
    [InlineData("linux")]
    public void WithoutAnAppId_PackagingIsFLET4214AtThePlatformsWord(string platform)
    {
        FletSystemFilesResult result = Generate(Project($"name notes\nplatforms {platform}\n"), platform);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(("FLET4214", 2, 1), (diagnostic.Code, diagnostic.Position.Line, diagnostic.Position.Column));
        Assert.Empty(result.Files);
        Assert.True(Generate(Project("name notes\nplatforms web\n"), "web").IsSuccess);
    }

    [Fact]
    public void Msix_NeedsAPublisher()
    {
        Assert.Contains(Generate(Project(Notes + "platforms windows\nwindows package msix\n"), "windows").Diagnostics,
            diagnostic => diagnostic.Code == "FLET4214");
        FletSystemFilesResult msix = Generate(Project(Notes +
            "platforms windows\nwindows package msix\nwindows publisher \"CN=Example\"\ncapability camera\ncapability contacts\n"),
            "windows");
        Assert.True(msix.IsSuccess, string.Join("; ", msix.Diagnostics));
        XDocument appx = XDocument.Parse(File(msix, "AppxManifest.xml"));
        XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        Assert.Equal("CN=Example", (string?)appx.Root!.Element(foundation + "Identity")!.Attribute("Publisher"));
        Assert.Equal("2.5.7.0", (string?)appx.Root!.Element(foundation + "Identity")!.Attribute("Version"));
        string capabilities = appx.Root.Element(foundation + "Capabilities")!.ToString();
        Assert.Contains("webcam", capabilities);
        Assert.Contains("contacts", capabilities);
        Assert.DoesNotContain(msix.Files, file => file.Path == "app.manifest");
    }

    [Fact]
    public void WindowsExe_AlwaysDeclaresCommonControls6_AndTheSettingsLines()
    {
        string manifest = File(Generate(Project(Notes + "platforms windows\nwindows dpi system\nwindows long-paths off\n"),
            "windows"), "app.manifest");
        Assert.Contains("Microsoft.Windows.Common-Controls", manifest);
        Assert.Contains("version=\"6.0.0.0\"", manifest);
        Assert.Contains("asInvoker", manifest);
        Assert.Contains(">system<", manifest);
        Assert.DoesNotContain("longPathAware", manifest);
        Assert.Contains("UTF-8", manifest);
    }

    [Fact]
    public void Android_PermissionsFollowTheCapabilities()
    {
        string manifest = File(Generate(Project(Notes +
            "platforms android\nandroid target-sdk 37\nandroid backup on\ncapability location-background\n" +
            "capability photos\ncapability local-network\ncapability background-audio\napp scheme notes\n" +
            "app link https://notes.example.com/open\n"), "android"), "AndroidManifest.xml");
        foreach (string permission in new[] { "ACCESS_COARSE_LOCATION", "ACCESS_FINE_LOCATION", "ACCESS_BACKGROUND_LOCATION",
                     "READ_MEDIA_IMAGES", "READ_MEDIA_VISUAL_USER_SELECTED", "INTERNET", "ACCESS_LOCAL_NETWORK",
                     "FOREGROUND_SERVICE_MEDIA_PLAYBACK" })
            Assert.Contains("android.permission." + permission + "\"", manifest);
        Assert.Contains("android:maxSdkVersion=\"32\"", manifest);
        Assert.Contains("android:allowBackup=\"true\"", manifest);
        Assert.Contains("android:scheme=\"notes\"", manifest);
        Assert.Contains("android:host=\"notes.example.com\"", manifest);
        Assert.Contains("android:autoVerify=\"true\"", manifest);
        Assert.Contains("android:targetSdkVersion=\"37\"", manifest);

        string old = File(Generate(Project(Notes + "platforms android\ncapability local-network\n"), "android"), "AndroidManifest.xml");
        Assert.DoesNotContain("ACCESS_LOCAL_NETWORK", old);
    }

    [Fact]
    public void Apple_UsageDescriptionsAndEntitlements()
    {
        FletProjectManifest manifest = Project(Notes +
            "platforms ios macos\nmacos sandbox on\nmacos category public.app-category.productivity\n" +
            "capability microphone \"Voice notes.\"\ncapability push development\n" +
            "capability background-tasks com.example.notes.refresh\ncapability location-background \"Trips.\"\n" +
            "app link https://notes.example.com/a\n");
        FletSystemFilesResult ios = Generate(manifest, "ios");
        string plist = File(ios, "Info.plist");
        Assert.Contains("<string>Voice notes.</string>", plist);
        Assert.Contains("NSLocationAlwaysAndWhenInUseUsageDescription", plist);
        Assert.Contains("<string>remote-notification</string>", plist);
        Assert.Contains("<string>com.example.notes.refresh</string>", plist);
        string entitlements = File(ios, "App.entitlements");
        Assert.Contains("<key>aps-environment</key>", entitlements);
        Assert.Contains("<string>development</string>", entitlements);
        Assert.Contains("applinks:notes.example.com", entitlements);

        FletSystemFilesResult mac = Generate(manifest, "macos");
        Assert.Contains("LSApplicationCategoryType", File(mac, "Info.plist"));
        Assert.Contains("NSLocationUsageDescription", File(mac, "Info.plist"));
        string macEntitlements = File(mac, "App.entitlements");
        Assert.Contains("com.apple.security.app-sandbox", macEntitlements);
        Assert.Contains("com.apple.security.device.audio-input", macEntitlements);
        Assert.Contains("com.apple.security.device.microphone", macEntitlements);
        Assert.Contains("com.apple.developer.aps-environment", macEntitlements);
    }

    [Fact]
    public void Linux_DesktopEntryMetainfoAndFlatpak()
    {
        FletSystemFilesResult result = Generate(Project(Notes +
            "platforms linux\nlinux package flatpak\nlinux categories Office Utility\ncapability microphone\n" +
            "capability bluetooth\n"), "linux");
        string desktop = File(result, "com.example.notes.desktop");
        Assert.Contains("Categories=Office;Utility;\n", desktop);
        Assert.Contains("Exec=notes\n", desktop);
        string flatpak = File(result, "com.example.notes.yml");
        Assert.Contains("  - --socket=pulseaudio\n", flatpak);
        Assert.Contains("  - --allow=bluetooth\n", flatpak);
        Assert.Contains("runtime: org.freedesktop.Platform\n", flatpak);
        Assert.Contains("<id>com.example.notes</id>", File(result, "com.example.notes.metainfo.xml"));
        Assert.DoesNotContain(Generate(Project(Notes + "platforms linux\n"), "linux").Files,
            file => file.Path.EndsWith(".yml", StringComparison.Ordinal));
    }

    [Fact]
    public void SameInputs_SameBytes()
    {
        FletProjectManifest manifest = Project(Notes + "platforms ios android\ncapability camera \"Why.\"\n");
        foreach (string platform in new[] { "ios", "android" })
        {
            string[] first = Generate(manifest, platform).Files.Select(file => file.Content).ToArray();
            string[] second = Generate(manifest, platform).Files.Select(file => file.Content).ToArray();
            Assert.Equal(first, second);
        }
    }

    // ---- Fragments ---------------------------------------------------------------------------------------------

    private const string PlistHead = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
        "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n";

    [Fact]
    public void PlistFragment_MergesKeyByKey_AndWarnsWhenItReplacesALinesValue()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms ios\ncapability camera \"Why.\"\n",
            ("platforms/ios/Info.plist", PlistHead + """
                <plist version="1.0">
                <dict>
                  <key>UIApplicationSceneManifest</key><dict><key>UIApplicationSupportsMultipleScenes</key><true/></dict>
                  <key>CFBundleIdentifier</key><string>com.other.id</string>
                  <key>NSCameraUsageDescription</key><string>Other reason.</string>
                </dict>
                </plist>
                """)), "ios");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        string plist = File(result, "Info.plist");
        Assert.Contains("UIApplicationSupportsMultipleScenes", plist);
        Assert.Contains("com.other.id", plist);
        Diagnostic[] warnings = result.Diagnostics.Where(diagnostic => diagnostic.Code == "FLET4222").ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.All(warnings, warning => Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity));
        Assert.Equal(6, warnings[0].Position.Line);
        Assert.Contains("app id", warnings[0].Message);
    }

    [Fact]
    public void AndroidFragment_AddsAndMerges_ButCannotRemoveWhatACapabilityNeeds()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms android\ncapability camera\ncapability notifications\n",
            ("platforms/android/AndroidManifest.xml", """
                <manifest xmlns:android="http://schemas.android.com/apk/res/android"
                          xmlns:tools="http://schemas.android.com/tools">
                  <uses-permission android:name="android.permission.VIBRATE"/>
                  <uses-permission android:name="android.permission.POST_NOTIFICATIONS" tools:node="remove"/>
                  <uses-permission android:name="android.permission.CAMERA" tools:node="remove"/>
                  <application android:theme="@style/App">
                    <service android:name=".Player" android:foregroundServiceType="mediaPlayback"/>
                  </application>
                </manifest>
                """)), "android");
        Diagnostic[] removals = result.Diagnostics.Where(diagnostic => diagnostic.Code == "FLET4223").ToArray();
        Assert.Equal(2, removals.Length);
        Assert.Equal([4, 5], removals.Select(removal => removal.Position.Line));
        Assert.False(result.IsSuccess);
        string manifest = File(result, "AndroidManifest.xml");
        Assert.Contains("android.permission.VIBRATE", manifest);
        Assert.Contains("android.permission.CAMERA", manifest);
        Assert.Contains("@style/App", manifest);
        Assert.Contains(".Player", manifest);
        Assert.True(manifest.TrimEnd().EndsWith("</application>\n</manifest>", StringComparison.Ordinal) ||
                    manifest.Contains("</application>\n</manifest>", StringComparison.Ordinal));
    }

    [Fact]
    public void AndroidFragment_RemovesWhatNoCapabilityNeeds()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms android\ncapability bluetooth\n",
            ("platforms/android/AndroidManifest.xml", """
                <manifest xmlns:android="http://schemas.android.com/apk/res/android" xmlns:tools="http://schemas.android.com/tools">
                  <uses-permission android:name="android.permission.BLUETOOTH_ADMIN" tools:node="remove"/>
                </manifest>
                """)), "android");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.DoesNotContain("BLUETOOTH_ADMIN", File(result, "AndroidManifest.xml"));
    }

    [Fact]
    public void UnknownFragment_IsFLET4220_AndFoldersAreCopied()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms android\n",
            ("platforms/android/strings.xml", "<resources/>"),
            ("platforms/android/res/values/strings.xml", "<resources/>"),
            ("platforms/android/files/readme.txt", "hello")), "android");
        Diagnostic unknown = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET4220", unknown.Code);
        Assert.EndsWith("strings.xml", unknown.FilePath);
        Assert.Contains(result.Files, file => file.Path == "res/values/strings.xml" && file.SourcePath is not null);
        Assert.Contains(result.Files, file => file.Path == "files/readme.txt");
    }

    [Theory]
    [InlineData("platforms/ios/Info.plist", "ios", "<plist><dict><key>A</key></dict></plist>", 1)]
    [InlineData("platforms/ios/Info.plist", "ios", "<plist>\n<dict>\n<key>A</key><string>x</dict></plist>", 3)]
    [InlineData("platforms/ios/Info.plist", "ios", "<plist><array/></plist>", 1)]
    [InlineData("platforms/android/AndroidManifest.xml", "android", "<manifest>\n<a>\n</manifest>", 3)]
    [InlineData("platforms/linux/app.desktop", "linux", "[Desktop Entry]\nName=x\nno equals here\n", 3)]
    [InlineData("platforms/linux/app.desktop", "linux", "Name=before any group\n", 1)]
    [InlineData("platforms/linux/flatpak.yml", "linux", "finish-args:\n  - --share=network\nmodules:\n  - name: x\n", 3)]
    public void MalformedFragment_IsFLET4221AtTheLineOfTheFault(string path, string platform, string content, int line)
    {
        string manifest = Notes + $"platforms {platform}\n" + (platform == "linux" ? "linux package flatpak\n" : "");
        FletSystemFilesResult result = Generate(Project(manifest, (path, content)), platform);
        Diagnostic fault = Assert.Single(result.Diagnostics);
        Assert.Equal(("FLET4221", line), (fault.Code, fault.Position.Line));
    }

    [Fact]
    public void LinuxFragments_MergeDesktopKeysAndFinishArgs()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms linux\nlinux package flatpak\n",
            ("platforms/linux/app.desktop", "[Desktop Entry]\nKeywords=notes;todo;\nTerminal=true\n[Other]\nX=1\n"),
            ("platforms/linux/flatpak.yml", "# extra\nfinish-args:\n  - --filesystem=xdg-documents\n  - \"--share=ipc\"\nsdk: org.example.Sdk\n")),
            "linux");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        string desktop = File(result, "com.example.notes.desktop");
        Assert.Contains("Keywords=notes;todo;", desktop);
        Assert.Contains("Terminal=true", desktop);
        Assert.DoesNotContain("X=1", desktop);
        string flatpak = File(result, "com.example.notes.yml");
        Assert.Contains("  - --filesystem=xdg-documents", flatpak);
        Assert.Equal(1, flatpak.Split('\n').Count(line => line == "  - --share=ipc"));
        Assert.Contains("sdk: org.example.Sdk", flatpak);
    }

    [Fact]
    public void WindowsFragment_ReplacesAnElementOfTheSameIdentity()
    {
        FletSystemFilesResult result = Generate(Project(Notes + "platforms windows\n",
            ("platforms/windows/app.manifest", """
                <assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
                  <description>Notes</description>
                </assembly>
                """)), "windows");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        string manifest = File(result, "app.manifest");
        Assert.Contains("<description>Notes</description>", manifest);
        Assert.Contains("Microsoft.Windows.Common-Controls", manifest);
    }

    // ---- Hostile and random fragments --------------------------------------------------------------------------

    [Fact]
    public void Fragments_ExpandNoEntityAndResolveNothing()
    {
        string bomb = "<?xml version=\"1.0\"?>\n<!DOCTYPE plist [\n<!ENTITY a \"aaaaaaaaaa\">\n<!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">\n" +
                      "<!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">\n<!ENTITY x SYSTEM \"file:///etc/passwd\">\n]>\n" +
                      "<plist><dict><key>K</key><string>&c;&x;</string></dict></plist>";
        FletSystemFilesResult result = Generate(Project(Notes + "platforms ios\n", ("platforms/ios/Info.plist", bomb)), "ios");
        Assert.DoesNotContain("root:", string.Concat(result.Files.Select(file => file.Content)));
        Assert.DoesNotContain("aaaaaaaaaaaaaaaaaaaa", string.Concat(result.Files.Select(file => file.Content)));
    }

    [Fact]
    public void Fragments_DepthAndSizeAreBounded()
    {
        string deep = PlistHead + "<plist>" + string.Concat(Enumerable.Repeat("<dict><key>k</key>", 200)) + "<true/>" +
                      string.Concat(Enumerable.Repeat("</dict>", 200)) + "</plist>";
        FletSystemFilesResult nested = Generate(Project(Notes + "platforms ios\n", ("platforms/ios/Info.plist", deep)), "ios");
        Assert.Contains(nested.Diagnostics, diagnostic => diagnostic.Code == "FLET4221");

        string huge = PlistHead + "<plist><dict><key>k</key><string>" + new string('x', FletSystemFragments.MaxFragmentCharacters) +
                      "</string></dict></plist>";
        FletSystemFilesResult big = Generate(Project(Notes + "platforms ios\n", ("platforms/ios/Info.plist", huge)), "ios");
        Assert.Contains(big.Diagnostics, diagnostic => diagnostic.Code == "FLET4221");
    }

    [Fact]
    public void Fragments_APlistNestsAtMost32Levels_ThoughXmlAllowsMore()
    {
        // Arrays nest one element per level: 40 levels pass the XML reader's own bound, not the plist reader's.
        string nested = PlistHead + "<plist><dict><key>k</key>" + string.Concat(Enumerable.Repeat("<array>", 40)) +
                        "<true/>" + string.Concat(Enumerable.Repeat("</array>", 40)) + "</dict></plist>";
        FletSystemFilesResult result = Generate(Project(Notes + "platforms ios\n", ("platforms/ios/Info.plist", nested)), "ios");
        Diagnostic fault = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET4221", fault.Code);
        Assert.Contains("32 levels", fault.Message);
        string shallow = PlistHead + "<plist><dict><key>k</key>" + string.Concat(Enumerable.Repeat("<array>", 20)) +
                         "<true/>" + string.Concat(Enumerable.Repeat("</array>", 20)) + "</dict></plist>";
        Assert.True(Generate(Project(Notes + "platforms ios\n", ("platforms/ios/Info.plist", shallow)), "ios").IsSuccess);
    }

    [Fact]
    public void Fragments_ALongDesktopEntry_IsRefusedBySize()
    {
        StringBuilder entry = new("[Desktop Entry]\n");
        while (entry.Length <= FletSystemFragments.MaxFragmentCharacters)
            entry.Append("X-Key=").Append(new string('v', 200)).Append('\n');
        FletSystemFilesResult result = Generate(Project(Notes + "platforms linux\n", ("platforms/linux/app.desktop", entry.ToString())),
            "linux");
        Diagnostic fault = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET4221", fault.Code);
        Assert.Contains("at most", fault.Message);
    }

    [Fact]
    public void Fragments_SeededRandomInput_NeverThrows()
    {
        string[] pieces =
        [
            "<plist>", "</plist>", "<dict>", "</dict>", "<key>", "</key>", "<string>", "</string>", "<array>", "</array>",
            "<true/>", "<integer>", "12", "</integer>", "<real>", "x", "</real>", "<manifest>", "</manifest>",
            "<uses-permission android:name=\"android.permission.CAMERA\" tools:node=\"remove\"/>", "<application>",
            "</application>", "<!DOCTYPE plist>", "<!--", "-->", "&amp;", "&", "\"", "<", ">", "\n", "[Desktop Entry]",
            "Name=", "=", "finish-args:", "  - ", "--share=network", "key: value", "#", "\u0000", "é", "]]>", "<![CDATA["
        ];
        string[][] fragments =
        [
            ["platforms/ios/Info.plist", "ios"], ["platforms/ios/App.entitlements", "ios"],
            ["platforms/android/AndroidManifest.xml", "android"], ["platforms/linux/app.desktop", "linux"],
            ["platforms/linux/flatpak.yml", "linux"], ["platforms/windows/app.manifest", "windows"]
        ];
        Random random = new(4221);
        for (int round = 0; round < 600; round++)
        {
            string[] target = fragments[random.Next(fragments.Length)];
            StringBuilder content = new();
            int count = random.Next(0, 30);
            for (int index = 0; index < count; index++)
                content.Append(pieces[random.Next(pieces.Length)]);
            string folder = Path.Combine(_root, "platforms");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            string manifest = Notes + $"platforms {target[1]}\ncapability camera \"Why.\"\n" + (target[1] == "linux" ? "linux package flatpak\n" : "");
            FletSystemFilesResult result = Generate(Project(manifest, (target[0], content.ToString())), target[1]);
            foreach (Diagnostic diagnostic in result.Diagnostics)
                Assert.StartsWith("FLET42", diagnostic.Code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DesktopAndFlatpakReaders_TakeTheirSubsetOnly()
    {
        DiagnosticBag diagnostics = new();
        List<(string, string)>? keys = FletSystemFragments.ReadDesktopEntry(
            SourceText.From("# c\n[Desktop Entry]\nName[fr]=Notes\n\n[Other]\nX=1\n", "a.desktop"), diagnostics);
        Assert.Equal([("Name[fr]", "Notes")], keys);
        Assert.Empty(diagnostics);
        Assert.Null(FletSystemFragments.ReadFlatpak(SourceText.From("finish-args:\n    - deep\n", "f.yml"), diagnostics));
        Assert.Single(diagnostics);
    }
}
