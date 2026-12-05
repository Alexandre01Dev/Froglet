using Froglet.ProjectSystem;
using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// FROGLET_SPEC.md §15.4 through the real <c>frog</c>: <c>frog check</c> checks every platform the project targets
/// whatever the machine or <c>--target</c>; <c>--target</c> takes a platform; <c>frog build --target ios
/// --print-native-files</c> writes the systems' files under <c>.frog/build/ios/</c>. Every run has its own
/// <c>FROG_HOME</c>; nothing reaches the network.
/// </summary>
public sealed class FrogPlatformsCliTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private void WriteProject(string platforms)
    {
        _folder.Write($"app/{FletProjectManifest.DefaultFileName}", $"include std\nstartup main.flet root\nname notes\nversion 1.4.0\n{platforms}\n");
        _folder.Write("app/main.flet", """
            abstract fun shape(): String

            @platform(mobile)
            fun shape(): String { return "mobile" }

            @platform(windows, macos)
            fun shape(): String { return "desk" }

            print(shape())
            """);
    }

    [Fact]
    public async Task Check_FindsTheMissingLinuxImplementation_WhateverThePlatformItCompilesFor()
    {
        WriteProject("platforms desktop mobile");
        foreach (string[] target in (string[][])[[], ["--target", "android"], ["--target", "windows"], ["--target", "native"]])
        {
            FrogRun check = await Frog("app", ["check", .. target]);
            Assert.NotEqual(0, check.ExitCode);
            Assert.Contains("FLET4122", check.Output + check.Error);
            Assert.Contains("main.flet:1:14", check.Output + check.Error);
            Assert.Contains("(on linux)", check.Output + check.Error);
        }
    }

    [Fact]
    public async Task Check_RequiresNothingForAPlatformTheProjectDoesNotList()
    {
        WriteProject("platforms windows macos android ios");
        FrogRun check = await Frog("app", "check", "--target", "android");
        Assert.True(check.ExitCode == 0, check.Output + check.Error);
    }

    [Fact]
    public async Task Check_RefusesATargetThatIsNotAPlatform()
    {
        WriteProject("platforms mobile");
        FrogRun check = await Frog("app", "check", "--target", "mobile");
        Assert.NotEqual(0, check.ExitCode);
        Assert.Contains("is not a target", check.Output + check.Error);
        FrogRun typo = await Frog("app", "check", "--target", "macOS");
        Assert.Contains("did you mean 'macos'", typo.Output + typo.Error);
    }

    [Fact]
    public async Task PrintNativeFiles_WritesTheSystemsFiles()
    {
        WriteProject("platforms windows macos android ios\napp id com.example.notes\ncapability camera \"Photograph pages.\"");
        FrogRun ios = await Frog("app", "build", "--target", "ios", "--print-native-files");
        Assert.True(ios.ExitCode == 0, ios.Output + ios.Error);
        string plist = File.ReadAllText(_folder.Full("app/.frog/build/ios/Info.plist"));
        Assert.Contains("<string>com.example.notes</string>", plist);
        Assert.Contains("NSCameraUsageDescription", plist);
        Assert.Contains("NSCameraUsageDescription", ios.Output);

        FrogRun windows = await Frog("app", "build", "--target", "windows", "--print-native-files");
        Assert.True(windows.ExitCode == 0, windows.Output + windows.Error);
        Assert.Contains("Microsoft.Windows.Common-Controls",
            File.ReadAllText(_folder.Full("app/.frog/build/windows/app.manifest")));

        FrogRun android = await Frog("app", "build", "--target", "android", "--print-native-files");
        Assert.True(android.ExitCode == 0, android.Output + android.Error);
        Assert.Contains("android.permission.CAMERA", File.ReadAllText(_folder.Full("app/.frog/build/android/AndroidManifest.xml")));
    }

    [Fact]
    public async Task PrintNativeFiles_WithoutAnAppId_IsFLET4214()
    {
        WriteProject("platforms ios");
        FrogRun ios = await Frog("app", "build", "--target", "ios", "--print-native-files");
        Assert.NotEqual(0, ios.ExitCode);
        Assert.Contains("FLET4214", ios.Output + ios.Error);
    }

    /// <summary>
    /// frog build --lib writes the Kotlin or Swift glue Froglet generated beside the library (FROGLET_SPEC.md
    /// §15.4.15): for ios, the Swift shims and the header the application's bridging header imports.
    /// </summary>
    [Fact]
    public async Task BuildLib_ForIos_WritesTheSwiftGlue()
    {
        if (OperatingSystem.IsWindows())
            return;
        _folder.Write($"app/{FletProjectManifest.DefaultFileName}", "include std\nname haptics\nversion 0.1.0\nplatforms mobile\n");
        _folder.Write("app/haptics.flet", "export abstract fun vibrate(milliseconds: Int32): Bool\n");
        _folder.Write("app/haptics.ios.flet",
            "extern \"swift:FrogletHaptics\" fun swiftVibrate(milliseconds: Int32): Bool as \"vibrate\"\n" +
            "export fun vibrate(milliseconds: Int32): Bool { return swiftVibrate(milliseconds) }\n");
        _folder.Write("app/haptics.android.flet",
            "extern \"kotlin:dev.example.Haptics\" fun kotlinVibrate(milliseconds: Int32): Bool as \"vibrate\"\n" +
            "export fun vibrate(milliseconds: Int32): Bool { return kotlinVibrate(milliseconds) }\n");
        FrogRun build = await Frog("app", "build", "--lib", "haptics.flet", "--target", "ios", "-o", "out");
        Assert.True(build.ExitCode == 0, build.Output + build.Error);
        string swift = File.ReadAllText(_folder.Full("app/out/bindings/FrogletBindings.swift"));
        Assert.Contains("@_cdecl(\"fletsw_FrogletHaptics_vibrate\")", swift);
        Assert.Contains("let function: (Int32) throws -> Bool = FrogletHaptics.vibrate(milliseconds:)", swift);
        Assert.True(File.Exists(_folder.Full("app/out/bindings/froglet_foreign.h")));
        Assert.False(File.Exists(_folder.Full("app/out/bindings/froglet_foreign_jni.c")));

        // Without the NDK, the android glue says what compiler it needs.
        FrogRun android = await Frog("app", "build", "--lib", "haptics.flet", "--target", "android", "-o", "out-android");
        if (android.ExitCode != 0)
            Assert.Contains("NDK", android.Output + android.Error);

        // With it (ANDROID_NDK_HOME), the library is an Android one: ELF for AArch64, its segments aligned to 16 KB
        // whatever the NDK's own default, the JNI glue inside.
        if (NdkTools() is not { } bin)
            return;
        FrogRun ndk = await Frog("app", "build", "--lib", "haptics.flet", "--target", "android", "--shared",
            "--cc", Path.Combine(bin, "aarch64-linux-android24-clang"), "-o", "out-ndk");
        Assert.True(ndk.ExitCode == 0, ndk.Output + ndk.Error);
        string library = _folder.Full("app/out-ndk/libhaptics.so");
        Assert.True(File.Exists(library), ndk.Output);
        string headers = await Tool(Path.Combine(bin, "llvm-readelf"), "--wide", "--file-header", "--program-headers",
            "--dyn-syms", library);
        Assert.Contains("AArch64", headers);
        string[] loads = headers.ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.TrimStart().StartsWith("LOAD", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(loads);
        Assert.All(loads, line => Assert.EndsWith("0x4000", line.TrimEnd(), StringComparison.Ordinal));
        Assert.Contains(" JNI_OnLoad", headers);
        Assert.Contains(" haptics_vibrate", headers);
        Assert.True(File.Exists(_folder.Full("app/out-ndk/bindings/FrogletBindingsCheck.kt")));
        Assert.True(File.Exists(_folder.Full("app/out-ndk/bindings/FrogletBindingsStaticCheck.java")));
    }

    private static string? NdkTools()
    {
        foreach (string variable in (string[])["ANDROID_NDK_HOME", "ANDROID_NDK_ROOT"])
        {
            if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } root)
                continue;
            foreach (string host in (string[])["linux-x86_64", "darwin-x86_64"])
            {
                string bin = Path.Combine(root, "toolchains", "llvm", "prebuilt", host, "bin");
                if (File.Exists(Path.Combine(bin, "aarch64-linux-android24-clang")))
                    return bin;
            }
        }
        return null;
    }

    private static async Task<string> Tool(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, output + error);
        return output;
    }

    private sealed record FrogRun(int ExitCode, string Output, string Error);

    private Task<FrogRun> Frog(string? folder, params string[] arguments) => Frog(folder, (IEnumerable<string>)arguments);

    private async Task<FrogRun> Frog(string? folder, IEnumerable<string> arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = folder is null ? _folder.Path : _folder.Full(folder)
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--plain");
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        start.Environment.Remove("FROG_REGISTRY");
        start.Environment.Remove("FROG_TOKEN");

        using Process frog = Process.Start(start)!;
        frog.StandardInput.Close();
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(120));
        try
        {
            await frog.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw new TimeoutException($"frog {string.Join(' ', arguments)} did not finish within 120 s.");
        }
        return new FrogRun(frog.ExitCode, (await output).Replace("\r\n", "\n"), (await error).Replace("\r\n", "\n"));
    }
}
