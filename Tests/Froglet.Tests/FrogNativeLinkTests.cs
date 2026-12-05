using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// How frog ends the link of what it builds natively (<see cref="FrogNativeTools.LinkArguments"/>): a MinGW
/// toolchain's runtime (libgcc, winpthread, libstdc++) is linked in, so a DLL or a program needs only the system's DLLs;
/// the libraries the code calls stay dynamic; any other target links as before. The libraries native packages build
/// from sources get the same (FrogNativeBuilder); frog build --lib and frog run --native are checked through the real
/// frog in FrogBuildLibTests.
/// </summary>
public sealed class FrogNativeLinkTests
{
    [Theory]
    [InlineData("x86_64-w64-mingw32", true)]
    [InlineData("i686-w64-mingw32", true)]
    [InlineData("x86_64-w64-windows-gnu", true)]
    [InlineData("aarch64-w64-windows-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("x86_64-linux-gnu", false)]
    [InlineData("x86_64-pc-linux-gnu", false)]
    [InlineData("arm64-apple-darwin24.1.0", false)]
    [InlineData(null, false)]
    public void IsMinGw_IsWindowsWithTheGnuRuntime(string? target, bool expected) =>
        Assert.Equal(expected, FrogNativeTools.IsMinGw(target));

    [Fact]
    public void LinkArguments_LinkAMinGwRuntimeInAndKeepTheCodesLibrariesDynamic()
    {
        Assert.Equal(["-static"], FrogNativeTools.LinkArguments("x86_64-w64-mingw32", []));
        Assert.Equal(["-static", "-Wl,-Bdynamic", "-L.", "-lfoo", "-Wl,-Bstatic"],
            FrogNativeTools.LinkArguments("x86_64-w64-windows-gnu", ["-L.", "-lfoo"]));
        Assert.Equal(["-lfoo"], FrogNativeTools.LinkArguments("x86_64-pc-windows-msvc", ["-lfoo"]));
        Assert.Equal(["-lfoo"], FrogNativeTools.LinkArguments("x86_64-linux-gnu", ["-lfoo"]));
        Assert.Empty(FrogNativeTools.LinkArguments(null, []));
    }

    [Fact]
    public async Task TargetAsync_IsWhatTheCompilerBuildsFor()
    {
        if (FrogNativeTools.FindCCompiler() is not { } compiler)
            return;
        string? target = await FrogNativeTools.TargetAsync(compiler.Path);
        Assert.NotNull(target);
        if (OperatingSystem.IsLinux())
            Assert.Contains("linux", target);
        Assert.Null(await FrogNativeTools.TargetAsync(Path.Combine(Path.GetTempPath(), "no-such-compiler-" + Guid.NewGuid())));
    }

    /// <summary>A native package's library, planned with a stand-in compiler that says what it builds for.</summary>
    [Theory]
    [InlineData("x86_64-w64-mingw32", true)]
    [InlineData("x86_64-linux-gnu", false)]
    public async Task ANativePackagesLibrary_LinksAMinGwRuntimeIn(string target, bool linkedIn)
    {
        if (OperatingSystem.IsWindows())
            return;
        string root = Directory.CreateTempSubdirectory("froglet-native-link").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "native"));
            File.WriteAllText(Path.Combine(root, "native", "fnv.c"), "int fnv(void) { return 1; }\n");
            string compiler = Path.Combine(root, "stand-in-cc");
            File.WriteAllText(compiler, $"#!/bin/sh\ncase \"$1\" in -dumpmachine) echo {target} ;; *) echo stand-in-cc 1.0 ;; esac\n");
            File.SetUnixFileMode(compiler, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            FrogNativeBuildRequest request = new("fnv 1.0.0", new FletNativeSource("fnv", FletNativeSourceKind.C, "native", [], [], 1),
                root, Path.Combine(root, "out", "fnv.dll"), Path.Combine(root, "build"));
            FrogNativeBuildPlan plan = await new FrogNativeBuilder(new FrogNativeBuildOptions { CCompiler = compiler })
                .PlanAsync(request, Path.Combine(root, "staging"), CancellationToken.None);
            IReadOnlyList<string> link = plan.Steps[^1].Arguments;
            Assert.Contains("-shared", link);
            Assert.Equal(linkedIn, link.Contains("-static"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
