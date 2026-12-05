using Froglet.ProjectSystem;
using Froglet.Hosting;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.Runtime;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The contract side of native navigation, in process: where the reader says each declaration is, and the
/// read-only copy rendered for a module no file declares.
/// </summary>
public sealed class NativeContractTests : IDisposable
{
    private readonly string _project = Directory.CreateTempSubdirectory("froglet-lsp-contract-").FullName;

    public void Dispose()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(_project, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_project, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    public static TheoryData<string> FirstPartyContracts() => new()
    {
        Path.Combine("Bundled", "std.core", "interfaces", "std.fleti"),
        Path.Combine("Bundled", "std.http", "interfaces", "http.fleti"),
        Path.Combine("EngineContracts", "core.fleti"),
        Path.Combine("EngineContracts", "studio.fleti"),
    };

    [Theory]
    [MemberData(nameof(FirstPartyContracts))]
    public void Every_declaration_span_of_a_real_contract_covers_its_name(string relative)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r\n", "\n");
        InterfaceModule module = InterfaceFileReader.Parse(text, "unused");

        Assert.NotNull(module.ModuleDeclaration);
        Assert.Equal(module.ModuleName, text.Substring(module.ModuleDeclaration.NameSpan.Start, module.ModuleDeclaration.NameSpan.Length));

        // Every global and every member the reader registers has a declaration, at its name.
        int registered = module.Globals.Count + module.MembersByType.Values.Sum(members => members.Count);
        Assert.Equal(registered, module.Declarations.Count);

        foreach (InterfaceDeclaration declaration in module.Declarations.Values)
        {
            Assert.Equal(declaration.Name, text.Substring(declaration.NameSpan.Start, declaration.NameSpan.Length));
            Assert.True(declaration.FullSpan.Start <= declaration.NameSpan.Start && declaration.NameSpan.End <= declaration.FullSpan.End,
                $"{declaration.Key}: the declaration must contain its name");
            Assert.Same(declaration, module.DeclarationAt(declaration.NameSpan.Start + 1));

            if (declaration.TypeName is { } owner)
            {
                InterfaceDeclaration type = module.Declarations[owner];
                Assert.True(type.FullSpan.Start <= declaration.FullSpan.Start && declaration.FullSpan.End <= type.FullSpan.End,
                    $"{declaration.Key} lies outside the block of {owner}");
            }
        }
    }

    [Fact]
    public void Windows_line_endings_keep_the_spans_on_the_names()
    {
        string text = "module probe;\r\n\r\nnative fun ping(x: Int): Int;\r\n\r\nnative type Gauge {\r\n    native property level: Float;\r\n}\r\n";
        InterfaceModule module = InterfaceFileReader.Parse(text, "probe");

        InterfaceDeclaration ping = module.Declarations["ping()"];
        InterfaceDeclaration level = module.Declarations["Gauge.level"];
        Assert.Equal("ping", text.Substring(ping.NameSpan.Start, ping.NameSpan.Length));
        Assert.Equal("level", text.Substring(level.NameSpan.Start, level.NameSpan.Length));
        Assert.True(level.IsProperty);
    }

    [Fact]
    public void A_module_registered_only_in_code_is_rendered_into_a_read_only_contract_under_obj()
    {
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
        string source = Path.Combine(_project, "main.flet");
        File.WriteAllText(source, "probeValue()\n");

        FrogletAnalyzer analyzer = new(builder => builder.AddModule(new ProbeModule(), exposeGlobally: true));
        NativeContractLocator locator = new();

        ContractLocation? function = locator.Locate(
            source, new NativeTarget("probe", NativeTargetKind.Function, "probeValue"), () => analyzer.HostFor(source));
        ContractLocation? member = locator.Locate(
            source, new NativeTarget("probe", NativeTargetKind.Member, "level", "Gauge"), () => analyzer.HostFor(source));

        Assert.NotNull(function);
        Assert.NotNull(member);
        Assert.True(function.IsRendered);
        Assert.Equal(
            Path.Combine(_project, "obj", "Froglet", NativeContractLocator.CacheFolderName, "probe.fleti"),
            function.FilePath);
        Assert.Equal(function.FilePath, member.FilePath);

        string written = File.ReadAllText(function.FilePath);
        Assert.StartsWith(NativeContractLocator.RenderedHeader, written);
        Assert.Equal("probeValue", written.Substring(function.NameSpan.Start, function.NameSpan.Length));
        Assert.Equal("level", written.Substring(member.NameSpan.Start, member.NameSpan.Length));
        Assert.True(File.GetAttributes(function.FilePath).HasFlag(FileAttributes.ReadOnly), "the rendered copy must be read-only");

        // Asking again rewrites nothing: the copy only changes when the host's contract does.
        DateTime written1 = File.GetLastWriteTimeUtc(function.FilePath);
        Assert.NotNull(locator.Locate(
            source, new NativeTarget("probe", NativeTargetKind.Type, "Gauge"), () => analyzer.HostFor(source)));
        Assert.Equal(written1, File.GetLastWriteTimeUtc(function.FilePath));
    }

    /// <summary>
    /// A loose script (no project) has its contract rendered into the server's private temporary folder, never into
    /// the shared <c>&lt;temp&gt;/froglet-lsp</c> another user of the machine could have prepared.
    /// </summary>
    [Fact]
    public void A_loose_scripts_contract_is_rendered_into_the_servers_private_temporary_folder()
    {
        string source = Path.Combine(_project, "loose.flet");
        File.WriteAllText(source, "probeValue()\n");
        Assert.Null(InterfaceFileReader.ProjectDirectoryOf(source));

        FletHost host = new FletHostBuilder().AddModule(new ProbeModule(), exposeGlobally: true).Build();
        ContractLocation? function = new NativeContractLocator().Locate(
            source, new NativeTarget("probe", NativeTargetKind.Function, "probeValue"), () => host);

        Assert.NotNull(function);
        Assert.True(function.IsRendered);
        string rendered = ContractAccess.RenderedDirectory;
        Assert.StartsWith(rendered + Path.DirectorySeparatorChar, function.FilePath, StringComparison.Ordinal);
        Assert.Equal("probe.fleti", Path.GetFileName(function.FilePath));
        Assert.False(function.FilePath.StartsWith(Path.Combine(Path.GetTempPath(), "froglet-lsp") + Path.DirectorySeparatorChar,
            StringComparison.Ordinal), function.FilePath);
        Assert.Equal(ContractOwner.Rendered, ContractAccess.Classify(function.FilePath).Owner);
    }

    [Fact]
    public void A_contract_on_disk_wins_over_rendering_and_a_stale_one_falls_through()
    {
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
        string generated = Path.Combine(_project, "obj", "Froglet", "interfaces", "probe.fleti");
        Directory.CreateDirectory(Path.GetDirectoryName(generated)!);
        // Declares the function but not the type: the type must come from the host's rendering.
        File.WriteAllText(generated, "module probe;\n\nnative fun probeValue(): Int;\n");
        string source = Path.Combine(_project, "main.flet");
        File.WriteAllText(source, "probeValue()\n");

        // The host has the full module while the file on disk lags behind it, as after a host change that was
        // not regenerated yet.
        FletHost host = new FletHostBuilder().AddModule(new ProbeModule(), exposeGlobally: true).Build();
        NativeContractLocator locator = new();

        ContractLocation? function = locator.Locate(
            source, new NativeTarget("probe", NativeTargetKind.Function, "probeValue"), () => host);
        ContractLocation? type = locator.Locate(
            source, new NativeTarget("probe", NativeTargetKind.Type, "Gauge"), () => host);

        Assert.NotNull(function);
        Assert.False(function.IsRendered);
        Assert.Equal(generated, function.FilePath);
        Assert.NotNull(type);
        Assert.True(type.IsRendered);
    }

    private sealed class ProbeModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("probe", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("probeValue", 0, 0, ReturnNull);
            module.NativeType("Gauge", "A probe gauge.");
            module.NativeProperty("Gauge", "level", ReturnNull);
        }

        private static FletCallResult ReturnNull(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);
    }
}
