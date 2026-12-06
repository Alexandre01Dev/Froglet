using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A bundled module the host compiling a program does not provide gets one message naming its package
/// (FLET1725, Docs/DESIGN-BUNDLED-PACKAGES.md §4.1) instead of « unable to read » a file that was never there.
/// </summary>
public sealed class BundledHostTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"froglet-bundled-host-{Guid.NewGuid():N}");

    public BundledHostTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static FletHost StdOnly(FletBuildTarget target = FletBuildTarget.Native) =>
        new FletHostBuilder().ForTarget(target).AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    private FletCompilationResult Compile(string source, FletHost host, string? manifest = null)
    {
        if (manifest is not null)
            File.WriteAllText(Path.Combine(_root, FletProjectManifest.DefaultFileName), manifest);
        string entry = Path.Combine(_root, "main.flet");
        File.WriteAllText(entry, source);
        return FletCompilation.Create(source, entry).Compile(host);
    }

    [Theory]
    [InlineData("include std.process as process;\n", "std.process", "std.process")]
    [InlineData("import std.dom.{document};\n", "std.dom", "std.dom")]
    [InlineData("include std.dom.events;\n", "std.dom.events", "std.dom")]
    [InlineData("include std.http;\n", "std.http", "std.http")]
    public void A_bundled_module_the_host_lacks_names_its_package(string source, string module, string package)
    {
        FletCompilationResult result = Compile(source, StdOnly());

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1725");
        Assert.Contains($"Module '{module}' ships with Froglet in package '{package}'", diagnostic.Message);
        Assert.Contains("the host compiling this program does not provide it (a native build for ", diagnostic.Message);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1302");
    }

    [Fact]
    public void The_message_says_where_a_package_runs() =>
        Assert.EndsWith(
            "It runs on windows, macos, linux, android.",
            Assert.Single(Compile("include std.process;\n", StdOnly()).Diagnostics, d => d.Code == "FLET1725").Message);

    [Fact]
    public void The_message_names_a_web_build() =>
        Assert.Contains(
            "(a web build for web)",
            Assert.Single(Compile("include std.process;\n", StdOnly(FletBuildTarget.Web)).Diagnostics,
                d => d.Code == "FLET1725").Message);

    [Fact]
    public void A_package_without_platforms_says_nothing_of_them() =>
        Assert.EndsWith(
            ").",
            Assert.Single(Compile("include std.dom;\n", StdOnly()).Diagnostics, d => d.Code == "FLET1725").Message);

    [Fact]
    public void A_module_no_package_claims_is_still_a_missing_file()
    {
        FletCompilationResult result = Compile("include std.nothing;\n", StdOnly());
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1302");
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1725");
    }

    [Fact]
    public void A_project_file_of_a_bundled_module_s_name_is_still_read()
    {
        Directory.CreateDirectory(Path.Combine(_root, "std"));
        File.WriteAllText(Path.Combine(_root, "std", "dom.flet"), "export fun local(): Int { return 7; }\n");

        FletCompilationResult result = Compile("import std.dom.{local};\nvar seven = local();\n", StdOnly());

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
    }

    [Fact]
    public void A_host_that_registers_the_module_compiles_it()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .Build();

        FletCompilationResult result = Compile("include std.process as process;\n", host, "include std\ncapability process\n");

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1725");
    }

    [Fact]
    public void A_manifest_include_of_a_bundled_module_the_host_lacks_says_so()
    {
        FletCompilationResult result = Compile("var one = 1;\n", StdOnly(), "include std\ninclude std.process\n");

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1504");
        Assert.Contains("ships with Froglet in package 'std.process'", diagnostic.Message);
    }

    [Fact]
    public void A_manifest_include_of_an_unknown_module_keeps_its_message()
    {
        FletCompilationResult result = Compile("var one = 1;\n", StdOnly(), "include std\ninclude nothing\n");

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1504");
        Assert.Equal("Auto-included native module 'nothing' is not registered by the host.", diagnostic.Message);
    }
}
