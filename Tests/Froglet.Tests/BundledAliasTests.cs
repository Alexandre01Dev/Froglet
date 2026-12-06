using Froglet.Fory;
using Froglet.Fory.Codecs;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// http, fory and codec became std.http, std.fory and std.codec; their old paths still name the same modules
/// (Docs/DESIGN-BUNDLED-PACKAGES.md §4.3, question Q2).
/// </summary>
public sealed class BundledAliasTests
{
    private static FletHost ForyHost()
    {
        ForyFletModule fory = new();
        return new FletHostBuilder().AddModule(fory).AddModule(new CodecFletModule(fory)).Build();
    }

    [Fact]
    public void The_renamed_modules_are_registered_under_their_package_names()
    {
        Assert.Equal("std.http", new HttpFletModule(new FletEventLoop()).Info.Name);
        Assert.Equal("std.fory", new ForyFletModule().Info.Name);
        Assert.Equal("std.codec", new CodecFletModule(new ForyFletModule()).Info.Name);
    }

    [Theory]
    [InlineData("fory", "std.fory")]
    [InlineData("codec", "std.codec")]
    [InlineData("std.fory", "std.fory")]
    [InlineData("http", "http")]
    [InlineData("nope", "nope")]
    public void A_host_resolves_the_aliases_of_the_modules_it_registers(string path, string module) =>
        Assert.Equal(module, ForyHost().CanonicalModuleName(path));

    [Fact]
    public void A_host_lists_only_the_aliases_of_its_modules() =>
        Assert.Equal(
            [new("codec", "std.codec"), new KeyValuePair<string, string>("fory", "std.fory")],
            ForyHost().ModuleAliases.OrderBy(pair => pair.Key, StringComparer.Ordinal));

    [Fact]
    public void An_alias_reads_the_same_module_as_its_package_name()
    {
        FletHost host = ForyHost();

        Assert.True(host.TryGetModuleInfo("fory", out FletModuleInfo? info));
        Assert.Equal("std.fory", info!.Name);
        Assert.Equal(
            host.GetFunctionsForModule("std.fory").Select(function => function.QualifiedName),
            host.GetFunctionsForModule("fory").Select(function => function.QualifiedName));
        Assert.NotEmpty(host.GetFunctionsForModule("fory"));
        Assert.Equal(host.GetTypesForModule("std.fory"), host.GetTypesForModule("fory"));
        Assert.Equal(host.GetMembersForModule("std.fory"), host.GetMembersForModule("fory"));
        Assert.Equal(host.GetEventsForModule("std.fory"), host.GetEventsForModule("fory"));
        Assert.Equal(["std.codec", "std.fory"], host.Modules.Select(module => module.Name));
    }

    [Fact]
    public void A_function_called_through_an_alias_is_the_module_s_own()
    {
        FletHost host = ForyHost();

        Assert.True(host.TryResolveFunction("std.fory.encode", out NativeFunctionDescriptor? canonical));
        Assert.True(host.TryResolveFunction("fory.encode", out NativeFunctionDescriptor? aliased));
        Assert.Same(canonical, aliased);
        Assert.Equal("std.fory.encode", aliased!.QualifiedName);
        Assert.False(host.TryResolveFunction("http.serve", out _));
    }

    [Fact]
    public void A_module_a_host_registers_under_an_alias_s_name_keeps_it()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new ForyFletModule())
            .AddModule(new NamedModule("codec"))
            .Build();

        Assert.Equal("codec", host.CanonicalModuleName("codec"));
        Assert.Equal("fory", Assert.Single(host.ModuleAliases).Key);
        Assert.True(host.TryResolveFunction("codec.ping", out NativeFunctionDescriptor? ping));
        Assert.Equal("codec", ping!.ModuleName);
    }

    [Fact]
    public void A_worker_host_keeps_the_aliases()
    {
        FletHost worker = ForyHost().CreateWorkerHost();
        Assert.Equal("std.fory", worker.CanonicalModuleName("fory"));
    }

    [Theory]
    [InlineData("print(fory.encode(300));")]
    [InlineData("include fory\nprint(encode(300));")]
    [InlineData("include std.fory\nprint(encode(300));")]
    [InlineData("include fory as f\nprint(f.encode(300));")]
    [InlineData("include std.fory as f\nprint(f.encode(300));")]
    public void Programs_reach_the_module_by_either_path(string source)
    {
        string expected = ForyTestRunner.RunBoth("include std.fory as fory\nprint(fory.encode(300));");
        Assert.Equal(expected, ForyTestRunner.RunBoth(source));
        Assert.NotEmpty(expected.Trim());
    }

    [Theory]
    [InlineData("fory", null, true)]
    [InlineData("std.fory", null, true)]
    [InlineData("fory", "fory", false)]
    [InlineData("fory", "std.fory", false)]
    [InlineData("std.fory", "fory", false)]
    public void A_file_excludes_a_manifest_include_by_either_path(string included, string? excluded, bool visible)
    {
        string root = Path.Combine(Path.GetTempPath(), $"froglet-alias-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, Froglet.ProjectSystem.FletProjectManifest.DefaultFileName),
                $"include std\ninclude {included}\n");
            string entry = Path.Combine(root, "main.flet");
            File.WriteAllText(entry, (excluded is null ? "" : $"exclude {excluded};\n") + "var bytes = encode(1);\n");

            Froglet.Compilation.FletCompilationResult result =
                Froglet.Compilation.FletCompilation.Create(File.ReadAllText(entry), entry)
                    .Compile(ForyTestRunner.CreateHost(TextWriter.Null));

            Assert.Equal(visible, result.IsSuccess);
            if (!visible)
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1204");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class NamedModule(string name) : IFletModule
    {
        public FletModuleInfo Info { get; } = new(name, new Version(1, 0, 0), FletApiVersion.V1, name + ".fleti");

        public void Register(FletModuleBuilder module) =>
            module.NativeFunction("ping", 0, 0, (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.Null));
    }
}
